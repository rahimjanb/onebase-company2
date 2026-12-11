using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Domain.Audit;
using OneBase.Domain.Identity;
using OneBase.Domain.Recruitment;

namespace OneBase.Infrastructure.Recruitment;

/// <summary>
/// Вакансии HH в общем списке OneBase (ТЗ 04.12): импорт опубликованных вакансий подключённого менеджера (источник HeadHunter; пара «работодатель +
/// ID вакансии HH» уникальна — повторный импорт обновляет), поля HH (название, город, зарплата, описание, занятость) — только когда изменились на
/// HH, статусы по смене состояния на HH (<see cref="HhVacancyRules.Decide"/>), закрытие на HH из OneBase (успех — только ответ HH), журнал
/// <see cref="VacancyHhEvent"/>. Всё — бесплатные методы HH через Quota Guard; временные ошибки HH (5xx, обрыв) — повтор, остальное — в журнал.
/// </summary>
public sealed partial class HhService
{
    /// <summary>Паузы перед повторами временной ошибки HH (тесты ставят нули).</summary>
    internal static TimeSpan[] SyncRetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];

    /// <summary>Сколько страниц архива и удалённых смотреть, чтобы найти пропавшие из опубликованных вакансии (дальше — запрос по ID).</summary>
    private const int MaxClosedPages = 5;

    private sealed record VacancySync(int Imported, int Updated, int Changed, int Errors, string? LastError, int Linked = 0, int Skipped = 0,
        int ImportedArchived = 0, int Found = 0, int Existing = 0, int Managers = 0, IReadOnlyList<string>? SkippedTitles = null);

    /// <summary>Одна сверка вакансий за раз: кнопка «Обновить из HH» и синхронизация по расписанию не идут параллельно (лишние запросы к HH, гонки).</summary>
    private static readonly SemaphoreSlim VacancyLock = new(1, 1);

    // ---------- Настройки импорта ----------

    public async Task<HhStatus> SaveImportAsync(RecruitmentContext ctx, HhImportInput input, CancellationToken ct)
    {
        Manage(ctx);
        if (input.DepartmentId is { } id && !await db.Departments.AnyAsync(d => d.Id == id, ct))
        {
            throw new FieldValidationException("Отдел не найден.");
        }

        var row = await RowAsync(ct);
        (row.ImportVacancies, row.ImportDepartmentId, row.UpdatedAt) = (input.ImportVacancies, input.DepartmentId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.hh.import_settings", nameof(HhConnection), "1",
            new { input.ImportVacancies, input.DepartmentId }, ct);
        return await StatusAsync(ctx, ct);
    }

    /// <summary>Отдел для импортированных вакансий: выбранный в настройках, иначе HR, иначе первый по имени.</summary>
    private async Task<Department?> ImportDepartmentAsync(HhConnection row, CancellationToken ct) =>
        (row.ImportDepartmentId is { } id ? await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct) : null)
        ?? await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Code == "hr", ct)
        ?? await db.Departments.AsNoTracking().OrderBy(d => d.Name).FirstOrDefaultAsync(ct);

    // ---------- «Обновить из HH» ----------

    /// <summary>
    /// Кнопка HR «Обновить из HH» в списке вакансий: все вакансии компании на HH — опубликованные (свои и менеджеров, к которым у подключённого
    /// аккаунта есть доступ) и архив каждого такого менеджера; удалённые на HH не импортируются. Новые заводятся (архивные — закрытыми и в архиве
    /// OneBase), известные сверяются. Дублей нет: та же вакансия HH (работодатель + ID) — та же строка OneBase; вакансия, которую HR завёл в OneBase
    /// вручную с тем же названием и городом, связывается, а не повторяется; неоднозначно — не импортируется, HR связывает сам. Импортирует и при
    /// выключенном автоимпорте: это явная команда HR. Только бесплатные методы HH через Quota Guard.
    /// </summary>
    public async Task<HhImportResult> ImportAllAsync(RecruitmentContext ctx, CancellationToken ct)
    {
        Recruit(ctx);
        var row = await RowAsync(ct);
        if (row.EmployerId is null || row.ProtectedAccessToken is null)
        {
            throw new FieldValidationException("HH.uz не подключён: подключите его в «Настройки → Интеграции → HR → HH.uz».");
        }

        if (!row.Enabled)
        {
            throw new FieldValidationException("HH.uz выключен в «Настройки → Интеграции → HR → HH.uz» — включите, чтобы обновлять вакансии.");
        }

        if (!await VacancyLock.WaitAsync(TimeSpan.Zero, ct))
        {
            throw new FieldConflictException("Вакансии из HH уже обновляются — подождите минуту и обновите список.");
        }

        try
        {
            using var scope = HhCallScope.Begin(true, ctx.UserId);
            var sync = await SyncVacanciesCoreAsync(row, ctx.UserId, true, ct);
            await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.hh.vacancies_import", nameof(HhConnection), "1",
                new { sync.Found, sync.Imported, sync.ImportedArchived, sync.Linked, sync.Existing, sync.Updated, sync.Changed, sync.Skipped, sync.Errors, sync.Managers }, ct);
            return new HhImportResult(sync.Found, sync.Imported, sync.ImportedArchived, sync.Linked, sync.Existing, sync.Updated, sync.Changed, sync.Skipped,
                sync.Errors, sync.Managers, sync.LastError, sync.SkippedTitles ?? []);
        }
        finally
        {
            VacancyLock.Release();
        }
    }

    // ---------- Синхронизация ----------

    /// <summary>Сверка по расписанию и кнопкой «Синхронизировать»: опубликованные вакансии (архив — только кнопкой «Обновить из HH»).</summary>
    private async Task<VacancySync> SyncVacanciesAsync(HhConnection row, Guid? actorId, CancellationToken ct)
    {
        await VacancyLock.WaitAsync(ct);
        try
        {
            return await SyncVacanciesCoreAsync(row, actorId, false, ct);
        }
        finally
        {
            VacancyLock.Release();
        }
    }

    /// <summary>
    /// Вакансии HH ↔ OneBase: опубликованные — сверка известных и импорт новых (по расписанию — если включён автоимпорт); full — ещё архив каждого
    /// доступного менеджера и импорт всегда. Известные, которых нет среди опубликованных, ищутся в архиве и удалённых, затем по ID; не нашлись —
    /// «не найдена» (статус в OneBase не меняется). Ошибка одной вакансии не останавливает остальные; Quota Guard остановил — дальше не идём.
    /// </summary>
    private async Task<VacancySync> SyncVacanciesCoreAsync(HhConnection row, Guid? actorId, bool full, CancellationToken ct)
    {
        if (row.EmployerId is not { } employer)
        {
            return new VacancySync(0, 0, 0, 0, null);
        }

        int imported = 0, importedArchived = 0, linked = 0, skipped = 0, updated = 0, changed = 0, errors = 0, managers = 0;
        string? lastError = null;
        var skippedTitles = new List<string>();
        List<HhEmployerVacancy> active;
        try
        {
            active = (await ListAsync(row, employer, HhVacancyLists.Active, int.MaxValue, null, null, ct)).Where(i => i.Id.Length > 0).DistinctBy(i => i.Id).ToList();
        }
        catch (Exception ex) when (ex is HhApiException or HhBlockedException or OneBase.Infrastructure.Recovery.RecoveryIsolatedException)
        {
            await EventAsync(null, null, VacancyHhEventKinds.Error, $"Список вакансий HH не получен: {ex.Message}", actorId, true, ct);
            await db.SaveChangesAsync(ct);
            return new VacancySync(0, 0, 0, 1, ex.Message);
        }

        // Архив — только кнопкой «Обновить из HH»: по каждому менеджеру, чьи вакансии видны подключённому аккаунту.
        var seen = active.Select(i => i.Id).ToHashSet();
        var archived = new List<HhEmployerVacancy>();
        if (full)
        {
            try
            {
                var ids = await ManagerIdsAsync(row, employer, ct);
                managers = ids.Count;
                foreach (var manager in ids)
                {
                    try
                    {
                        archived.AddRange(await ListAsync(row, employer, HhVacancyLists.Archived, MaxPages, null, manager, ct));
                    }
                    catch (HhApiException ex) when (ex.Status is 403 or 404)
                    {
                        logger.LogInformation("HH: архив менеджера {Manager} недоступен подключённому аккаунту — {Error}", manager, ex.Message);
                    }
                }
            }
            catch (Exception ex) when (ex is HhApiException or HhBlockedException or OneBase.Infrastructure.Recovery.RecoveryIsolatedException)
            {
                errors++;
                lastError = ex.Message;
                await EventAsync(null, null, VacancyHhEventKinds.Error, $"Архив вакансий HH получен не полностью: {ex.Message}", actorId, true, ct);
            }

            archived = archived.Where(i => i.Id.Length > 0 && !seen.Contains(i.Id)).DistinctBy(i => i.Id).ToList();
        }

        var known = (await db.Vacancies.Where(v => v.HhVacancyId != null && (v.HhEmployerId == employer || v.HhEmployerId == null)).ToListAsync(ct))
            .GroupBy(v => v.HhVacancyId!).ToDictionary(g => g.Key, g => g.OrderByDescending(v => v.HhEmployerId != null).First());
        foreach (var v in known.Values.Where(v => v.HhEmployerId is null))
        {
            v.HhEmployerId = employer; // связь до 04.12 — без работодателя
        }

        var existing = active.Count(i => known.ContainsKey(i.Id)) + archived.Count(i => known.ContainsKey(i.Id));
        var found = active.Count + archived.Count;
        VacancySync Result() => new(imported, updated, changed, errors, lastError, linked, skipped, importedArchived, found, existing, managers, skippedTitles);

        // Известные опубликованные: поля HH и статус.
        var now = clock.GetUtcNow();
        foreach (var item in active.Where(i => known.ContainsKey(i.Id)))
        {
            var vacancy = known[item.Id];
            try
            {
                updated += await RefreshAsync(row, vacancy, item, actorId, now, ct) ? 1 : 0;
                changed += await ApplyStateAsync(vacancy, HhVacancyRules.StateOf(item, HhVacancyLists.Active), actorId, now, ct) ? 1 : 0;
            }
            catch (Exception ex) when (ex is HhApiException or FieldValidationException)
            {
                errors++;
                lastError = ex.Message;
                await VacancyErrorAsync(vacancy, item.Id, ex.Message, actorId, now, ct);
            }
            catch (Exception ex) when (ex is HhBlockedException or OneBase.Infrastructure.Recovery.RecoveryIsolatedException)
            {
                errors++;
                lastError = ex.Message;
                await EventAsync(null, item.Id, VacancyHhEventKinds.Error, $"Синхронизация вакансий остановлена: {ex.Message}", actorId, true, ct);
                await db.SaveChangesAsync(ct);
                return Result();
            }
        }

        // Известные, которых нет среди опубликованных: полученный архив → архив и удалённые по страницам → по ID.
        var missing = known.Values.Where(v => !seen.Contains(v.HhVacancyId!)).ToDictionary(v => v.HhVacancyId!);
        foreach (var item in archived)
        {
            if (missing.Remove(item.Id, out var vacancy))
            {
                changed += await ApplyStateAsync(vacancy, VacancyHhStates.Archived, actorId, now, ct) ? 1 : 0;
            }
        }

        try
        {
            foreach (var list in full ? new[] { HhVacancyLists.Hidden } : new[] { HhVacancyLists.Archived, HhVacancyLists.Hidden })
            {
                if (missing.Count == 0)
                {
                    break;
                }

                foreach (var item in await ListAsync(row, employer, list, MaxClosedPages, missing.Keys.ToHashSet(), null, ct))
                {
                    if (missing.Remove(item.Id, out var vacancy))
                    {
                        changed += await ApplyStateAsync(vacancy, HhVacancyRules.StateOf(item, list), actorId, now, ct) ? 1 : 0;
                    }
                }
            }

            foreach (var vacancy in missing.Values)
            {
                try
                {
                    var detail = await RetryAsync(() => CallAsync(row, HhOperations.VacancyView, $"/vacancies/{vacancy.HhVacancyId}",
                        (app, token) => api.VacancyAsync(app, token, vacancy.HhVacancyId!, ct), ct), ct);
                    changed += await ApplyStateAsync(vacancy, HhVacancyRules.StateOf(detail), actorId, now, ct) ? 1 : 0;
                }
                catch (HhApiException ex) when (ex.Status == 404)
                {
                    errors++;
                    lastError = $"HH не нашёл вакансию {vacancy.HhVacancyId}";
                    var first = vacancy.HhState != VacancyHhStates.Missing;
                    (vacancy.HhState, vacancy.HhSyncError) = (VacancyHhStates.Missing,
                        "HH не нашёл вакансию: её удалили совсем, она другого менеджера или у подключённого аккаунта нет прав. Статус в OneBase не менялся.");
                    if (first)
                    {
                        await EventAsync(vacancy.Id, vacancy.HhVacancyId, VacancyHhEventKinds.Error, vacancy.HhSyncError, actorId, true, ct);
                    }
                }
                catch (HhApiException ex)
                {
                    errors++;
                    lastError = ex.Message;
                    await VacancyErrorAsync(vacancy, vacancy.HhVacancyId!, ex.Message, actorId, now, ct);
                }
            }
        }
        catch (Exception ex) when (ex is HhApiException or HhBlockedException or OneBase.Infrastructure.Recovery.RecoveryIsolatedException)
        {
            errors++;
            lastError = ex.Message;
            await EventAsync(null, null, VacancyHhEventKinds.Error, $"Архив и удалённые вакансии HH не получены: {ex.Message}", actorId, true, ct);
        }

        await db.SaveChangesAsync(ct);

        // Новые: опубликованные (по расписанию — если включён автоимпорт) и архивные (кнопкой); вакансию OneBase с тем же названием и городом — связать.
        var fresh = (row.ImportVacancies || full ? active.Where(i => !known.ContainsKey(i.Id)).Select(i => (Item: i, State: HhVacancyRules.StateOf(i, HhVacancyLists.Active))) : [])
            .Concat(archived.Where(i => !known.ContainsKey(i.Id)).Select(i => (Item: i, State: VacancyHhStates.Archived))).ToList();
        if (fresh.Count == 0)
        {
            return Result();
        }

        var department = await ImportDepartmentAsync(row, ct);
        static bool OpenOnHh(string state) => state is VacancyHhStates.Active or VacancyHhStates.Closed;
        var sameOnHh = fresh.GroupBy(f => (HhVacancyRules.MatchKey(f.Item.Name, f.Item.Area), OpenOnHh(f.State))).ToDictionary(g => g.Key, g => g.Count());
        var unlinked = (await db.Vacancies.Where(v => v.Source == VacancySource.OneBase && v.HhVacancyId == null).ToListAsync(ct))
            .ToLookup(v => HhVacancyRules.MatchKey(v.Title, v.City));
        var taken = new HashSet<Guid>();
        foreach (var (item, state) in fresh)
        {
            try
            {
                var key = HhVacancyRules.MatchKey(item.Name, item.Area);
                var same = unlinked[key].Where(v => !taken.Contains(v.Id) && HhVacancyRules.CanLink(state, v.Status, v.ArchivedAt is not null)).ToList();
                switch (HhVacancyRules.Match(sameOnHh[(key, OpenOnHh(state))], same.Count))
                {
                    case HhMatchDecision.Link:
                        if (await LinkFoundAsync(same[0], employer, item, state, actorId, now, ct))
                        {
                            taken.Add(same[0].Id);
                            known[item.Id] = same[0];
                            linked++;
                        }

                        break;
                    case HhMatchDecision.Skip:
                        skipped++;
                        if (skippedTitles.Count < 10)
                        {
                            skippedTitles.Add(item.Area is null ? item.Name : $"{item.Name}, {item.Area}");
                        }

                        await SkippedAsync(item, same.Count, sameOnHh[(key, OpenOnHh(state))], actorId, ct);
                        break;
                    default:
                        if (department is null)
                        {
                            throw new FieldValidationException("Нет ни одного отдела — импортированной вакансии некуда относиться.");
                        }

                        if (await ImportAsync(row, employer, item, state, department.Id, actorId, now, ct) is { } created)
                        {
                            known[item.Id] = created;
                            imported++;
                            importedArchived += OpenOnHh(state) ? 0 : 1;
                        }

                        break;
                }
            }
            catch (Exception ex) when (ex is HhApiException or FieldValidationException)
            {
                errors++;
                lastError = ex.Message;
                await VacancyErrorAsync(null, item.Id, ex.Message, actorId, now, ct);
            }
            catch (Exception ex) when (ex is HhBlockedException or OneBase.Infrastructure.Recovery.RecoveryIsolatedException)
            {
                errors++;
                lastError = ex.Message;
                await EventAsync(null, item.Id, VacancyHhEventKinds.Error, $"Импорт вакансий остановлен: {ex.Message}", actorId, true, ct);
                break;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result();
    }

    /// <summary>Менеджеры, чьи вакансии видны аккаунту (vacancies_count не null); список недоступен или пуст — только свои (null = текущий менеджер).</summary>
    private async Task<List<string?>> ManagerIdsAsync(HhConnection row, string employer, CancellationToken ct)
    {
        var ids = new List<string?>();
        try
        {
            for (var page = 0; page < MaxPages; page++)
            {
                var current = page;
                var result = await RetryAsync(() => CallAsync(row, HhOperations.Managers, $"/employers/{employer}/managers",
                    (app, token) => api.ManagersAsync(app, token, employer, current, ct), ct), ct);
                ids.AddRange(result.Items.Where(m => m.Id.Length > 0 && m.VacanciesCount is not null).Select(m => (string?)m.Id));
                if (page + 1 >= result.Pages)
                {
                    break;
                }
            }
        }
        catch (HhApiException ex) when (ex.Status is 403 or 404)
        {
            logger.LogInformation("HH: список менеджеров недоступен ({Error}) — архив только подключённого менеджера", ex.Message);
            ids.Clear();
        }

        return ids.Count > 0 ? ids.Distinct().ToList() : [null];
    }

    /// <summary>
    /// Вакансия OneBase, заведённая вручную, — та же, что новая на HH (название и город совпали, подходящая ровно одна): связать вместо дубля. Поля
    /// и статус по-прежнему ведёт HR (источник — OneBase); HH сам не меняет ничего, только отметка состояния.
    /// </summary>
    private async Task<bool> LinkFoundAsync(Vacancy vacancy, string employer, HhEmployerVacancy item, string state, Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        (vacancy.HhEmployerId, vacancy.HhVacancyId, vacancy.HhState, vacancy.HhSyncedAt, vacancy.HhSyncError, vacancy.HhDataHash) =
            (employer, item.Id, state, now, null, null);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            await db.Entry(vacancy).ReloadAsync(ct); // эту вакансию HH уже связали параллельно — дубль не создаём
            return false;
        }

        await EventAsync(vacancy.Id, item.Id, VacancyHhEventKinds.Linked,
            $"Связана с вакансией HH {item.Id} «{item.Name}»{(item.Area is null ? string.Empty : $", {item.Area}")}: совпали название и город, дубль не создан. "
            + $"На HH — {HhVacancyRules.StateLabel(state)}.", actorId, false, ct);
        await audit.LogAsync(actorId is null ? ActorType.System : ActorType.User, actorId?.ToString() ?? "hh-sync", "recruitment.hh.linked", nameof(Vacancy),
            vacancy.Id.ToString(), new { hh = item.Id, employer, auto = true }, ct);
        return true;
    }

    /// <summary>Новая вакансия HH не импортирована — похожих несколько, какая из них она, неясно. В журнал — один раз на вакансию HH.</summary>
    private async Task SkippedAsync(HhEmployerVacancy item, int inOneBase, int onHh, Guid? actorId, CancellationToken ct)
    {
        if (await db.VacancyHhEvents.AnyAsync(e => e.HhVacancyId == item.Id && e.Kind == VacancyHhEventKinds.Skipped, ct))
        {
            return;
        }

        var what = $"«{item.Name}»{(item.Area is null ? string.Empty : $", {item.Area}")}";
        await EventAsync(null, item.Id, VacancyHhEventKinds.Skipped, inOneBase > 1
            ? $"Вакансия HH {item.Id} {what} не импортирована: в OneBase уже {inOneBase} вакансии с тем же названием и городом. Свяжите нужную с HH в её карточке."
            : $"Вакансия HH {item.Id} {what} не импортирована: на HH таких {onHh}, а в OneBase — одна такая же, и неясно, какая из них она. Свяжите её с HH в карточке вакансии.",
            actorId, false, ct);
    }

    /// <summary>
    /// Список вакансий HH постранично (временные ошибки — с повтором); wanted — остановиться, как только все нужные найдены. Опубликованные — всех
    /// доступных менеджеров (all_accessible), архив и удалённые — менеджера managerId (null — подключённого).
    /// </summary>
    private async Task<List<HhEmployerVacancy>> ListAsync(HhConnection row, string employer, string list, int maxPages, HashSet<string>? wanted, string? managerId,
        CancellationToken ct)
    {
        var operation = list switch
        {
            HhVacancyLists.Archived => HhOperations.VacanciesArchived,
            HhVacancyLists.Hidden => HhOperations.VacanciesHidden,
            _ => HhOperations.Vacancies,
        };
        var items = new List<HhEmployerVacancy>();
        for (var page = 0; page < Math.Min(maxPages, MaxPages); page++)
        {
            var current = page;
            var result = await RetryAsync(() => CallAsync(row, operation, $"/employers/{employer}/vacancies/{list}",
                (app, token) => api.EmployerVacanciesAsync(app, token, employer, list, current, managerId, list == HhVacancyLists.Active, ct), ct), ct);
            items.AddRange(result.Items);
            if (page + 1 >= result.Pages || (wanted is not null && wanted.All(id => items.Any(i => i.Id == id))))
            {
                break;
            }
        }

        return items;
    }

    /// <summary>
    /// Новая вакансия из HH: источник HeadHunter, AI-вопросы сами не заказываются. Опубликованная — по карточке HH целиком (описание, навыки,
    /// занятость); архивная — по полям списка без запроса карточки (архив бывает в сотни вакансий): «Закрыта» и в архиве OneBase, отпечаток пуст —
    /// опубликуют снова, и описание подтянется при сверке.
    /// </summary>
    private async Task<Vacancy?> ImportAsync(HhConnection row, string employer, HhEmployerVacancy item, string state, Guid departmentId, Guid? actorId,
        DateTimeOffset now, CancellationToken ct)
    {
        var closedOnHh = state is VacancyHhStates.Archived or VacancyHhStates.Hidden;
        var detail = closedOnHh ? null : await RetryAsync(() => CallAsync(row, HhOperations.VacancyView, $"/vacancies/{item.Id}",
            (app, token) => api.VacancyAsync(app, token, item.Id, ct), ct), ct);
        var (salaryFrom, salaryTo, currency) = detail is null ? (item.SalaryFrom, item.SalaryTo, item.Currency) : (detail.SalaryFrom, detail.SalaryTo, detail.Currency);
        var (from, to) = HhVacancyRules.SalaryUzs(salaryFrom, salaryTo, currency);
        var createdAt = detail?.CreatedAt ?? item.CreatedAt ?? now;
        var closedAt = closedOnHh ? item.ArchivedAt ?? now : (DateTimeOffset?)null;
        var vacancy = new Vacancy
        {
            Title = Clip(detail?.Name ?? item.Name, 200) ?? "—",
            DepartmentId = departmentId,
            CreatedById = actorId ?? row.ConnectedById ?? Guid.Empty,
            CreatedAt = createdAt,
            Description = Clip(detail?.Description, 8000),
            Requirements = detail is { Skills.Count: > 0 } ? Clip($"Ключевые навыки: {string.Join(", ", detail.Skills)}", 4000) : null,
            Conditions = HhVacancyRules.SalaryNote(salaryFrom, salaryTo, currency),
            SalaryFrom = from,
            SalaryTo = to,
            City = Clip(detail?.Area ?? item.Area, 100),
            EmploymentType = detail is null ? null : HhVacancyRules.Employment(detail.Employment, detail.Schedule),
            Status = closedOnHh ? VacancyStatus.Closed : state == VacancyHhStates.Closed ? VacancyStatus.Paused : VacancyStatus.Open,
            OpenedAt = createdAt,
            ClosedAt = closedAt,
            ArchivedAt = closedAt,
            Source = VacancySource.HeadHunter,
            HhEmployerId = employer,
            HhVacancyId = item.Id,
            HhState = state,
            HhSyncedAt = now,
            HhDataHash = closedOnHh ? null : HhVacancyRules.Hash(item),
        };
        db.Vacancies.Add(vacancy);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.Entry(vacancy).State = EntityState.Detached;
            if (await db.Vacancies.AsNoTracking().AnyAsync(v => v.HhEmployerId == employer && v.HhVacancyId == item.Id, ct))
            {
                return null; // параллельная синхронизация уже импортировала — дубль не создаём
            }

            throw;
        }

        await EventAsync(vacancy.Id, item.Id, VacancyHhEventKinds.Imported,
            $"Импортирована из HH: «{vacancy.Title}»{(vacancy.City is null ? string.Empty : $", {vacancy.City}")} — {HhVacancyRules.StateLabel(state)}.", actorId, false, ct);
        await audit.LogAsync(actorId is null ? ActorType.System : ActorType.User, actorId?.ToString() ?? "hh-sync", "recruitment.vacancy.imported", nameof(Vacancy),
            vacancy.Id.ToString(), new { vacancy.Code, hh = item.Id, employer }, ct);
        return vacancy;
    }

    /// <summary>
    /// Вакансия из HH: название, город или зарплата изменились на HH — поля HH обновляются из карточки HH (отдел, рекрутер, AI-настройки и
    /// критерии — поля OneBase, не трогаются). Вакансия OneBase, связанная с HH, — только состояние: её поля ведёт HR.
    /// </summary>
    private async Task<bool> RefreshAsync(HhConnection row, Vacancy vacancy, HhEmployerVacancy item, Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        var hash = HhVacancyRules.Hash(item);
        if (vacancy.Source != VacancySource.HeadHunter || vacancy.HhDataHash == hash)
        {
            return false;
        }

        var detail = await RetryAsync(() => CallAsync(row, HhOperations.VacancyView, $"/vacancies/{item.Id}",
            (app, token) => api.VacancyAsync(app, token, item.Id, ct), ct), ct);
        var (from, to) = HhVacancyRules.SalaryUzs(detail.SalaryFrom, detail.SalaryTo, detail.Currency);
        var fields = new List<string>();
        void Set<T>(T current, T value, Action<T> apply, string label)
        {
            if (!EqualityComparer<T>.Default.Equals(current, value))
            {
                apply(value);
                fields.Add(label);
            }
        }

        Set(vacancy.Title, Clip(detail.Name, 200) ?? vacancy.Title, v => vacancy.Title = v, "название");
        Set(vacancy.City, Clip(detail.Area, 100), v => vacancy.City = v, "город");
        Set((vacancy.SalaryFrom, vacancy.SalaryTo), (from, to), v => (vacancy.SalaryFrom, vacancy.SalaryTo) = v, "зарплата");
        Set(vacancy.Description, Clip(detail.Description, 8000), v => vacancy.Description = v, "описание");
        Set(vacancy.EmploymentType, HhVacancyRules.Employment(detail.Employment, detail.Schedule) ?? vacancy.EmploymentType, v => vacancy.EmploymentType = v, "занятость");
        vacancy.HhDataHash = hash;
        if (fields.Count == 0)
        {
            return false;
        }

        vacancy.UpdatedAt = now;
        await EventAsync(vacancy.Id, item.Id, VacancyHhEventKinds.Updated, $"Обновлено из HH: {string.Join(", ", fields)}.", actorId, false, ct);
        return true;
    }

    /// <summary>Новое состояние на HH → статус и архив в OneBase по правилам; одинаковое — только отметка о сверке.</summary>
    private async Task<bool> ApplyStateAsync(Vacancy vacancy, string state, Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        var before = vacancy.HhState;
        (vacancy.HhState, vacancy.HhSyncedAt, vacancy.HhSyncError) = (state, now, null);
        if (HhVacancyRules.Decide(vacancy.Source, vacancy.Status, vacancy.ArchivedAt is not null, before, state) is not { } t || before is null && vacancy.Source == VacancySource.OneBase)
        {
            return false;
        }

        var statusBefore = vacancy.Status;
        if (t.Status is { } status && status != vacancy.Status)
        {
            vacancy.Status = status;
            if (status == VacancyStatus.Closed)
            {
                vacancy.ClosedAt = now; // отклики не отклоняются, срок хранения кандидатов не запускается — решает HR
            }
            else
            {
                vacancy.OpenedAt ??= now;
                vacancy.ClosedAt = null;
            }
        }

        if (t.Archive)
        {
            vacancy.ArchivedAt ??= now;
        }

        if (t.Unarchive)
        {
            vacancy.ArchivedAt = null;
        }

        vacancy.UpdatedAt = now;
        var kind = t.Archive ? VacancyHhEventKinds.Archived : t.Unarchive ? VacancyHhEventKinds.Restored : VacancyHhEventKinds.State;
        await EventAsync(vacancy.Id, vacancy.HhVacancyId, kind, t.Message, actorId, false, ct);
        if (vacancy.Status != statusBefore)
        {
            await audit.LogAsync(actorId is null ? ActorType.System : ActorType.User, actorId?.ToString() ?? "hh-sync", "recruitment.vacancy.status", nameof(Vacancy),
                vacancy.Id.ToString(), new { vacancy.Code, from = statusBefore.ToString(), to = vacancy.Status.ToString(), hh = state, source = "hh" }, ct);
        }

        if (t.Notify)
        {
            await exceptions.RaiseAsync("hh", $"Вакансию «{vacancy.Title}» на HH {HhVacancyRules.StateLabel(state)}, а в OneBase она открыта: закройте её "
                                              + "или свяжите с новой вакансией HH.", vacancyId: vacancy.Id, dedupKey: $"hh:vacancy:{vacancy.Id:N}:{state}", ct: ct);
        }

        return t.Status is not null || t.Archive || t.Unarchive;
    }

    private async Task VacancyErrorAsync(Vacancy? vacancy, string hhVacancyId, string message, Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        if (vacancy is not null)
        {
            vacancy.HhSyncError = Clip(message, 500);
        }

        await EventAsync(vacancy?.Id, hhVacancyId, VacancyHhEventKinds.Error, vacancy is null ? $"Вакансия HH {hhVacancyId} не импортирована: {message}" : message,
            actorId, true, ct);
        logger.LogWarning("HH: вакансия {HhVacancy} — {Error}", hhVacancyId, message);
    }

    private Task EventAsync(Guid? vacancyId, string? hhVacancyId, string kind, string message, Guid? actorId, bool error, CancellationToken ct)
    {
        db.VacancyHhEvents.Add(new VacancyHhEvent
        {
            VacancyId = vacancyId, HhVacancyId = hhVacancyId, At = clock.GetUtcNow(), Kind = kind, Message = Clip(message, 1000) ?? kind, ActorId = actorId, Error = error,
        });
        return Task.CompletedTask;
    }

    /// <summary>Временная ошибка HH (5xx, обрыв, таймаут) — до двух повторов с паузой; остальное — сразу наверх.</summary>
    private static async Task<T> RetryAsync<T>(Func<Task<T>> call, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await call();
            }
            catch (Exception ex) when (attempt < SyncRetryDelays.Length && ex switch
                                       {
                                           HhApiException api => api.Status >= 500,
                                           HttpRequestException => true,
                                           TaskCanceledException => !ct.IsCancellationRequested,
                                           _ => false,
                                       })
            {
                await Task.Delay(SyncRetryDelays[attempt], ct);
            }
        }
    }

    private static string? Clip(string? value, int max) => value?.Trim() is { Length: > 0 } v ? v.Length <= max ? v : v[..max] : null;

    // ---------- Закрытие на HH из OneBase ----------

    /// <summary>
    /// «Закрыть и на HH»: перенести вакансию в архив HH (бесплатно, только кнопкой HR). Успех — только ответ HH 204: тогда состояние «в архиве»
    /// (вакансия из HH, уже закрытая в OneBase, — и в архив OneBase). Иначе — ошибка в журнале и ответе; повтор безопасен (архивирование не
    /// списывает и не повторяется дважды).
    /// </summary>
    public async Task<HhCloseResult> CloseOnHhAsync(RecruitmentContext ctx, Guid vacancyId, CancellationToken ct)
    {
        Recruit(ctx);
        var vacancy = await db.Vacancies.FirstOrDefaultAsync(v => v.Id == vacancyId, ct) ?? throw new FieldNotFoundException("Вакансия не найдена.");
        if (vacancy.HhVacancyId is not { } hhId)
        {
            throw new FieldValidationException("Вакансия не связана с HH.");
        }

        var now = clock.GetUtcNow();
        if (vacancy.HhState is VacancyHhStates.Archived or VacancyHhStates.Hidden)
        {
            return new HhCloseResult(true, $"На HH вакансия уже {HhVacancyRules.StateLabel(vacancy.HhState)}.");
        }

        var row = await RowAsync(ct);
        if (row.EmployerId is not { } employer || row.ProtectedAccessToken is null)
        {
            throw new FieldValidationException("HH.uz не подключён — подключите его в «Настройки → Интеграции → HR → HH.uz».");
        }

        if (vacancy.HhEmployerId is { } owner && owner != employer)
        {
            throw new FieldValidationException("Вакансия другого работодателя HH — закройте её на hh.uz под тем аккаунтом.");
        }

        using var scope = HhCallScope.Begin(true, ctx.UserId);
        string? failure;
        try
        {
            await CallAsync(row, HhOperations.VacancyArchive, $"/employers/{employer}/vacancies/archived/{hhId}", async (app, token) =>
            {
                await api.ArchiveVacancyAsync(app, token, employer, hhId, ct);
                return true;
            }, ct);
            failure = null;
        }
        catch (HhApiException ex)
        {
            failure = ex.Message;
        }
        catch (HhBlockedException ex)
        {
            failure = ex.Message;
        }
        catch (OneBase.Infrastructure.Recovery.RecoveryIsolatedException)
        {
            failure = "не отправлено: внешние запросы в этой копии закрыты";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            failure = "нет ответа HH — повторите (повтор безопасен)";
        }

        if (failure is not null)
        {
            vacancy.HhSyncError = Clip($"Закрытие на HH не подтверждено: {failure}", 500);
            await EventAsync(vacancy.Id, hhId, VacancyHhEventKinds.CloseFailed, $"HH не подтвердил закрытие: {failure}", ctx.UserId, true, ct);
            await db.SaveChangesAsync(ct);
            return new HhCloseResult(false, $"HH не подтвердил закрытие: {failure}");
        }

        (vacancy.HhState, vacancy.HhSyncedAt, vacancy.HhSyncError, vacancy.HhEmployerId) = (VacancyHhStates.Archived, now, null, employer);
        if (vacancy.Source == VacancySource.HeadHunter && vacancy.Status == VacancyStatus.Closed)
        {
            vacancy.ArchivedAt ??= now;
        }

        await EventAsync(vacancy.Id, hhId, VacancyHhEventKinds.ClosedOnHh, "HH подтвердил: вакансия перенесена в архив hh.uz.", ctx.UserId, false, ct);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.hh.vacancy_archived", nameof(Vacancy), vacancy.Id.ToString(), new { vacancy.Code, hh = hhId }, ct);
        return new HhCloseResult(true, "HH подтвердил: вакансия закрыта и перенесена в архив hh.uz.");
    }

    // ---------- Журнал ----------

    /// <summary>Журнал синхронизации вакансий: одной вакансии или всех (последние сначала).</summary>
    public async Task<IReadOnlyList<VacancyHhEventView>> SyncLogAsync(RecruitmentContext ctx, Guid? vacancyId, int take, CancellationToken ct)
    {
        if (!ctx.SeesCandidates && !ctx.CanManage)
        {
            throw new FieldForbiddenException("Нет доступа к подбору.");
        }

        var query = db.VacancyHhEvents.AsNoTracking();
        if (vacancyId is { } id)
        {
            query = query.Where(e => e.VacancyId == id);
        }

        var rows = await query.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        var ids = rows.Select(r => r.VacancyId).OfType<Guid>().Distinct().ToList();
        var vacancies = await db.Vacancies.AsNoTracking().Where(v => ids.Contains(v.Id)).Select(v => new { v.Id, v.Number, v.Title }).ToDictionaryAsync(v => v.Id, ct);
        var actorIds = rows.Select(r => r.ActorId).OfType<Guid>().Distinct().ToList();
        var actors = await db.Users.AsNoTracking().Where(u => actorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.Select(r =>
        {
            var v = r.VacancyId is { } vid ? vacancies.GetValueOrDefault(vid) : null;
            return new VacancyHhEventView(r.Id, r.At, r.VacancyId, v is null ? null : $"V{v.Number}", v?.Title, r.HhVacancyId, r.Kind, r.Message, r.Error,
                r.ActorId is { } a ? actors.GetValueOrDefault(a) : null);
        }).ToList();
    }
}
