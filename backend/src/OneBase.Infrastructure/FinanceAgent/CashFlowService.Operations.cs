using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.FinanceAgent;
using OneBase.Domain.Crm;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Infrastructure.FinanceAgent;

// Лента фактических операций: отбор, карточка, ввод и правка (с проверкой версии), подтверждение, отклонение, удаление, разнесение по статьям.
public sealed partial class CashFlowService
{
    private sealed record OpRow(
        CashFlowOperation Op,
        string Entity,
        string? Account,
        string? Project,
        string? Item,
        CashFlowSection? ItemSection,
        string? Suggested,
        string? CreatedBy,
        string? ConfirmedBy);

    private IQueryable<CashFlowOperation> Operations(IReadOnlyCollection<Guid> entities) =>
        db.CashFlowOperations.AsNoTracking().Where(o => o.DeletedAt == null && entities.Contains(o.LegalEntityId));

    private static IQueryable<OpRow> Rows(IQueryable<CashFlowOperation> query) => query.Select(o => new OpRow(o, o.LegalEntity!.Name, o.Account!.Name, o.Project!.Name,
        o.Item!.Name, o.ItemId == null ? null : (CashFlowSection?)o.Item!.Section, o.SuggestedItem!.Name, o.CreatedBy!.FullName, o.ConfirmedBy!.FullName));

    private static CashFlowOperationView View(FinanceAgentActor actor, OpRow r)
    {
        var o = r.Op;
        var level = o.Status == CashFlowOperationStatus.Pending ? FinanceLegalEntityAccessLevel.Submit : FinanceLegalEntityAccessLevel.Approve;
        return new CashFlowOperationView(o.Id, o.LegalEntityId, r.Entity, o.AccountId, r.Account, o.Date, Code(o.Direction), o.Amount, o.Currency, o.AmountUzs, o.RateSource,
            o.Counterparty, o.CounterpartyInn, o.ProjectId, r.Project, o.Purpose, o.DocumentNumber, o.BankReference, o.ItemId, r.Item,
            r.ItemSection is { } section ? Code(section) : null, Code(o.ClassifiedBy), o.SuggestedItemId, r.Suggested, o.Confidence, o.ClassificationNote, Code(o.Status),
            Code(o.Source), o.MatchedAmount, r.CreatedBy, r.ConfirmedBy, o.ConfirmedAt, o.CreatedAt, o.Version,
            o.Status != CashFlowOperationStatus.Rejected && actor.Can(o.LegalEntityId, level),
            o.Status != CashFlowOperationStatus.Confirmed && actor.Can(o.LegalEntityId, FinanceLegalEntityAccessLevel.Approve));
    }

