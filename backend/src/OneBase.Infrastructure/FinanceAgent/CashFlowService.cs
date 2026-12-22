using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.FinanceAgent;
using OneBase.Domain.Audit;
using OneBase.Domain.Crm;
using OneBase.Domain.FinanceAgent;
using OneBase.Infrastructure.Persistence;

namespace OneBase.Infrastructure.FinanceAgent;

/// <summary>
/// ДДС «AI-финансиста»: справочники (статьи, счета, пороги), лента фактических операций и загрузка выписок, правила разнесения, обязательства
/// платёжного календаря и их сверка с оплатами, отчёт. Доступ к операциям — по уровню доступа к юрлицу (видеть, вносить, подтверждать);
/// справочники — право «Финансы: план». В факт входят только подтверждённые операции; AI статей не создаёт и подтверждённое не меняет.
/// </summary>
public sealed partial class CashFlowService(OneBaseDbContext db, IReportReader reader, IFileStorage storage, IAuditLogger audit, TimeProvider clock)
{
    /// <summary>Предел суммы операции и обязательства (10¹², в валюте).</summary>
    public const decimal MaxAmount = 1_000_000_000_000m;

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(FieldClock.Offset).DateTime);

    /// <summary>Сейчас в UTC: Npgsql пишет timestamptz только со смещением 0.</summary>
    private DateTimeOffset Now => clock.GetUtcNow().ToUniversalTime();

    // ---------- Доступ ----------

    private async Task<FinanceAgentActor> ActorAsync(Guid userId, CancellationToken ct) =>
        await db.FinanceAgentActorAsync(userId, ct) is { CanUse: true } actor ? actor : throw new FieldForbiddenException("Нет доступа к «AI-финансисту».");

    private static void RequirePlan(FinanceAgentActor actor)
    {
        if (!actor.CanPlan)
        {
            throw new FieldForbiddenException("Справочники ДДС (статьи, счета, правила, пороги) меняет сотрудник с правом «Финансы: план».");
        }
    }

    private static void Require(FinanceAgentActor actor, Guid legalEntityId, FinanceLegalEntityAccessLevel level)
    {
        if (actor.Can(legalEntityId, level))
        {
            return;
        }

        throw new FieldForbiddenException(level switch
        {
            FinanceLegalEntityAccessLevel.View => "Нет доступа к этому юрлицу.",
            FinanceLegalEntityAccessLevel.Submit => "Вносить операции этого юрлица нельзя: нужен доступ «присылать» или выше.",
            _ => "Подтверждать и менять подтверждённые операции этого юрлица может сотрудник с правом подтверждения.",
        });
    }

    private static List<Guid> Visible(FinanceAgentActor actor) => actor.Entities.Keys.ToList();

    /// <summary>Юрлица отбора: одно (с проверкой доступа) или все доступные.</summary>
    private static List<Guid> Scope(FinanceAgentActor actor, Guid? legalEntityId)
    {
        if (legalEntityId is { } id)
        {
            Require(actor, id, FinanceLegalEntityAccessLevel.View);
            return [id];
        }

        return Visible(actor);
    }

    // ---------- Общие проверки ----------

    public static string Code<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    private static T? Parse<T>(string? value, string what) where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim().Replace("_", "");
        return Enum.TryParse<T>(text, true, out var parsed) && Enum.IsDefined(parsed) && !int.TryParse(text, out _)
            ? parsed
            : throw new FieldValidationException($"{what}: неизвестное значение «{value.Trim()}».");
    }

    private static decimal Amount(decimal? value, string what)
    {
        var amount = value ?? throw new FieldValidationException($"{what}: укажите сумму.");
        if (amount <= 0 || amount >= MaxAmount)
        {
            throw new FieldValidationException($"{what}: сумма — больше нуля.");
        }

        return decimal.Round(amount, 2) == amount ? amount : throw new FieldValidationException($"{what}: не больше двух знаков после запятой.");
    }

    private static string Text(string? value, int max, string what)
    {
        var text = CashFlowText.Clean(value, int.MaxValue);
        if (text is null)
        {
            throw new FieldValidationException($"Укажите: {what}.");
        }

        return text.Length <= max ? text : throw new FieldValidationException($"{what}: не длиннее {max} символов.");
    }

    private static string? Optional(string? value, int max, string what)
    {
        var text = CashFlowText.Clean(value, int.MaxValue);
        return text is null || text.Length <= max ? text : throw new FieldValidationException($"{what}: не длиннее {max} символов.");
    }

    private static string? InnOf(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return CashFlowText.Inn(value) ?? throw new FieldValidationException("ИНН (СТИР) — от 9 до 14 цифр.");
    }

    private static string Like(string text) => $"%{text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";

    private static bool IsUnique(DbUpdateException e) => e.InnerException is DbException { SqlState: "23505" };

    private static string Money(decimal value) => value.ToString("#,0.##", CultureInfo.GetCultureInfo("ru-RU"));

    private Task AuditAsync(Guid userId, string action, string entity, Guid? id, object? data, CancellationToken ct) =>
        audit.LogAsync(ActorType.User, userId.ToString(), action, entity, id?.ToString(), data, ct);

    // ---------- Курсы ----------

    /// <summary>Курсы для пересчёта в сумы: 1С на дату (последний не позже даты), иначе курс плана; сум — 1.</summary>
    private sealed class RateBook(Dictionary<string, List<(DateOnly Date, decimal Rate)>> onec, Dictionary<string, decimal> plan)
    {
        public (decimal? Uzs, string? Source) Convert(decimal amount, string currency, DateOnly date)
        {
            if (currency == "UZS")
            {
                return (amount, "uzs");
            }

            return Rate(currency, date) is { } r ? (Math.Round(amount * r.Rate, 2), r.Source) : (null, null);
        }

        /// <summary>Курс валюты на дату: 1С (последний не позже даты), иначе курс плана; нет — null.</summary>
        public (decimal Rate, string Source)? Rate(string currency, DateOnly date)
        {
            if (onec.TryGetValue(currency, out var list))
            {
                var rate = list.LastOrDefault(r => r.Date <= date);
                if (rate.Rate > 0)
                {
                    return (rate.Rate, "onec");
                }
            }

            return plan.TryGetValue(currency, out var p) && p > 0 ? (p, "plan") : null;
        }

        /// <summary>Только курс плана (как платёжный календарь).</summary>
        public decimal? Plan(decimal amount, string currency) =>
            currency == "UZS" ? amount : plan.TryGetValue(currency, out var p) && p > 0 ? Math.Round(amount * p, 2) : null;
    }

    private async Task<RateBook> RatesAsync(IEnumerable<string> currencies, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var codes = currencies.Where(c => c != "UZS").Distinct().ToList();
        var plan = await db.FinanceRates.AsNoTracking().ToDictionaryAsync(r => r.Currency, r => r.Rate, ct);
        var onec = new Dictionary<string, List<(DateOnly, decimal)>>();
        if (codes.Count > 0)
        {
            var since = from.AddDays(-45);
            var rows = await db.OneCExchangeRates.AsNoTracking().Where(r => !r.IsDeleted && codes.Contains(r.Currency) && r.Date >= since && r.Date <= to)
                .Select(r => new { r.Currency, r.Date, r.Rate, r.Multiplier }).ToListAsync(ct);
            foreach (var g in rows.GroupBy(r => r.Currency))
            {
                onec[g.Key] = g.OrderBy(r => r.Date).Select(r => (r.Date, r.Multiplier > 0 ? r.Rate / r.Multiplier : r.Rate)).ToList();
            }
        }

        return new RateBook(onec, plan);
    }

    // ---------- Варианты для форм ----------

    public async Task<CashFlowOptions> OptionsAsync(Guid userId, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var visible = Visible(actor);
        var entities = await db.FinanceLegalEntities.AsNoTracking().Where(e => visible.Contains(e.Id)).OrderBy(e => e.SortOrder).ThenBy(e => e.Name)
            .Select(e => new { e.Id, e.Name }).ToListAsync(ct);
        var items = await db.CashFlowItems.AsNoTracking().Where(i => i.LegalEntityId == null || visible.Contains(i.LegalEntityId.Value))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Name).ToListAsync(ct);
        var accounts = await db.FinanceBankAccounts.AsNoTracking().Where(a => visible.Contains(a.LegalEntityId)).OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
            .Select(a => new CashFlowAccountOption(a.Id, a.LegalEntityId, a.Name, a.Currency, Code(a.Kind), a.Active)).ToListAsync(ct);
        var projects = await db.CrmDictionary.AsNoTracking().Where(d => d.Kind == CrmDictionaryKind.Direction && d.IsActive).OrderBy(d => d.SortOrder).ThenBy(d => d.Name)
            .Select(d => new CashFlowProjectOption(d.Id, d.Name)).ToListAsync(ct);
        var settings = await SettingsRowAsync(ct);
        return new CashFlowOptions(
            entities.Select(e => new CashFlowEntityOption(e.Id, e.Name, FinanceAgentAccess.LevelCode(actor.Entities[e.Id]))).ToList(),
            items.Select(ItemOption).ToList(), accounts, projects, actor.CanPlan, actor.CanApprove, actor.CanManage, actor.CanReadFinance,
            new CashFlowSettingsView(settings.AutoThreshold, settings.ReviewThreshold));
    }

    private static CashFlowItemOption ItemOption(CashFlowItem i)
    {
        var (group, sub) = CashFlowText.SplitItem(i.Name);
        return new CashFlowItemOption(i.Id, i.Name, group, sub, Code(i.Section), Code(i.Kind), i.LegalEntityId, i.Active);
    }

    // ---------- Пороги уверенности ----------

    private async Task<CashFlowSettings> SettingsRowAsync(CancellationToken ct) =>
        await db.CashFlowSettings.AsNoTracking().OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(ct) ?? new CashFlowSettings();

    public async Task<CashFlowSettingsView> SaveSettingsAsync(Guid userId, CashFlowSettingsView input, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        RequirePlan(actor);
        if (input.ReviewThreshold is < 50 or > 100 || input.AutoThreshold is < 50 or > 100 || input.ReviewThreshold > input.AutoThreshold)
        {
            throw new FieldValidationException("Пороги — от 50 до 100; порог предложения не выше порога автоматического разнесения.");
        }

        var row = await db.CashFlowSettings.OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(ct);
        if (row is null)
        {
            row = new CashFlowSettings();
            db.CashFlowSettings.Add(row);
        }

        var before = new { row.AutoThreshold, row.ReviewThreshold };
        (row.AutoThreshold, row.ReviewThreshold, row.UpdatedById, row.UpdatedAt) = (input.AutoThreshold, input.ReviewThreshold, userId, Now);
        await db.SaveChangesAsync(ct);
        await AuditAsync(userId, "cashflow.settings.updated", nameof(CashFlowSettings), row.Id, new { before, after = input }, ct);
        return new CashFlowSettingsView(row.AutoThreshold, row.ReviewThreshold);
    }

    // ---------- Статьи ----------

    public async Task<List<CashFlowItemView>> ItemsAsync(Guid userId, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var visible = Visible(actor);
        var rows = await db.CashFlowItems.AsNoTracking().Where(i => i.LegalEntityId == null || visible.Contains(i.LegalEntityId.Value))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Name)
            .Select(i => new
            {
                Item = i,
                Entity = i.LegalEntity!.Name,
                Operations = db.CashFlowOperations.Count(o => o.ItemId == i.Id && o.DeletedAt == null),
                Rules = db.ClassificationRules.Count(r => r.ItemId == i.Id),
            })
            .ToListAsync(ct);
        return rows.Select(r =>
        {
            var (group, sub) = CashFlowText.SplitItem(r.Item.Name);
            return new CashFlowItemView(r.Item.Id, r.Item.Name, group, sub, Code(r.Item.Section), Code(r.Item.Kind), r.Item.Hint, r.Item.LegalEntityId,
                r.Item.LegalEntityId is null ? null : r.Entity, r.Item.OneCItemId, r.Item.Active, r.Item.SortOrder, r.Operations, r.Rules);
        }).ToList();
    }

    private async Task<bool> ItemUsedAsync(Guid id, CancellationToken ct) =>
        await db.CashFlowOperations.AnyAsync(o => o.ItemId == id || o.SuggestedItemId == id, ct)
        || await db.ClassificationRules.AnyAsync(r => r.ItemId == id, ct)
        || await db.FinancePlannedPayments.AnyAsync(p => p.CashFlowItemId == id, ct);

    public async Task<Guid> SaveItemAsync(Guid userId, Guid? id, CashFlowItemInput input, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        RequirePlan(actor);
        var name = Text(input.Name, 200, "название статьи");
        var section = Parse<CashFlowSection>(input.Section, "Раздел") ?? throw new FieldValidationException("Укажите раздел: операционная, инвестиционная, финансовая или технические операции.");
        var kind = Parse<CashFlowItemKind>(input.Kind, "Тип") ?? throw new FieldValidationException("Укажите тип: поступление, платёж или перемещение.");
        if (kind == CashFlowItemKind.Transfer && section != CashFlowSection.Technical)
        {
            throw new FieldValidationException("Перемещение между своими счетами — только в разделе «Технические операции».");
        }

        if (input.LegalEntityId is { } entityId)
        {
            Require(actor, entityId, FinanceLegalEntityAccessLevel.View);
        }

        CashFlowItem item;
        if (id is { } existing)
        {
            item = await db.CashFlowItems.FirstOrDefaultAsync(i => i.Id == existing, ct) ?? throw new FieldNotFoundException("Статья не найдена.");
            if (item.LegalEntityId is { } own && !actor.Can(own, FinanceLegalEntityAccessLevel.View))
            {
                throw new FieldForbiddenException("Нет доступа к этому юрлицу.");
            }

            if ((item.Kind != kind || item.LegalEntityId != input.LegalEntityId) && await ItemUsedAsync(item.Id, ct))
            {
                throw new FieldConflictException("Статья уже использована: тип и юрлицо не меняют — создайте новую статью и выключите эту.");
            }

            item.UpdatedAt = Now;
        }
        else
        {
            item = new CashFlowItem { Name = name, Group = name };
            db.CashFlowItems.Add(item);
        }

        var before = id is null ? null : new { item.Name, Section = Code(item.Section), Kind = Code(item.Kind), item.Active };
        item.Name = name;
        item.Group = CashFlowText.SplitItem(name).Group;
        item.Section = section;
        item.Kind = kind;
        item.Hint = Optional(input.Hint, 1000, "Когда использовать");
        item.LegalEntityId = input.LegalEntityId;
        item.OneCItemId = Optional(input.OneCItemId, 128, "Статья 1С");
        item.Active = input.Active;
        item.SortOrder = Math.Clamp(input.SortOrder, -100_000, 100_000);
        item.UpdatedById = userId;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (IsUnique(e))
        {
            db.ChangeTracker.Clear();
            throw new FieldConflictException($"Статья «{name}» уже есть{(input.LegalEntityId is null ? " среди общих" : " у этого юрлица")}.");
        }

        await AuditAsync(userId, id is null ? "cashflow.item.created" : "cashflow.item.updated", nameof(CashFlowItem), item.Id,
            new { before, after = new { item.Name, Section = Code(section), Kind = Code(kind), item.Active } }, ct);
        return item.Id;
    }

    /// <summary>Удалить можно только неиспользованную статью; использованную выключают.</summary>
    public async Task DeleteItemAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        RequirePlan(actor);
        var item = await db.CashFlowItems.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new FieldNotFoundException("Статья не найдена.");
        if (item.LegalEntityId is { } own)
        {
            Require(actor, own, FinanceLegalEntityAccessLevel.View);
        }

        if (await ItemUsedAsync(id, ct))
        {
            throw new FieldConflictException("Статья уже использована (операции, правила или обязательства) — её не удаляют, а выключают.");
        }

        db.CashFlowItems.Remove(item);
        await db.SaveChangesAsync(ct);
        await AuditAsync(userId, "cashflow.item.deleted", nameof(CashFlowItem), id, new { item.Name }, ct);
    }

    /// <summary>
    /// Справочник статей из файла (лист с колонками «Статья», «Раздел», «Тип», «Когда использовать»): новые статьи создаются, имеющиеся с тем же
    /// разделом и типом пропускаются, расходящиеся — не меняются (в сообщениях). Строки без раздела и типа (заголовки групп) пропускаются.
    /// </summary>
    public async Task<CashFlowItemsImportResult> ImportItemsAsync(Guid userId, Stream content, string fileName, Guid? legalEntityId, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        RequirePlan(actor);
        if (legalEntityId is { } entityId)
        {
            Require(actor, entityId, FinanceLegalEntityAccessLevel.View);
        }

        var document = Read(content, fileName);
        var found = document.Sheets.Select(s => (Sheet: s, Header: CashFlowLayouts.DetectItems(s.Rows))).FirstOrDefault(x => x.Header is not null);
        if (found.Header is not { } header)
        {
            throw new FieldValidationException("Не нашли справочник статей: нужен лист с колонками «Статья», «Раздел» и «Тип».");
        }

        var existing = await db.CashFlowItems.Where(i => i.LegalEntityId == legalEntityId).ToListAsync(ct);
        var byName = existing.GroupBy(i => CashFlowText.Normalize(i.Name)).ToDictionary(g => g.Key, g => g.First());
        var nextSort = existing.Count == 0 ? 10 : existing.Max(i => i.SortOrder) + 10;
        var messages = new List<string>();
        int created = 0, same = 0, conflicts = 0;
        string Cell(IReadOnlyList<string> row, int? index) => index is { } i && i < row.Count ? row[i] : "";
        for (var r = header.HeaderRow + 1; r < found.Sheet.Rows.Count; r++)
        {
            var row = found.Sheet.Rows[r];
            var name = CashFlowText.Clean(Cell(row, header.Name), 200);
            var sectionText = Cell(row, header.Section);
            var kindText = Cell(row, header.Kind);
            if (name is null || (string.IsNullOrWhiteSpace(sectionText) && string.IsNullOrWhiteSpace(kindText)))
            {
                continue;
            }

            var section = CashFlowText.ParseSection(sectionText);
            var kind = CashFlowText.ParseKind(kindText);
            if (section is null || kind is null)
            {
                Note(messages, $"Строка {r + 1}: «{name}» — не распознаны раздел «{sectionText.Trim()}» или тип «{kindText.Trim()}».");
                conflicts++;
                continue;
            }

            if (kind == CashFlowItemKind.Transfer && section != CashFlowSection.Technical)
            {
                Note(messages, $"Строка {r + 1}: «{name}» — перемещение должно быть в разделе «Технические операции».");
                conflicts++;
                continue;
            }

            var key = CashFlowText.Normalize(name);
            if (byName.TryGetValue(key, out var have))
            {
                if (have.Section == section && have.Kind == kind)
                {
                    same++;
                }
                else
                {
                    conflicts++;
                    Note(messages, $"Строка {r + 1}: «{name}» уже есть с другим разделом или типом — не изменена.");
                }

                continue;
            }

            var item = new CashFlowItem
            {
                Name = name, Group = CashFlowText.SplitItem(name).Group, Section = section.Value, Kind = kind.Value, Hint = CashFlowText.Clean(Cell(row, header.Hint), 1000),
                LegalEntityId = legalEntityId, SortOrder = nextSort, UpdatedById = userId,
            };
            nextSort += 10;
            db.CashFlowItems.Add(item);
            byName[key] = item;
            created++;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (IsUnique(e))
        {
            db.ChangeTracker.Clear();
            throw new FieldConflictException("Справочник меняли одновременно — загрузите файл ещё раз.");
        }

        await AuditAsync(userId, "cashflow.items.imported", nameof(CashFlowItem), null, new { fileName, created, same, conflicts }, ct);
        return new CashFlowItemsImportResult(created, same, conflicts, messages);
    }

    private static void Note(List<string> messages, string text)
    {
        if (messages.Count < 100)
        {
            messages.Add(text);
        }
    }

    private ReportDocument Read(Stream content, string fileName)
    {
        try
        {
            var document = reader.Read(content, fileName, ImportMaxRows);
            if (document.Sheets.Any(s => s.Truncated))
            {
                throw new FieldValidationException($"В файле больше {ImportMaxRows:N0} строк на листе — разделите его на части.");
            }

            return document;
        }
        catch (NotSupportedException e)
        {
            throw new FieldValidationException(e.Message);
        }
    }

    // ---------- Счета ----------

    public async Task<List<FinanceAccountView>> AccountsAsync(Guid userId, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var visible = Visible(actor);
        var accounts = await db.FinanceBankAccounts.AsNoTracking().Where(a => visible.Contains(a.LegalEntityId)).OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
            .Select(a => new { Account = a, Entity = a.LegalEntity!.Name }).ToListAsync(ct);
        var balances = await BalancesAsync(accounts.Select(a => a.Account).ToList(), Today, ct);
        var counts = await db.CashFlowOperations.AsNoTracking().Where(o => o.AccountId != null && o.DeletedAt == null && visible.Contains(o.LegalEntityId))
            .GroupBy(o => o.AccountId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return accounts.Select(x => new FinanceAccountView(x.Account.Id, x.Account.LegalEntityId, x.Entity, x.Account.Name, Code(x.Account.Kind), x.Account.Currency,
            x.Account.Bank, x.Account.Number, x.Account.OpeningBalance, x.Account.OpeningDate, x.Account.Active, x.Account.SortOrder,
            balances.GetValueOrDefault(x.Account.Id), counts.GetValueOrDefault(x.Account.Id))).ToList();
    }

    /// <summary>
    /// Остаток счёта в его валюте на конец дня asOf: начальный остаток + подтверждённые операции с даты начального остатка. Без начального
    /// остатка — не считается (null). Операции в другой валюте (ошибка ввода) не учитываются.
    /// </summary>
    private async Task<Dictionary<Guid, decimal?>> BalancesAsync(IReadOnlyList<FinanceBankAccount> accounts, DateOnly asOf, CancellationToken ct)
    {
        var result = new Dictionary<Guid, decimal?>();
        var withOpening = accounts.Where(a => a.OpeningBalance is not null).ToList();
        foreach (var a in accounts.Where(a => a.OpeningBalance is null))
        {
            result[a.Id] = null;
        }

        if (withOpening.Count == 0)
        {
            return result;
        }

        var ids = withOpening.Select(a => a.Id).ToList();
        var sums = await db.CashFlowOperations.AsNoTracking()
            .Where(o => o.AccountId != null && ids.Contains(o.AccountId.Value) && o.DeletedAt == null && o.Status == CashFlowOperationStatus.Confirmed && o.Date <= asOf)
            .Select(o => new { AccountId = o.AccountId!.Value, o.Date, o.Currency, o.Direction, o.Amount }).ToListAsync(ct);
        foreach (var a in withOpening)
        {
            var moves = sums.Where(s => s.AccountId == a.Id && s.Currency == a.Currency && (a.OpeningDate is null || s.Date >= a.OpeningDate))
                .Sum(s => s.Direction == CashFlowDirection.In ? s.Amount : -s.Amount);
            result[a.Id] = a.OpeningDate is { } d && d > asOf ? null : a.OpeningBalance + moves;
        }

        return result;
    }

    public async Task<Guid> SaveAccountAsync(Guid userId, Guid? id, FinanceAccountInput input, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        RequirePlan(actor);
        Require(actor, input.LegalEntityId, FinanceLegalEntityAccessLevel.View);
        var name = Text(input.Name, 200, "название счёта");
        var kind = Parse<FinanceAccountKind>(input.Kind, "Вид счёта") ?? FinanceAccountKind.Bank;
        var currency = CashFlowText.Currency(input.Currency) ?? throw new FieldValidationException("Валюта счёта — трёхбуквенный код: UZS, USD, EUR, RUB…");
        if (input.OpeningBalance is { } opening && (Math.Abs(opening) >= MaxAmount || decimal.Round(opening, 2) != opening))
        {
            throw new FieldValidationException("Начальный остаток: не больше двух знаков после запятой.");
        }

        if (input.OpeningBalance is not null && input.OpeningDate is null)
        {
            throw new FieldValidationException("Укажите дату начального остатка.");
        }

        FinanceBankAccount account;
        if (id is { } existing)
        {
            account = await db.FinanceBankAccounts.FirstOrDefaultAsync(a => a.Id == existing, ct) ?? throw new FieldNotFoundException("Счёт не найден.");
            Require(actor, account.LegalEntityId, FinanceLegalEntityAccessLevel.View);
            if ((account.LegalEntityId != input.LegalEntityId || account.Currency != currency)
                && await db.CashFlowOperations.AnyAsync(o => o.AccountId == account.Id, ct))
            {
                throw new FieldConflictException("По счёту уже есть операции: юрлицо и валюту не меняют.");
            }

            account.UpdatedAt = Now;
        }
        else
        {
            account = new FinanceBankAccount { Name = name, Currency = currency };
            db.FinanceBankAccounts.Add(account);
        }

        account.LegalEntityId = input.LegalEntityId;
        account.Name = name;
        account.Kind = kind;
        account.Currency = currency;
        account.Bank = Optional(input.Bank, 200, "Банк");
        account.Number = Optional(input.Number, 64, "Номер счёта");
        account.OpeningBalance = input.OpeningBalance;
        account.OpeningDate = input.OpeningBalance is null ? null : input.OpeningDate;
        account.Active = input.Active;
        account.SortOrder = Math.Clamp(input.SortOrder, -100_000, 100_000);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (IsUnique(e))
        {
            db.ChangeTracker.Clear();
            throw new FieldConflictException($"Счёт «{name}» у этого юрлица уже есть.");
        }

        await AuditAsync(userId, id is null ? "cashflow.account.created" : "cashflow.account.updated", nameof(FinanceBankAccount), account.Id,
            new { account.Name, account.Currency, account.OpeningBalance, account.OpeningDate, account.Active }, ct);
        return account.Id;
    }

    public async Task DeleteAccountAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        RequirePlan(actor);
        var account = await db.FinanceBankAccounts.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw new FieldNotFoundException("Счёт не найден.");
        Require(actor, account.LegalEntityId, FinanceLegalEntityAccessLevel.View);
        if (await db.CashFlowOperations.AnyAsync(o => o.AccountId == id, ct) || await db.ClassificationRules.AnyAsync(r => r.AccountId == id, ct))
        {
            throw new FieldConflictException("По счёту есть операции или правила — его не удаляют, а выключают.");
        }

        db.FinanceBankAccounts.Remove(account);
        await db.SaveChangesAsync(ct);
        await AuditAsync(userId, "cashflow.account.deleted", nameof(FinanceBankAccount), id, new { account.Name }, ct);
    }
}
