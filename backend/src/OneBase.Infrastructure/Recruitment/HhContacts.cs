using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Domain.Audit;
using OneBase.Domain.Recruitment;
using OneBase.Infrastructure.Persistence;

namespace OneBase.Infrastructure.Recruitment;

/// <summary>Что увидит HR в окне подтверждения перед платным открытием контактов.</summary>
public sealed record HhContactQuote(Guid ProspectId, string? Title, string? Area, Guid? VacancyId, string? VacancyCode, string? VacancyTitle, int? Score,
    string? Recommendation, string? Reason, string Cost, int? PackageLeft, bool UnlimitedApi, int ContactsLeftToday, IReadOnlyList<string> PartlyHidden,
    bool CanOpen, string? Blocked, bool AlreadyOpened, string? Eligibility = null, string? EligibilityReason = null, string? Group = null, int? Confidence = null,
    DateTimeOffset? ResumeUpdatedAt = null, string? JobSearchStatus = null, string? Freshness = null, int MaxResumeAgeDays = HhResumeFreshness.DefaultMaxAgeDays);

/// <summary>Итог открытия: Opened — контакты получены (или уже были открыты), Failed — HH отказал или OneBase не отправил (не списано), Uncertain — ответа нет.</summary>
public sealed record HhContactResult(string Status, string Message, HhProspectContacts? Contacts);

/// <summary>Запись журнала платных открытий для экрана.</summary>
public sealed record HhOpeningView(Guid Id, DateTimeOffset At, string Status, string? User, Guid? ProspectId, string? Title, string ResumeId, string? VacancyCode,
    string? Error, DateTimeOffset? CompletedAt, string? VacancyTitle = null);