    public async Task<CashFlowOperationPage> OperationsAsync(Guid userId, CashFlowOperationSearch s, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var q = Operations(Scope(actor, s.LegalEntityId));
        if (s.AccountId is { } account)
        {
            q = q.Where(o => o.AccountId == account);
        }

        if (s.From is { } from)
        {
            q = q.Where(o => o.Date >= from);
        }

        if (s.To is { } to)
        {
            q = q.Where(o => o.Date <= to);
        }

        if (Parse<CashFlowDirection>(s.Direction, "Направление") is { } direction)
        {
            q = q.Where(o => o.Direction == direction);
        }

        if (s.ItemId is { } item)
        {
            q = q.Where(o => o.ItemId == item);
        }

        if (s.ImportId is { } import)
        {
            q = q.Where(o => o.ImportId == import);
        }

        if (!string.IsNullOrWhiteSpace(s.Search))
        {
            var like = Like(s.Search);
            var inn = CashFlowText.Inn(s.Search);
            q = q.Where(o => (o.Counterparty != null && EF.Functions.ILike(o.Counterparty, like)) || (o.Purpose != null && EF.Functions.ILike(o.Purpose, like))
                             || (o.DocumentNumber != null && EF.Functions.ILike(o.DocumentNumber, like)) || (inn != null && o.CounterpartyInn == inn));
        }

        // Итоги — по отбору без статуса и фильтра: вкладки «ждут», «без статьи» показывают свои числа.
        var totals = await q.GroupBy(_ => 1).Select(g => new
        {
            In = g.Sum(o => o.Status == CashFlowOperationStatus.Confirmed && o.Direction == CashFlowDirection.In ? o.AmountUzs ?? 0 : 0),
            Out = g.Sum(o => o.Status == CashFlowOperationStatus.Confirmed && o.Direction == CashFlowDirection.Out ? o.AmountUzs ?? 0 : 0),
            Unclassified = g.Count(o => o.ItemId == null && o.Status != CashFlowOperationStatus.Rejected),
            Suggested = g.Count(o => o.ItemId == null && o.SuggestedItemId != null && o.Status != CashFlowOperationStatus.Rejected),
            Pending = g.Count(o => o.Status == CashFlowOperationStatus.Pending),
            MissingRate = g.Count(o => o.AmountUzs == null && o.Status != CashFlowOperationStatus.Rejected),
        }).FirstOrDefaultAsync(ct);

        q = s.Status?.Trim().ToLowerInvariant() switch
        {
            null or "" => q.Where(o => o.Status != CashFlowOperationStatus.Rejected),
            "all" => q,
            _ => Parse<CashFlowOperationStatus>(s.Status, "Статус") is { } status ? q.Where(o => o.Status == status) : q,
        };
        q = s.Filter?.Trim().ToLowerInvariant() switch
        {
            null or "" or "all" => q,
            "unclassified" => q.Where(o => o.ItemId == null),
            "suggested" => q.Where(o => o.ItemId == null && o.SuggestedItemId != null),
            "unmatched" => q.Where(o => o.Status == CashFlowOperationStatus.Confirmed && o.MatchedAmount < o.Amount),
            "missing_rate" => q.Where(o => o.AmountUzs == null),
            _ => throw new FieldValidationException("Фильтр: unclassified, suggested, unmatched или missing_rate."),
        };
        var total = await q.CountAsync(ct);
        var rows = await Rows(q.OrderByDescending(o => o.Date).ThenByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id).Skip(Math.Max(s.Skip, 0))
            .Take(Math.Clamp(s.Take, 1, 200))).ToListAsync(ct);
        return new CashFlowOperationPage(rows.Select(r => View(actor, r)).ToList(), total,
            new CashFlowOperationTotals(totals?.In ?? 0, totals?.Out ?? 0, totals?.Unclassified ?? 0, totals?.Suggested ?? 0, totals?.Pending ?? 0, totals?.MissingRate ?? 0));
    }

    public async Task<CashFlowOperationCard> OperationAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var row = await Rows(Operations(Visible(actor)).Where(o => o.Id == id)).FirstOrDefaultAsync(ct) ?? throw new FieldNotFoundException("Операция не найдена.");
        var history = await db.CashFlowOperationChanges.AsNoTracking().Where(c => c.OperationId == id).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new CashFlowChangeView(c.CreatedAt, c.User!.FullName, c.Action, c.Field, c.Before, c.After)).ToListAsync(ct);
        var matches = await MatchViewsAsync(db.PaymentMatches.AsNoTracking().Where(m => m.OperationId == id), ct);
        var op = row.Op;
        var obligations = op.Status == CashFlowOperationStatus.Confirmed && op.MatchedAmount < op.Amount && actor.Can(op.LegalEntityId, FinanceLegalEntityAccessLevel.Approve)
            ? await ObligationCandidatesAsync(actor, op, ct)
            : [];
        return new CashFlowOperationCard(View(actor, row), history, matches, await DuplicatesAsync(op, ct), obligations);
    }

    /// <summary>
    /// Похожие операции (возможный двойной учёт): то же юрлицо, направление, сумма и валюта, дата ±3 дня, контрагент тот же или не указан.
    /// Строки одной загрузки не сравниваются (одинаковые строки файла — разные операции).
    /// </summary>
    private async Task<List<CashFlowDuplicateView>> DuplicatesAsync(CashFlowOperation o, CancellationToken ct)
    {
        var from = o.Date.AddDays(-3);
        var to = o.Date.AddDays(3);
        var rows = await db.CashFlowOperations.AsNoTracking()
            .Where(x => x.Id != o.Id && x.LegalEntityId == o.LegalEntityId && x.DeletedAt == null && x.Status != CashFlowOperationStatus.Rejected
                        && x.Direction == o.Direction && x.Amount == o.Amount && x.Currency == o.Currency && x.Date >= from && x.Date <= to
                        && (o.ImportId == null || x.ImportId == null || x.ImportId != o.ImportId))
            .OrderBy(x => x.Date).Take(20).ToListAsync(ct);
        var key = CashFlowText.CounterpartyKey(o.Counterparty);
        return rows.Where(x => SameCounterparty(key, x.Counterparty))
            .Select(x => new CashFlowDuplicateView(x.Id, x.Date, Code(x.Direction), x.Amount, x.Currency, x.Counterparty, x.Purpose, Code(x.Status), Code(x.Source))).ToList();
    }

    private static bool SameCounterparty(string key, string? other)
    {
        var k = CashFlowText.CounterpartyKey(other);
        return key.Length == 0 || k.Length == 0 || key.Contains(k, StringComparison.Ordinal) || k.Contains(key, StringComparison.Ordinal);
    }

    // ---------- Ввод и правка ----------

    public async Task<Guid> CreateOperationAsync(Guid userId, CashFlowOperationInput input, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        Require(actor, input.LegalEntityId, FinanceLegalEntityAccessLevel.Submit);
        if (input.Confirm)
        {
            Require(actor, input.LegalEntityId, FinanceLegalEntityAccessLevel.Approve);
        }

        var op = new CashFlowOperation { LegalEntityId = input.LegalEntityId, Currency = "UZS", Source = CashFlowOperationSource.Manual, CreatedById = userId };
        await ApplyAsync(op, input, ct);
        if (op.ItemId is not null)
        {
            (op.ClassifiedBy, op.ClassificationNote) = (CashFlowClassifiedBy.Manual, "Статья выбрана вручную.");
        }
        else
        {
            var classifier = await ClassifierAsync([op.LegalEntityId], ct);
            Classify(op, classifier.Classify(op));
        }

        db.CashFlowOperations.Add(op);
        Change(op, userId, "created", null, null, Summary(op));
        if (input.Confirm)
        {
            SetConfirmed(op, userId);
            Change(op, userId, "confirmed", "status", null, "подтверждена");
        }

        await db.SaveChangesAsync(ct);
        await AuditAsync(userId, "cashflow.operation.created", nameof(CashFlowOperation), op.Id,
            new { op.Date, Direction = Code(op.Direction), op.Amount, op.Currency, Status = Code(op.Status) }, ct);
        return op.Id;
    }

    public async Task UpdateOperationAsync(Guid userId, Guid id, CashFlowOperationInput input, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var op = await EditableAsync(actor, id, input.Version, ct);
        if (input.LegalEntityId != op.LegalEntityId)
        {
            throw new FieldValidationException("Юрлицо операции не меняют — удалите операцию и внесите заново.");
        }

        var before = await DescribeAsync(op, ct);
        var (amount, currency, direction, item) = (op.Amount, op.Currency, op.Direction, op.ItemId);
        await ApplyAsync(op, input, ct);
        if (op.MatchedAmount > 0 && (op.Amount != amount || op.Currency != currency || op.Direction != direction))
        {
            throw new FieldConflictException("Операция сверена с обязательствами: сумму, валюту и направление меняют после снятия сверки.");
        }

        if (op.ItemId != item)
        {
            (op.ClassifiedBy, op.SuggestedItemId, op.RuleId, op.Confidence) = (op.ItemId is null ? CashFlowClassifiedBy.None : CashFlowClassifiedBy.Manual, null, null, null);
            op.ClassificationNote = op.ItemId is null ? "Статья снята вручную." : "Статья выбрана вручную.";
        }

        var after = await DescribeAsync(op, ct);
        foreach (var (field, value) in after.Where(a => before.GetValueOrDefault(a.Key) != a.Value))
        {
            Change(op, userId, "updated", field, before.GetValueOrDefault(field), value);
        }

        if (input.Confirm && op.Status != CashFlowOperationStatus.Confirmed)
        {
            Require(actor, op.LegalEntityId, FinanceLegalEntityAccessLevel.Approve);
            SetConfirmed(op, userId);
            Change(op, userId, "confirmed", "status", "ждёт подтверждения", "подтверждена");
        }

        await SaveVersionedAsync(op, ct);
    }

    /// <summary>Операция для правки: видна, не отклонена, версия совпадает; ждущую меняет «вносить», подтверждённую — «подтверждать».</summary>
    private async Task<CashFlowOperation> EditableAsync(FinanceAgentActor actor, Guid id, int? version, CancellationToken ct)
    {
        var op = await db.CashFlowOperations.FirstOrDefaultAsync(o => o.Id == id && o.DeletedAt == null, ct) ?? throw new FieldNotFoundException("Операция не найдена.");
        Require(actor, op.LegalEntityId, FinanceLegalEntityAccessLevel.View);
        if (op.Status == CashFlowOperationStatus.Rejected)
        {
            throw new FieldConflictException("Операция отклонена — сначала верните её на проверку.");
        }

        Require(actor, op.LegalEntityId, op.Status == CashFlowOperationStatus.Pending ? FinanceLegalEntityAccessLevel.Submit : FinanceLegalEntityAccessLevel.Approve);
        CheckVersion(op, version);
        return op;
    }

    private void CheckVersion(CashFlowOperation op, int? version)
    {
        if (version is null || version != op.Version)
        {
            throw new FieldConflictException("Операцию уже изменили — обновите страницу.");
        }

        // Версия из формы — ожидаемая в базе: одновременная правка второго сотрудника отклонится при записи.
        db.Entry(op).Property(o => o.Version).OriginalValue = version.Value;
    }

    private async Task SaveVersionedAsync(CashFlowOperation op, CancellationToken ct)
    {
        op.Version++;
        op.UpdatedAt = Now;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            throw new FieldConflictException("Операцию уже изменили — обновите страницу.");
        }
    }

    /// <summary>Поля из формы: дата (не в будущем), направление, сумма, счёт юрлица (валюта — валюта счёта), сумма в сумах, контрагент, проект,
    /// назначение, номера, статья (доступная юрлицу и подходящая направлению).</summary>
    private async Task ApplyAsync(CashFlowOperation op, CashFlowOperationInput input, CancellationToken ct)
    {
        var date = input.Date ?? throw new FieldValidationException("Укажите дату операции.");
        if (date > Today || date.Year < 2000)
        {
            throw new FieldValidationException("Дата операции — не в будущем.");
        }

        var direction = Parse<CashFlowDirection>(input.Direction, "Направление") ?? throw new FieldValidationException("Укажите: поступление или списание.");
        var amount = Amount(input.Amount, "Операция");
        FinanceBankAccount? account = null;
        if (input.AccountId is { } accountId)
        {
            account = await db.FinanceBankAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId, ct) ?? throw new FieldNotFoundException("Счёт не найден.");
            if (account.LegalEntityId != op.LegalEntityId)
            {
                throw new FieldValidationException("Счёт принадлежит другому юрлицу.");
            }
        }

        var currency = string.IsNullOrWhiteSpace(input.Currency)
            ? account?.Currency ?? "UZS"
            : CashFlowText.Currency(input.Currency) ?? throw new FieldValidationException("Валюта — трёхбуквенный код: UZS, USD, EUR, RUB…");
        if (account is not null && account.Currency != currency)
        {
            throw new FieldValidationException($"Валюта операции — валюта счёта ({account.Currency}).");
        }

        decimal? uzs;
        string? rateSource;
        if (currency == "UZS")
        {
            (uzs, rateSource) = (amount, "uzs");
        }
        else if (input.AmountUzs is { } manual)
        {
            (uzs, rateSource) = (Amount(manual, "Сумма в сумах"), "manual");
        }
        else
        {
            (uzs, rateSource) = (await RatesAsync([currency], date, date, ct)).Convert(amount, currency, date);
        }

        if (input.ProjectId is { } projectId && projectId != op.ProjectId
            && !await db.CrmDictionary.AnyAsync(d => d.Id == projectId && d.Kind == CrmDictionaryKind.Direction && d.IsActive, ct))
        {
            throw new FieldValidationException("Проект (направление) не найден.");
        }

        if (input.ItemId is { } itemId && itemId != op.ItemId)
        {
            await CheckItemAsync(op.LegalEntityId, itemId, direction, ct);
        }
        else if (op.ItemId is { } current && direction != op.Direction)
        {
            await CheckItemAsync(op.LegalEntityId, current, direction, ct, active: false);
        }

        op.Date = date;
        op.Direction = direction;
        op.Amount = amount;
        op.Currency = currency;
        op.AccountId = account?.Id;
        (op.AmountUzs, op.RateSource) = (uzs, rateSource);
        op.Counterparty = Optional(input.Counterparty, 300, "Контрагент");
        op.CounterpartyInn = InnOf(input.CounterpartyInn);
        op.ProjectId = input.ProjectId;
        op.Purpose = Optional(input.Purpose, 2000, "Назначение");
        op.DocumentNumber = Optional(input.DocumentNumber, 100, "Номер документа");
        op.BankReference = Optional(input.BankReference, 100, "Номер операции в банке");
        op.ItemId = input.ItemId;
        if (op.ItemId is not null)
        {
            op.SuggestedItemId = null;
        }
    }

    /// <summary>Статья: есть, доступна юрлицу (общая или его), включена (для нового выбора) и подходит направлению.</summary>
    private async Task<CashFlowItem> CheckItemAsync(Guid legalEntityId, Guid itemId, CashFlowDirection direction, CancellationToken ct, bool active = true)
    {
        var item = await db.CashFlowItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, ct) ?? throw new FieldNotFoundException("Статья не найдена.");
        if (item.LegalEntityId is { } own && own != legalEntityId)
        {
            throw new FieldValidationException($"Статья «{item.Name}» — другого юрлица.");
        }

        if (active && !item.Active)
        {
            throw new FieldValidationException($"Статья «{item.Name}» выключена.");
        }

        if (!CashFlowClassifier.Fits(item.Kind, direction))
        {
            throw new FieldValidationException(
                $"Статья «{item.Name}» — {(item.Kind == CashFlowItemKind.Inflow ? "для поступлений" : "для платежей")}, а операция — {(direction == CashFlowDirection.In ? "поступление" : "списание")}.");
        }

        return item;
    }

    private async Task<Dictionary<string, string?>> DescribeAsync(CashFlowOperation o, CancellationToken ct)
    {
        var account = o.AccountId is { } a ? await db.FinanceBankAccounts.AsNoTracking().Where(x => x.Id == a).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        var item = o.ItemId is { } i ? await db.CashFlowItems.AsNoTracking().Where(x => x.Id == i).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        var project = o.ProjectId is { } p ? await db.CrmDictionary.AsNoTracking().Where(x => x.Id == p).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        return new Dictionary<string, string?>
        {
            ["date"] = o.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
            ["direction"] = o.Direction == CashFlowDirection.In ? "поступление" : "списание",
            ["amount"] = Money(o.Amount),
            ["currency"] = o.Currency,
            ["amount_uzs"] = o.AmountUzs is { } u ? Money(u) : null,
            ["account"] = account,
            ["counterparty"] = o.Counterparty,
            ["inn"] = o.CounterpartyInn,
            ["project"] = project,
            ["purpose"] = o.Purpose,
            ["document"] = o.DocumentNumber,
            ["bank_reference"] = o.BankReference,
            ["item"] = item,
        };
    }

    private static string Summary(CashFlowOperation o) =>
        $"{o.Date:dd.MM.yyyy} {(o.Direction == CashFlowDirection.In ? "поступление" : "списание")} {Money(o.Amount)} {o.Currency}";

    private void Change(CashFlowOperation op, Guid? userId, string action, string? field, string? before, string? after) =>
        db.CashFlowOperationChanges.Add(new CashFlowOperationChange
        {
            OperationId = op.Id, UserId = userId, Action = action, Field = field, Before = Cut(before, 2000), After = Cut(after, 2000), CreatedAt = Now,
        });

    private static string? Cut(string? text, int max) => text is null || text.Length <= max ? text : text[..max];

    private void SetConfirmed(CashFlowOperation op, Guid userId)
    {
        op.Status = CashFlowOperationStatus.Confirmed;
        op.ConfirmedById = userId;
        op.ConfirmedAt = Now;
    }

    // ---------- Статус ----------

    /// <summary>
    /// confirmed — в факт ДДС; rejected — не операция (ошибка, повтор); pending — вернуть на проверку. Меняет сотрудник с правом
    /// подтверждения; сверенную с обязательствами операцию из факта не выводят (сначала снимают сверку).
    /// </summary>
    public async Task SetStatusAsync(Guid userId, Guid id, string? status, int version, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var target = Parse<CashFlowOperationStatus>(status, "Статус") ?? throw new FieldValidationException("Статус: confirmed, rejected или pending.");
        var op = await db.CashFlowOperations.FirstOrDefaultAsync(o => o.Id == id && o.DeletedAt == null, ct) ?? throw new FieldNotFoundException("Операция не найдена.");
        Require(actor, op.LegalEntityId, FinanceLegalEntityAccessLevel.View);
        Require(actor, op.LegalEntityId, FinanceLegalEntityAccessLevel.Approve);
        CheckVersion(op, version);
        if (op.Status == target)
        {
            return;
        }

        if (op.MatchedAmount > 0)
        {
            throw new FieldConflictException("Операция сверена с обязательствами — сначала снимите сверку.");
        }

        var before = StatusText(op.Status);
        if (target == CashFlowOperationStatus.Confirmed)
        {
            SetConfirmed(op, userId);
        }
        else
        {
            (op.Status, op.ConfirmedById, op.ConfirmedAt) = (target, null, null);
        }

        Change(op, userId, Code(target), "status", before, StatusText(target));
        await SaveVersionedAsync(op, ct);
        await AuditAsync(userId, "cashflow.operation." + Code(target), nameof(CashFlowOperation), op.Id, new { op.Amount, op.Currency, op.Date }, ct);
    }

    private static string StatusText(CashFlowOperationStatus status) => status switch
    {
        CashFlowOperationStatus.Pending => "ждёт подтверждения",
        CashFlowOperationStatus.Confirmed => "подтверждена",
        _ => "отклонена",
    };

    /// <summary>Удалить (пометкой): ждущую — с правом «вносить», подтверждённую — «подтверждать»; сверенную — после снятия сверки.</summary>
    public async Task DeleteOperationAsync(Guid userId, Guid id, int version, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var op = await db.CashFlowOperations.FirstOrDefaultAsync(o => o.Id == id && o.DeletedAt == null, ct) ?? throw new FieldNotFoundException("Операция не найдена.");
        Require(actor, op.LegalEntityId, FinanceLegalEntityAccessLevel.View);
        Require(actor, op.LegalEntityId, op.Status == CashFlowOperationStatus.Pending ? FinanceLegalEntityAccessLevel.Submit : FinanceLegalEntityAccessLevel.Approve);
        CheckVersion(op, version);
        if (op.MatchedAmount > 0)
        {
            throw new FieldConflictException("Операция сверена с обязательствами — сначала снимите сверку.");
        }

        (op.DeletedAt, op.DeletedById) = (Now, userId);
        Change(op, userId, "deleted", null, Summary(op), null);
        await SaveVersionedAsync(op, ct);
        await AuditAsync(userId, "cashflow.operation.deleted", nameof(CashFlowOperation), op.Id, new { op.Date, op.Amount, op.Currency, Status = Code(op.Status) }, ct);
    }

    // ---------- Разнесение ----------

    /// <summary>Разнести операцию вручную; remember — запомнить правило (контрагент и, если заданы, слова назначения → статья и проект).</summary>
    public async Task ClassifyAsync(Guid userId, Guid id, CashFlowClassifyRequest input, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var op = await EditableAsync(actor, id, input.Version, ct);
        var item = await CheckItemAsync(op.LegalEntityId, input.ItemId, op.Direction, ct);
        if (input.ProjectId is { } projectId && projectId != op.ProjectId
            && !await db.CrmDictionary.AnyAsync(d => d.Id == projectId && d.Kind == CrmDictionaryKind.Direction && d.IsActive, ct))
        {
            throw new FieldValidationException("Проект (направление) не найден.");
        }

        var before = await DescribeAsync(op, ct);
        (op.ItemId, op.ProjectId, op.SuggestedItemId, op.RuleId, op.Confidence) = (item.Id, input.ProjectId, null, null, null);
        op.ClassifiedBy = CashFlowClassifiedBy.Manual;
        op.ClassificationNote = "Разнесено вручную.";
        var after = await DescribeAsync(op, ct);
        foreach (var field in new[] { "item", "project" }.Where(f => before[f] != after[f]))
        {
            Change(op, userId, "classified", field, before[field], after[field]);
        }

        Guid? ruleId = null;
        if (input.Remember)
        {
            RequirePlan(actor);
            ruleId = await RememberAsync(userId, op, item, input.RememberWords, ct);
        }

        await SaveVersionedAsync(op, ct);
        if (ruleId is { } rule)
        {
            await AuditAsync(userId, "cashflow.rule.created", nameof(ClassificationRule), rule, new { op.Counterparty, item.Name, from = "operation" }, ct);
        }
    }

    /// <summary>
    /// Применить включённые правила и историю к операциям без статьи (не отклонённым): по правилу с уверенностью не ниже порога — разнести,
    /// иначе — предложить. Разнесённое статьи не меняет. Подтверждённые операции — только с правом подтверждения.
    /// </summary>
    public async Task<CashFlowApplyResult> ApplyRulesAsync(Guid userId, Guid? legalEntityId, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var scope = Scope(actor, legalEntityId).Where(e => actor.Can(e, FinanceLegalEntityAccessLevel.Submit)).ToList();
        var approve = scope.Where(e => actor.Can(e, FinanceLegalEntityAccessLevel.Approve)).ToList();
        var ops = await db.CashFlowOperations.Where(o => scope.Contains(o.LegalEntityId) && o.DeletedAt == null && o.ItemId == null
                                                         && (o.Status == CashFlowOperationStatus.Pending
                                                             || (o.Status == CashFlowOperationStatus.Confirmed && approve.Contains(o.LegalEntityId))))
            .OrderBy(o => o.Date).Take(10_000).ToListAsync(ct);
        if (ops.Count == 0)
        {
            return new CashFlowApplyResult(0, 0, 0);
        }

        var classifier = await ClassifierAsync(scope, ct);
        int classified = 0, suggested = 0;
        foreach (var op in ops)
        {
            var suggestedBefore = op.SuggestedItemId;
            Classify(op, classifier.Classify(op));
            if (op.ItemId is not null)
            {
                classified++;
                op.Version++;
                op.UpdatedAt = Now;
                Change(op, userId, "classified", "item", null, classifier.ItemName(op.ItemId.Value) + $" (правило, {op.Confidence}%)");
            }
            else if (op.SuggestedItemId is not null)
            {
                suggested++;
                if (op.SuggestedItemId != suggestedBefore)
                {
                    op.Version++;
                    op.UpdatedAt = Now;
                }
            }
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            throw new FieldConflictException("Операции меняли одновременно — запустите применение правил ещё раз.");
        }

        await AuditAsync(userId, "cashflow.rules.applied", nameof(ClassificationRule), null, new { legalEntityId, ops.Count, classified, suggested }, ct);
        return new CashFlowApplyResult(ops.Count, classified, suggested);
    }

    /// <summary>Итог классификатора в операцию: статья (если разнесено), предложение, правило, уверенность, обоснование. Статью не снимает.</summary>
    private static void Classify(CashFlowOperation op, CashFlowClassifyResult r)
    {
        if (op.ItemId is not null)
        {
            return;
        }

        op.RuleId = r.RuleId;
        op.Confidence = r.Confidence;
        op.ClassificationNote = Cut(r.Note, 1000);
        if (r.ItemId is { } item)
        {
            (op.ItemId, op.SuggestedItemId, op.ClassifiedBy) = (item, null, r.By);
            op.ProjectId ??= r.ProjectId;
        }
        else
        {
            (op.SuggestedItemId, op.ClassifiedBy) = (r.SuggestedItemId, CashFlowClassifiedBy.None);
        }
    }

    /// <summary>Правила и история контрагентов юрлиц для классификатора.</summary>
    private sealed class Classifier(
        List<CashFlowRuleCandidate> rules,
        Dictionary<(Guid Entity, string Key), Dictionary<Guid, int>> history,
        Dictionary<Guid, (string Name, CashFlowItemKind Kind)> items,
        int auto,
        int review)
    {
        public string ItemName(Guid id) => items.TryGetValue(id, out var i) ? i.Name : "";

        public CashFlowClassifyResult Classify(CashFlowOperation o)
        {
            var input = new CashFlowClassifyInput(o.LegalEntityId, o.Direction, o.AccountId, o.Counterparty, o.CounterpartyInn, o.Purpose);
            var stats = Keys(o.CounterpartyInn, o.Counterparty).Select(k => history.GetValueOrDefault((o.LegalEntityId, k))).FirstOrDefault(h => h is not null);
            var list = stats?.Where(s => items.ContainsKey(s.Key)).Select(s => new CashFlowHistoryStat(s.Key, items[s.Key].Name, items[s.Key].Kind, s.Value)).ToList() ?? [];
            return CashFlowClassifier.Classify(input, rules, list, auto, review);
        }

        public void Learn(CashFlowOperation o)
        {
            if (o.ItemId is not { } item)
            {
                return;
            }

            foreach (var key in Keys(o.CounterpartyInn, o.Counterparty))
            {
                var map = history.TryGetValue((o.LegalEntityId, key), out var m) ? m : history[(o.LegalEntityId, key)] = [];
                map[item] = map.GetValueOrDefault(item) + 1;
            }
        }

        public static IEnumerable<string> Keys(string? inn, string? counterparty)
        {
            if (CashFlowText.Inn(inn) is { } i)
            {
                yield return "inn:" + i;
            }

            var name = CashFlowText.CounterpartyKey(counterparty);
            if (name.Length > 0)
            {
                yield return "name:" + name;
            }
        }
    }

    /// <summary>
    /// Классификатор для юрлиц: включённые правила (общие и юрлиц) с включёнными статьями; история — подтверждённые операции, разнесённые людьми
    /// (вручную или в файле); разнесённое правилами и предложения в историю не входят (без самообучения на неподтверждённом).
    /// </summary>
    private async Task<Classifier> ClassifierAsync(IReadOnlyCollection<Guid> entities, CancellationToken ct)
    {
        var settings = await SettingsRowAsync(ct);
        var rules = await db.ClassificationRules.AsNoTracking()
            .Where(r => r.Enabled && r.Item!.Active && (r.LegalEntityId == null || entities.Contains(r.LegalEntityId.Value)))
            .Select(r => new CashFlowRuleCandidate(r.Id, r.LegalEntityId, r.Direction, r.AccountId, r.CounterpartyInn, r.Counterparty, r.PurposeWords, r.ItemId, r.Item!.Name,
                r.Item.Kind, r.ProjectId, r.Priority))
            .ToListAsync(ct);
        var items = await db.CashFlowItems.AsNoTracking().Where(i => i.LegalEntityId == null || entities.Contains(i.LegalEntityId.Value))
            .ToDictionaryAsync(i => i.Id, i => (i.Name, i.Kind), ct);
        var rows = await db.CashFlowOperations.AsNoTracking()
            .Where(o => entities.Contains(o.LegalEntityId) && o.DeletedAt == null && o.Status == CashFlowOperationStatus.Confirmed && o.ItemId != null
                        && (o.ClassifiedBy == CashFlowClassifiedBy.Manual || o.ClassifiedBy == CashFlowClassifiedBy.Import))
            .Select(o => new { o.LegalEntityId, o.CounterpartyInn, o.Counterparty, ItemId = o.ItemId!.Value }).ToListAsync(ct);
        var history = new Dictionary<(Guid, string), Dictionary<Guid, int>>();
        foreach (var r in rows)
        {
            foreach (var key in Classifier.Keys(r.CounterpartyInn, r.Counterparty))
            {
                var map = history.TryGetValue((r.LegalEntityId, key), out var m) ? m : history[(r.LegalEntityId, key)] = [];
                map[r.ItemId] = map.GetValueOrDefault(r.ItemId) + 1;
            }
        }

        return new Classifier(rules, history, items, settings.AutoThreshold, settings.ReviewThreshold);
    }
}