/// <summary>
/// Платное открытие контактов HeadHunter (этап 7): только с правом «Подбор персонала: открытие платных контактов HH» и после подтверждения в окне
/// (кандидат, вакансия, причина рекомендации, что будет списано, сколько осталось). Защита от двойного нажатия и повторного списания:
/// уже открыты — не открываем снова (показываем); по резюме идёт или «повисло» другое открытие — уникальный индекс журнала, второй запрос
/// не уходит; соискатель скрыл телефоны и почту, у человека запрет связи, исчерпано суточное число — не открываем. Запись журнала
/// сохраняется ДО запроса в HH (Sending): сбой сервера посреди запроса оставит «без ответа», а не пустоту. Ответ HH: успех — контакты
/// (зашифрованы) и полное резюме; отказ 4xx — «не открыто» (не списано, можно снова); 5xx, обрыв, таймаут — «без ответа»: возможно, списано —
/// вслепую не повторяем, HR нажимает «Проверить» (обычный просмотр резюме: открытые контакты HH показывает всем менеджерам компании).
/// </summary>
public sealed class HhContacts(
    OneBaseDbContext db,
    HhSearchStore store,
    HhMatchEvaluator evaluator,
    HhService hh,
    HhQuotaGuard guard,
    IAuditLogger audit,
    TimeProvider clock,
    ILogger<HhContacts> logger)
{
    /// <summary>«Отправляется» дольше этого — сервер прервался посреди запроса: считается «без ответа».</summary>
    public static readonly TimeSpan SendingTimeout = TimeSpan.FromMinutes(2);

    private static readonly HhContactOpeningStatus[] Active =
        [HhContactOpeningStatus.Confirmed, HhContactOpeningStatus.Sending, HhContactOpeningStatus.Opened, HhContactOpeningStatus.Uncertain];

    private static void Allowed(RecruitmentContext ctx)
    {
        if (!ctx.SeesCandidates || !ctx.CanOpenHhContacts)
        {
            throw new FieldForbiddenException("Открывать платные контакты HH может только сотрудник с правом «Подбор персонала: открытие платных контактов HH».");
        }
    }

    private sealed record Target(HhProspect Prospect, HhProspectResume Resume, HhResumeData Data, HhMatch? Match, Vacancy? Vacancy);

    private async Task<Target> TargetAsync(Guid prospectId, Guid? vacancyId, CancellationToken ct)
    {
        var p = await db.HhProspects.FirstOrDefaultAsync(x => x.Id == prospectId, ct) ?? throw new FieldNotFoundException("Найденный кандидат не найден.");
        // Без вакансии — соответствие, допущенное к открытию (если есть), иначе с лучшим процентом.
        var match = await db.HhMatches.AsNoTracking().Where(m => m.ProspectId == prospectId && (vacancyId == null || m.VacancyId == vacancyId))
            .OrderByDescending(m => m.Eligibility == ContactUnlockEligibility.Eligible).ThenByDescending(m => m.Score ?? -1).FirstOrDefaultAsync(ct);
        var resume = match is not null
            ? await db.HhProspectResumes.FirstAsync(r => r.Id == match.ResumeRowId, ct)
            : await db.HhProspectResumes.Where(r => r.ProspectId == prospectId).OrderByDescending(r => r.LastSeenAt).FirstAsync(ct);
        var data = HhSearchRules.FromDataJson(resume.DataJson) ?? throw new FieldValidationException("Резюме не читается — найдите кандидата заново.");
        var vacancy = match is null ? null : await db.Vacancies.AsNoTracking().FirstOrDefaultAsync(v => v.Id == match.VacancyId, ct);
        return new Target(p, resume, data with { ContactLinks = new HhContactLinks(resume.ContactUrl, null) }, match, vacancy);
    }

    /// <summary>
    /// Почему отраслевой анализ не допускает платное открытие (null — допущен): нет оценки по вакансии, нужна проверка HR, низкое соответствие,
    /// недостаточно данных. Допуск не означает списание — открытие всё равно только после подтверждения HR в окне.
    /// </summary>
    public static string? Eligibility(HhMatch? match) => match?.Eligibility switch
    {
        ContactUnlockEligibility.Eligible or ContactUnlockEligibility.AlreadyUnlocked => null,
        ContactUnlockEligibility.NeedsReview =>
            $"Нужна проверка HR: {match.EligibilityReason} Проверьте кандидата и нажмите «Проверено — допустить» — затем контакт можно открыть.",
        ContactUnlockEligibility.NotEligible => $"Низкое соответствие вакансии — платное открытие контакта не допускается. {match.EligibilityReason}",
        ContactUnlockEligibility.InsufficientData =>
            $"Недостаточно данных для оценки — сначала загрузите полное резюме (это не контакт), оценка обновится. {match.EligibilityReason}",
        _ when match is null => "Кандидат не оценён ни для одной вакансии — откройте его по вакансии.",
        _ => "Кандидат ещё не оценён для этой вакансии — откройте карточку позже.",
    };

    /// <summary>Свежесть резюме цели: дата обновления и статус поиска работы — последние полученные от HH по этому резюме.</summary>
    private HhFreshness Freshness(Target t, HhSearchSettings settings) =>
        store.Freshness(settings, t.Resume.HhUpdatedAt ?? t.Data.UpdatedAt, t.Resume.JobSearchStatus ?? t.Data.JobSearchStatus);

    /// <summary>
    /// Причина, по которой открыть нельзя (или null): уже открыты, запрет связи, контакты скрыты, резюме устарело или человек не ищет работу
    /// (07.12), не допущен отраслевым анализом, нет ссылки, идёт или «повисло» другое открытие.
    /// </summary>
    private async Task<string?> BlockedAsync(Target t, HhSearchSettings settings, CancellationToken ct)
    {
        if (t.Prospect.ContactsOpenedAt is not null)
        {
            return "Контакты уже открыты — повторно не списываются.";
        }

        if (t.Prospect.DoNotContact)
        {
            return "Этот человек просил не связываться с ним (запрет связи OneBase) — контакты не открываем.";
        }

        if (t.Data.ContactsHidden)
        {
            return "Соискатель скрыл телефоны и почту: HH всё равно спишет контакт, а связаться будет не по чему — не открываем.";
        }

        // Платим только за тех, кто правда ищет работу: резюме свежее срока из настроек и на HH не стоит «Не ищет работу».
        if (Freshness(t, settings) is { Ok: false } outdated)
        {
            return outdated.Reason;
        }

        // ContactUnlockEligibility: платное открытие — только у кандидата, допущенного отраслевым анализом (или HR после ручной проверки).
        if (Eligibility(t.Match) is { } notEligible)
        {
            return notEligible;
        }

        if (t.Resume.ContactUrl is null)
        {
            return "HH не дал ссылку на контакты этого резюме (нет доступа к контактам или резюме недоступно).";
        }

        var stale = clock.GetUtcNow() - SendingTimeout;
        // Сервер прервался: «подтверждено», но запрос в HH не уходил — ничего не списано, запись закрывается; «отправляется» — ответа не было.
        await db.HhContactOpenings.Where(o => o.ResumeId == t.Resume.ResumeId && o.Status == HhContactOpeningStatus.Confirmed && o.CreatedAt < stale)
            .ExecuteUpdateAsync(u => u.SetProperty(o => o.Status, HhContactOpeningStatus.Failed).SetProperty(o => o.Error, "Прервано до отправки в HH — ничего не списано."), ct);
        await db.HhContactOpenings.Where(o => o.ResumeId == t.Resume.ResumeId && o.Status == HhContactOpeningStatus.Sending && o.CreatedAt < stale)
            .ExecuteUpdateAsync(u => u.SetProperty(o => o.Status, HhContactOpeningStatus.Uncertain).SetProperty(o => o.Error, "Прервано посреди запроса в HH — ответа нет."), ct);
        var active = await db.HhContactOpenings.AsNoTracking().Where(o => o.ResumeId == t.Resume.ResumeId && Active.Contains(o.Status))
            .OrderByDescending(o => o.CreatedAt).FirstOrDefaultAsync(ct);
        return active?.Status switch
        {
            null => null,
            HhContactOpeningStatus.Uncertain => "Предыдущее открытие осталось без ответа HH — контакт мог быть списан. Нажмите «Проверить, открылись ли контакты»: вслепую не повторяем.",
            HhContactOpeningStatus.Opened => "Контакты этого резюме уже открывались — нажмите «Проверить, открылись ли контакты».",
            _ when active.CreatedAt < clock.GetUtcNow() - SendingTimeout => "Предыдущее открытие прервалось без ответа — нажмите «Проверить, открылись ли контакты».",
            _ => "Контакты уже открываются — дождитесь результата.",
        };
    }

    /// <summary>Окно подтверждения: кандидат, вакансия, причина рекомендации AI, что будет списано, остаток пакета и суточного числа; можно ли открыть.</summary>
    public async Task<HhContactQuote> QuoteAsync(RecruitmentContext ctx, Guid prospectId, Guid? vacancyId, CancellationToken ct)
    {
        Allowed(ctx);
        await evaluator.EvaluateProspectAsync(prospectId, ct);
        var t = await TargetAsync(prospectId, vacancyId, ct);
        var settings = await store.SettingsAsync(ct);
        var access = HhService.CachedAccess(settings);
        var left = Math.Max(0, settings.ContactsPerDay - await guard.UsedTodayAsync(HhOperations.Contacts, ct));
        var freshness = Freshness(t, settings);
        var blocked = await BlockedAsync(t, settings, ct) ?? (left <= 0 ? $"Суточное число платных открытий ({settings.ContactsPerDay}) исчерпано — завтра или увеличьте его в настройках поиска." : null);
        var details = HhMatchRules.Details(t.Match?.DetailsJson);
        var reason = details?.RecommendationText ?? t.Match?.Summary;
        var partly = t.Data.HiddenFields.Where(f => f is "names_and_photo" or "phones" or "email" or "other_contacts").Select(f => f switch
        {
            "names_and_photo" => "ФИО и фото",
            "phones" => "телефоны",
            "email" => "почта",
            _ => "прочие контакты",
        }).ToList();
        return new HhContactQuote(prospectId, t.Data.Title, t.Data.Area, t.Match?.VacancyId, t.Vacancy?.Code, t.Vacancy?.Title, t.Match?.Score,
            t.Match?.Recommendation is { } r ? HhMatchRules.RecommendationLabel(r) : null, reason,
            "Будет списан 1 контакт из услуги доступа к базе резюме HH — один раз на это резюме для всей компании (после открытия контакты видны всем менеджерам компании). Цену контакта HH через API не сообщает — она по вашему договору с HH.",
            access?.PackageLeft, access?.UnlimitedApi ?? false, left, partly, blocked is null, blocked, t.Prospect.ContactsOpenedAt is not null,
            t.Match?.Eligibility, t.Match?.EligibilityReason, t.Match?.MatchGroup, t.Match?.Confidence, t.Resume.HhUpdatedAt ?? t.Data.UpdatedAt,
            t.Resume.JobSearchStatus ?? t.Data.JobSearchStatus, freshness.State, settings.MaxResumeAgeDays);
    }

    /// <summary>Открыть контакты (после подтверждения HR в окне).</summary>
    public async Task<HhContactResult> OpenAsync(RecruitmentContext ctx, Guid prospectId, Guid? vacancyId, CancellationToken ct)
    {
        Allowed(ctx);
        await evaluator.EvaluateProspectAsync(prospectId, ct); // допуск — по свежей оценке
        var t = await TargetAsync(prospectId, vacancyId, ct);
        if (t.Prospect.ContactsOpenedAt is not null)
        {
            return new HhContactResult("Opened", "Контакты уже открыты — повторно не списываются.", await store.ContactsAsync(prospectId, ct));
        }

        var now = clock.GetUtcNow();
        if (await BlockedAsync(t, await store.SettingsAsync(ct), ct) is { } reason)
        {
            if (t.Data.ContactsHidden)
            {
                await RecordAsync(t, ctx.UserId, HhContactOpeningStatus.Hidden, reason, ct);
            }

            throw new FieldValidationException(reason);
        }

        var details = HhMatchRules.Details(t.Match?.DetailsJson);
        var opening = new HhContactOpening
        {
            ProspectId = prospectId, ResumeId = t.Resume.ResumeId, VacancyId = t.Match?.VacancyId, UserId = ctx.UserId, Status = HhContactOpeningStatus.Confirmed,
            Reason = Cut(details?.RecommendationText ?? t.Match?.Summary, 2000), CostNote = "1 контакт из услуги доступа к базе резюме HH", CreatedAt = now,
        };
        db.HhContactOpenings.Add(opening);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Параллельное нажатие: по этому резюме уже есть действующее открытие (уникальный индекс) — второй запрос в HH не уходит.
            db.Entry(opening).State = EntityState.Detached;
            throw new FieldConflictException("Контакты уже открываются — дождитесь результата.");
        }

        var permit = await store.PermitAsync(HhOperations.Contacts, true, opening.Id, ct);
        (opening.Status, opening.SentAt) = (HhContactOpeningStatus.Sending, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.hh_search.contacts_confirmed", nameof(HhProspect), prospectId.ToString(),
            new { opening.Id, opening.ResumeId, opening.VacancyId }, ct);

        HhResumeData opened;
        try
        {
            opened = await hh.OpenContactsAsync(t.Data, permit, ctx.UserId, ct);
        }
        catch (HhBlockedException ex)
        {
            return await FailAsync(opening, prospectId, ctx.UserId, null, $"Не отправлено: {ex.Message}", ct);
        }
        catch (FieldValidationException ex)
        {
            return await FailAsync(opening, prospectId, ctx.UserId, null, ex.Message, ct);
        }
        catch (OneBase.Infrastructure.Recovery.RecoveryIsolatedException ex)
        {
            // Копия для проверки: внешние запросы закрыты до отправки — ничего не ушло и не списано.
            return await FailAsync(opening, prospectId, ctx.UserId, null, $"Не отправлено: {ex.Message}", ct);
        }
        catch (HhApiException ex) when (ex.Status is 0 or (>= 400 and < 500))
        {
            // HH отказал (нет права на контакты, нет услуги, не найдено, слишком много запросов) — контакт не списан.
            return await FailAsync(opening, prospectId, ctx.UserId, ex.Status == 0 ? null : ex.Status, ex.Message, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // 5xx, обрыв, таймаут: HH мог выполнить запрос и списать контакт — вслепую не повторяем.
            var status = (ex as HhApiException)?.Status;
            (opening.Status, opening.CompletedAt, opening.HttpStatus, opening.Error) =
                (HhContactOpeningStatus.Uncertain, clock.GetUtcNow(), status, Cut($"Ответа HH нет: {ex.Message}", 1000));
            store.Event(prospectId, "contacts_failed", ctx.UserId, opening.VacancyId, null,
                "HH не ответил на открытие контактов — контакт мог быть списан. Повтор — только после «Проверить, открылись ли контакты».");
            await db.SaveChangesAsync(ct);
            logger.LogWarning("HH: открытие контактов {Resume} без ответа — {Error}", opening.ResumeId, ex.Message);
            return new HhContactResult("Uncertain",
                "HH не ответил — контакт мог быть списан. Повторно вслепую не открываем: нажмите «Проверить, открылись ли контакты».", null);
        }

        return await OpenedAsync(opening, t, opened, ctx.UserId, "Контакты открыты.", ct);
    }

    /// <summary>
    /// «Проверить, открылись ли контакты» (после «без ответа» или прерывания): обычный просмотр резюме без контактов (1 запрос пакета API HH, не
    /// контакт) — если компания уже открыла контакты, HH показывает их всем её менеджерам. Видны — «открыты» (без нового списания), нет —
    /// «не открыто» (не списано) и можно открыть снова.
    /// </summary>
    public async Task<HhContactResult> CheckAsync(RecruitmentContext ctx, Guid prospectId, CancellationToken ct)
    {
        Allowed(ctx);
        var t = await TargetAsync(prospectId, null, ct);
        var opening = await db.HhContactOpenings.Where(o => o.ProspectId == prospectId && Active.Contains(o.Status) && o.Status != HhContactOpeningStatus.Confirmed)
            .OrderByDescending(o => o.CreatedAt).FirstOrDefaultAsync(ct);
        if (opening is null || t.Prospect.ContactsOpenedAt is not null)
        {
            throw new FieldValidationException("Проверять нечего: незавершённого открытия контактов нет.");
        }

        if (opening.Status == HhContactOpeningStatus.Sending && opening.CreatedAt >= clock.GetUtcNow() - SendingTimeout)
        {
            throw new FieldValidationException("Открытие ещё идёт — дождитесь результата.");
        }

        var permit = await store.PermitAsync(HhOperations.ResumeViewFound, true, null, ct);
        HhResumeData seen;
        try
        {
            seen = await hh.FoundResumeAsync(t.Resume.ApiUrl ?? t.Resume.ResumeId, permit, ctx.UserId, ct);
        }
        catch (Exception ex) when (ex is HhBlockedException or HhApiException or HttpRequestException)
        {
            throw new FieldValidationException($"Проверить не удалось: {ex.Message}");
        }

        if (seen.Contacts.Count > 0 || seen.ContactViewStatus == "FULL")
        {
            return await OpenedAsync(opening, t, seen, ctx.UserId, "Проверка: контакты были открыты — сохранены, повторно не списаны.", ct);
        }

        return await FailAsync(opening, prospectId, ctx.UserId, null, "Проверка: HH не показывает контакты — открытия не было, ничего не списано. Можно открыть снова.", ct);
    }

    private async Task<HhContactResult> OpenedAsync(HhContactOpening opening, Target t, HhResumeData opened, Guid actorId, string message, CancellationToken ct)
    {
        var tracked = await db.HhContactOpenings.FirstAsync(o => o.Id == opening.Id, ct);
        (tracked.Status, tracked.CompletedAt, tracked.HttpStatus, tracked.Error) = (HhContactOpeningStatus.Opened, clock.GetUtcNow(), 200, null);
        await db.SaveChangesAsync(ct);
        await store.StoreContactsAsync(t.Prospect.Id, opened, actorId, ct);
        if (opened.Id == t.Resume.ResumeId)
        {
            await store.RecordFullAsync(t.Resume.Id, opened, actorId, ct); // ответ с контактами — это и полное резюме (без нового запроса)
        }

        var contacts = await store.ContactsAsync(t.Prospect.Id, ct);
        store.Event(t.Prospect.Id, "contacts_opened", actorId, tracked.VacancyId, null,
            contacts is { Contacts.Count: 0 } ? $"{message} HH не прислал телефонов и почты." : message);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, actorId.ToString(), "recruitment.hh_search.contacts_opened", nameof(HhProspect), t.Prospect.Id.ToString(),
            new { tracked.Id, tracked.ResumeId, contacts = contacts?.Contacts.Count ?? 0, t.Match?.Eligibility, t.Match?.Score }, ct);
        await evaluator.EvaluateProspectAsync(t.Prospect.Id, ct); // «контакт уже открыт» — у всех вакансий человека
        return new HhContactResult("Opened", message, contacts);
    }

    private async Task<HhContactResult> FailAsync(HhContactOpening opening, Guid prospectId, Guid actorId, int? status, string error, CancellationToken ct)
    {
        var tracked = await db.HhContactOpenings.FirstAsync(o => o.Id == opening.Id, ct);
        (tracked.Status, tracked.CompletedAt, tracked.HttpStatus, tracked.Error) = (HhContactOpeningStatus.Failed, clock.GetUtcNow(), status, Cut(error, 1000));
        store.Event(prospectId, "contacts_failed", actorId, tracked.VacancyId, null, $"Контакты не открыты (не списано): {error}");
        await db.SaveChangesAsync(ct);
        return new HhContactResult("Failed", error, null);
    }

    /// <summary>Попытка без запроса в HH (контакты скрыты) — в журнал, без блокировки следующих (статус не «действующий»).</summary>
    private async Task RecordAsync(Target t, Guid actorId, HhContactOpeningStatus status, string error, CancellationToken ct)
    {
        db.HhContactOpenings.Add(new HhContactOpening
        {
            ProspectId = t.Prospect.Id, ResumeId = t.Resume.ResumeId, VacancyId = t.Match?.VacancyId, UserId = actorId, Status = status, Error = Cut(error, 1000),
            CreatedAt = clock.GetUtcNow(), CompletedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Журнал платных открытий (кто, когда, кого, по какой вакансии, итог) — для экрана настроек.</summary>
    public async Task<IReadOnlyList<HhOpeningView>> JournalAsync(RecruitmentContext ctx, int take, CancellationToken ct)
    {
        if (!ctx.SeesCandidates)
        {
            throw new FieldForbiddenException("Нет доступа к подбору.");
        }

        var rows = await db.HhContactOpenings.AsNoTracking().OrderByDescending(o => o.CreatedAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        var users = rows.Select(r => r.UserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => users.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var prospects = rows.Where(r => r.ProspectId != null).Select(r => r.ProspectId!.Value).Distinct().ToList();
        var titles = await db.HhProspects.AsNoTracking().Where(p => prospects.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Title, ct);
        var vacancies = rows.Where(r => r.VacancyId != null).Select(r => r.VacancyId!.Value).Distinct().ToList();
        var codes = await db.Vacancies.AsNoTracking().Where(v => vacancies.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => new { Code = $"V{v.Number}", v.Title }, ct);
        return rows.Select(r => new HhOpeningView(r.Id, r.CreatedAt, r.Status.ToString(), names.GetValueOrDefault(r.UserId), r.ProspectId,
            r.ProspectId is { } p ? titles.GetValueOrDefault(p) : null, r.ResumeId, r.VacancyId is { } v ? codes.GetValueOrDefault(v)?.Code : null, r.Error, r.CompletedAt,
            r.VacancyId is { } vt ? codes.GetValueOrDefault(vt)?.Title : null)).ToList();
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
