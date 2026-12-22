using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Audit;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>Этапы сделки: открытые (воронка), выигранные (договор и дальше), вероятность по умолчанию.</summary>
public static class CrmStages
{
    public static readonly CrmDealStage[] Order =
    [
        CrmDealStage.Lead, CrmDealStage.Qualification, CrmDealStage.Proposal, CrmDealStage.Negotiation, CrmDealStage.Contract, CrmDealStage.Prepayment,
        CrmDealStage.Shipment, CrmDealStage.Installation, CrmDealStage.Completed, CrmDealStage.Lost,
    ];

    public static readonly CrmDealStage[] Open = [CrmDealStage.Lead, CrmDealStage.Qualification, CrmDealStage.Proposal, CrmDealStage.Negotiation];

    public static readonly CrmDealStage[] Won = [CrmDealStage.Contract, CrmDealStage.Prepayment, CrmDealStage.Shipment, CrmDealStage.Installation, CrmDealStage.Completed];

    public static bool IsOpen(CrmDealStage stage) => Open.Contains(stage);

    public static bool IsWon(CrmDealStage stage) => Won.Contains(stage);

    /// <summary>Вероятность по умолчанию: лид 10 %, квалификация 20 %, КП 40 %, переговоры 60 %, договор 90 %, дальше 100 %, проиграна 0 %.</summary>
    public static int Probability(CrmDealStage stage) => stage switch
    {
        CrmDealStage.Lead => 10,
        CrmDealStage.Qualification => 20,
        CrmDealStage.Proposal => 40,
        CrmDealStage.Negotiation => 60,
        CrmDealStage.Contract => 90,
        CrmDealStage.Lost => 0,
        _ => 100,
    };

    public static IReadOnlyList<CrmStageInfo> Info { get; } = Order.Select(s => new CrmStageInfo(s.ToString(), Probability(s), IsOpen(s), IsWon(s))).ToList();
}

/// <summary>
/// CRM: клиенты и их контакты, оборудование у клиентов, сделки с этапами и графиком платежей, история работы со следующими шагами, справочники.
/// Видят всё сотрудники с правом crm.use; менеджер ведёт своих клиентов и сделки (и без менеджера), руководитель (crm.manage) — все, назначает
/// менеджеров, ведёт справочники и удаляет. Каждое изменение пишется в журнал аудита.
/// </summary>
public sealed partial class CrmService(IAppDbContext db, TimeProvider clock, OneBase.Application.Procurement.ProcurementStockLedger stock,
    OneBase.Application.Procurement.IProcurementNumbers numbers, ServiceTicketSync serviceSync,
    OneBase.Application.Procurement.ProcurementRequestService procurementRequests, OneBase.Application.Procurement.IServiceSupplyProcess supplyProcess)
{
    public static readonly string[] Currencies = ["EUR", "USD", "UZS"];

    /// <summary>Сегодня по Ташкенту (UTC+5).</summary>
    public DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(5));

    public static CrmContext Context(Guid userId, IReadOnlySet<string> permissions) => new(userId, permissions.Contains(Permissions.CrmManage));

    // ---------- Доступ ----------

    private static bool CanEdit(CrmContext ctx, Guid? managerId) => ctx.Manages || managerId is null || managerId == ctx.UserId;

    private static void RequireEdit(CrmContext ctx, Guid? managerId, string what)
    {
        if (!CanEdit(ctx, managerId))
        {
            throw new FieldForbiddenException($"{what} ведёт другой менеджер — изменить может он или руководитель продаж.");
        }
    }

    private static void RequireManage(CrmContext ctx)
    {
        if (!ctx.Manages)
        {
            throw new FieldForbiddenException("Это может руководитель продаж.");
        }
    }

    /// <summary>
    /// Менеджер записи: при создании — выбранный или сам пользователь. Назначить другого (или снять) может только руководитель; сотрудник
    /// может взять запись на себя.
    /// </summary>
    private async Task<Guid?> ManagerAsync(CrmContext ctx, Guid? requested, Guid? current, bool creating, CancellationToken ct)
    {
        if (creating && requested is null)
        {
            return await SellsAsync(ctx.UserId, ct) ? ctx.UserId : null;
        }

        var target = requested;
        if (target == current)
        {
            return target;
        }

        if (!ctx.Manages && target != ctx.UserId)
        {
            throw new FieldForbiddenException("Назначить другого менеджера может руководитель продаж.");
        }

        if (target is { } id && !await db.Users.AnyAsync(u => u.Id == id && u.IsActive, ct))
        {
            throw new FieldValidationException("Менеджер не найден.");
        }

        return target;
    }

    /// <summary>
    /// Становится ли автор новой записи её менеджером: да, если он в списке менеджеров (ManagerOptionsAsync); нет, если CRM ему открыта, но он
    /// не из продаж (администратор, инженер, маркетинг) — запись остаётся без менеджера, его назначит руководитель продаж. Служебные вызовы от
    /// пользователя без прав на CRM (загрузка, фоновые задачи) — как раньше: автор.
    /// </summary>
    private async Task<bool> SellsAsync(Guid userId, CancellationToken ct) =>
        (await ManagerOptionsAsync(ct)).Any(m => m.Id == userId) || !(await db.ActiveUsersWithAsync(Permissions.CrmUse, ct)).Contains(userId);

    private async Task<Guid?> DictionaryAsync(Guid? id, CrmDictionaryKind kind, string what, Guid? current, CancellationToken ct)
    {
        if (id is null || id == current)
        {
            return id;
        }

        return await db.CrmDictionary.AnyAsync(x => x.Id == id && x.Kind == kind && x.IsActive, ct)
            ? id
            : throw new FieldValidationException($"{what}: значение не найдено в справочнике.");
    }

    private void Audit(CrmContext ctx, string action, string entity, Guid id, object? data = null) =>
        db.AuditLogs.Add(new AuditLog
        {
            ActorType = ActorType.User,
            ActorId = ctx.UserId.ToString(),
            Action = action,
            EntityType = entity,
            EntityId = id.ToString(),
            Data = data is null ? null : JsonSerializer.Serialize(data),
        });

    private static string? Text(string? value, int max, string field)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.Length <= max ? text : throw new FieldValidationException($"{field} — до {max} символов.");
    }

    private static string Required(string? value, int max, string field) =>
        Text(value, max, field) ?? throw new FieldValidationException($"Укажите: {field.ToLowerInvariant()}.");

    private static T? Parse<T>(string? value, string field) where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return Enum.TryParse<T>(value.Trim(), true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : throw new FieldValidationException($"{field}: неизвестное значение «{value.Trim()}».");
    }

    private static string? Email(string? value)
    {
        var email = Text(value, 200, "Email");
        return email is null || Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$") ? email : throw new FieldValidationException("Email указан неверно.");
    }

    /// <summary>ИНН: только цифры (пробелы и дефисы убираются), 9–14 цифр; пусто — null.</summary>
    public static string? NormalizeInn(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var digits = new string(value.Where(char.IsDigit).ToArray());
        return digits.Length is >= 9 and <= 14 ? digits : throw new FieldValidationException($"ИНН «{value.Trim()}» — от 9 до 14 цифр.");
    }

    private static CrmRef? Ref(Guid? id, string? name) => id is { } value && name is not null ? new CrmRef(value, name) : null;

    // ---------- Справочники и данные форм ----------

    public async Task<CrmFormData> FormAsync(CrmContext ctx, CancellationToken ct) =>
        new(await DictionaryRowsAsync(ct), await ManagerOptionsAsync(ct), CrmStages.Info, Currencies, ctx.Manages, ctx.UserId);

    /// <summary>Код отдела продаж: его сотрудники с CRM — менеджеры клиентов, сделок, запросов и партий.</summary>
    public const string SalesDepartment = "sales";

    /// <summary>
    /// Кого предлагать менеджером (клиент, сделка, отгрузка, запрос, партия, план KPI): активные сотрудники с доступом к CRM из отдела продаж
    /// (отдел в карточке или у роли) и те, кто ведёт всю CRM (руководитель продаж, директор). Администратор — техническая роль — в список не
    /// попадает; инженеры, бухгалтерия и склад — тоже, даже если CRM им открыта.
    /// </summary>
    public async Task<List<CrmRef>> ManagerOptionsAsync(CancellationToken ct)
    {
        var use = await db.ActiveUsersWithAsync(Permissions.CrmUse, ct, withoutAdmin: true);
        var manage = await db.ActiveUsersWithAsync(Permissions.CrmManage, ct, withoutAdmin: true);
        return await db.Users.AsNoTracking()
            .Where(u => use.Contains(u.Id) && (manage.Contains(u.Id)
                                               || (u.Department != null && u.Department.Code == SalesDepartment)
                                               || u.Roles.Any(r => r.Role.Department != null && r.Role.Department.Code == SalesDepartment)))
            .OrderBy(u => u.FullName).Select(u => new CrmRef(u.Id, u.FullName)).ToListAsync(ct);
    }

    private async Task<List<CrmDictionaryRow>> DictionaryRowsAsync(CancellationToken ct)
    {
        var items = await db.CrmDictionary.AsNoTracking().OrderBy(x => x.Kind).ThenBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync(ct);
        var used = await UsageAsync(ct);
        return items.Select(x => new CrmDictionaryRow(x.Id, Camel(x.Kind), x.Name, x.SortOrder, x.IsActive, used.GetValueOrDefault(x.Id))).ToList();
    }

    private static string Camel(CrmDictionaryKind kind) => JsonNamingPolicy.CamelCase.ConvertName(kind.ToString());

    /// <summary>Сколько записей ссылается на каждое значение справочника (клиенты, направления клиентов, сделки, оборудование).</summary>
    private async Task<Dictionary<Guid, int>> UsageAsync(CancellationToken ct)
    {
        var refs = new List<Guid?>();
        refs.AddRange(await db.CrmClients.Select(c => c.SegmentId).ToListAsync(ct));
        refs.AddRange(await db.CrmClients.Select(c => c.RegionId).ToListAsync(ct));
        refs.AddRange(await db.CrmClients.Select(c => c.SourceId).ToListAsync(ct));
        refs.AddRange((await db.CrmClientDirections.Select(c => c.DirectionId).ToListAsync(ct)).Select(id => (Guid?)id));
        refs.AddRange(await db.CrmDeals.Select(d => d.DirectionId).ToListAsync(ct));
        refs.AddRange(await db.CrmDeals.Select(d => d.ManufacturerId).ToListAsync(ct));
        refs.AddRange(await db.CrmDeals.Select(d => d.LossReasonId).ToListAsync(ct));
        refs.AddRange(await db.CrmEquipment.Select(e => e.ManufacturerId).ToListAsync(ct));
        refs.AddRange(await db.CrmRequests.Select(x => x.ManufacturerId).ToListAsync(ct));
        var usage = refs.OfType<Guid>().GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
        // Строк журнала продаж много — считаются в базе.
        var journal = (await db.CrmSales.Where(x => x.DirectionId != null).GroupBy(x => x.DirectionId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
            .Concat(await db.CrmReceipts.Where(x => x.DirectionId != null).GroupBy(x => x.DirectionId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct));
        foreach (var x in journal)
        {
            usage[x.Key] = usage.GetValueOrDefault(x.Key) + x.Count;
        }

        return usage;
    }

    public async Task<Guid> CreateDictionaryAsync(CrmContext ctx, CrmDictionaryInput input, CancellationToken ct)
    {
        RequireManage(ctx);
        var kind = Parse<CrmDictionaryKind>(input.Kind, "Справочник") ?? throw new FieldValidationException("Укажите справочник.");
        var name = Required(input.Name, 200, "Название");
        await UniqueNameAsync(kind, name, null, ct);
        var item = new CrmDictionaryItem { Kind = kind, Name = name, SortOrder = input.SortOrder, IsActive = input.IsActive };
        db.CrmDictionary.Add(item);
        Audit(ctx, "crm.dictionary.create", "crm.dictionary", item.Id, new { Kind = kind.ToString(), name });
        await db.SaveChangesAsync(ct);
        return item.Id;
    }

    public async Task UpdateDictionaryAsync(CrmContext ctx, Guid id, CrmDictionaryInput input, CancellationToken ct)
    {
        RequireManage(ctx);
        var item = await db.CrmDictionary.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Значение справочника не найдено.");
        var name = Required(input.Name, 200, "Название");
        await UniqueNameAsync(item.Kind, name, item.Id, ct);
        (item.Name, item.SortOrder, item.IsActive, item.UpdatedAt) = (name, input.SortOrder, input.IsActive, clock.GetUtcNow());
        Audit(ctx, "crm.dictionary.update", "crm.dictionary", item.Id, new { name, input.IsActive });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteDictionaryAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        RequireManage(ctx);
        var item = await db.CrmDictionary.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Значение справочника не найдено.");
        if ((await UsageAsync(ct)).GetValueOrDefault(id) > 0)
        {
            throw new FieldValidationException($"«{item.Name}» уже выбрано в записях — отключите его вместо удаления.");
        }

        db.CrmDictionary.Remove(item);
        Audit(ctx, "crm.dictionary.delete", "crm.dictionary", item.Id, new { item.Name });
        await db.SaveChangesAsync(ct);
    }

    private async Task UniqueNameAsync(CrmDictionaryKind kind, string name, Guid? except, CancellationToken ct)
    {
        var lower = name.ToLower();
        if (await db.CrmDictionary.AnyAsync(x => x.Kind == kind && x.Id != except && x.Name.ToLower() == lower, ct))
        {
            throw new FieldValidationException($"«{name}» уже есть в справочнике.");
        }
    }

    /// <summary>
    /// Типовые значения справочников дилера оборудования: направления продаж (оборудование, клипсы и петли, запчасти, сервис, курица),
    /// сегменты, источники, причины проигрыша, регионы Узбекистана и производители оборудования, с которыми работает компания.
    /// </summary>
    public static readonly IReadOnlyList<(CrmDictionaryKind Kind, string[] Names)> DictionaryDefaults =
    [
        (CrmDictionaryKind.Direction, ["Оборудование", "Клипсы и петли", "Запчасти", "Сервис", "Курица"]),
        (CrmDictionaryKind.Segment, ["Мясокомбинат", "Колбасный цех", "Птицефабрика", "Молочный завод", "Розница и HoReCa", "Дистрибьютор"]),
        (CrmDictionaryKind.Source, ["Рекомендация", "Выставка", "Сайт", "Входящий звонок", "Производитель", "Повторное обращение", "Холодный звонок"]),
        (CrmDictionaryKind.LossReason, ["Цена", "Выбрали конкурента", "Нет бюджета", "Проект отложен", "Сроки поставки", "Нет ответа", "Другое"]),
        (CrmDictionaryKind.Region,
            ["г. Ташкент", "Ташкентская обл.", "Андижанская обл.", "Бухарская обл.", "Джизакская обл.", "Кашкадарьинская обл.", "Навоийская обл.",
                "Наманганская обл.", "Самаркандская обл.", "Сурхандарьинская обл.", "Сырдарьинская обл.", "Ферганская обл.", "Хорезмская обл.",
                "Республика Каракалпакстан", "За рубежом"]),
        (CrmDictionaryKind.Manufacturer, ["REX", "ULMA", "Tipper Tie", "Marel", "ТехноКлип"]),
    ];

    /// <summary>Добавляет недостающие типовые значения справочников (по названию без учёта регистра); возвращает, сколько добавлено.</summary>
    public static async Task<int> AddDictionaryDefaultsAsync(IAppDbContext db, CancellationToken ct)
    {
        var existing = (await db.CrmDictionary.Select(x => new { x.Kind, x.Name }).ToListAsync(ct))
            .Select(x => (x.Kind, x.Name.ToLowerInvariant())).ToHashSet();
        var added = 0;
        foreach (var (kind, names) in DictionaryDefaults)
        {
            for (var i = 0; i < names.Length; i++)
            {
                if (existing.Add((kind, names[i].ToLowerInvariant())))
                {
                    db.CrmDictionary.Add(new CrmDictionaryItem { Kind = kind, Name = names[i], SortOrder = (i + 1) * 10 });
                    added++;
                }
            }
        }

        return added;
    }

    /// <summary>Кнопка «Заполнить типовыми»: добавляет недостающие типовые значения справочников (при первом запуске они уже есть).</summary>
    public async Task<CrmSeedResult> SeedDefaultsAsync(CrmContext ctx, CancellationToken ct)
    {
        RequireManage(ctx);
        var added = await AddDictionaryDefaultsAsync(db, ct);
        if (added > 0)
        {
            Audit(ctx, "crm.dictionary.seed", "crm.dictionary", Guid.Empty, new { added });
            await db.SaveChangesAsync(ct);
        }

        return new CrmSeedResult(added);
    }

    // ---------- Клиенты ----------

    public async Task<PageResult<CrmClientRow>> SearchClientsAsync(CrmContext ctx, CrmClientSearch s, CancellationToken ct)
    {
        var q = db.CrmClients.AsNoTracking().Where(c => s.Archived ? c.ArchivedAt != null : c.ArchivedAt == null);
        if (Parse<CrmClientStatus>(s.Status, "Статус") is { } status)
        {
            q = q.Where(c => c.Status == status);
        }

        if (s.Mine)
        {
            q = q.Where(c => c.ManagerId == ctx.UserId);
        }
        else if (s.ManagerId is { } manager)
        {
            q = q.Where(c => c.ManagerId == manager);
        }

        if (s.SegmentId is { } segment)
        {
            q = q.Where(c => c.SegmentId == segment);
        }

        if (s.RegionId is { } region)
        {
            q = q.Where(c => c.RegionId == region);
        }

        if (s.DirectionId is { } direction)
        {
            q = q.Where(c => c.Directions.Any(d => d.DirectionId == direction));
        }

        if (!string.IsNullOrWhiteSpace(s.Search))
        {
            var text = s.Search.Trim().ToLower();
            q = q.Where(c => c.Name.ToLower().Contains(text) || (c.LegalName != null && c.LegalName.ToLower().Contains(text)) || (c.Inn != null && c.Inn.Contains(text))
                             || (c.Phone != null && c.Phone.Contains(text)) || c.Contacts.Any(x => x.Name.ToLower().Contains(text) || (x.Phone != null && x.Phone.Contains(text))));
        }

        var total = await q.CountAsync(ct);
        var pageSize = Math.Clamp(s.PageSize, 5, 500);
        var page = Math.Max(s.Page, 1);
        var open = CrmStages.Open;
        var yearAgo = Today.AddYears(-1);
        var rows = q.Select(c => new
        {
            c.Id, c.Name, c.LegalName, c.Inn, c.Status, c.Phone, c.ArchivedAt, c.CreatedAt,
            Segment = c.Segment == null ? null : new CrmRef(c.Segment.Id, c.Segment.Name),
            Region = c.Region == null ? null : new CrmRef(c.Region.Id, c.Region.Name),
            Manager = c.Manager == null ? null : new CrmRef(c.Manager.Id, c.Manager.FullName),
            Directions = c.Directions.OrderBy(d => d.Direction!.SortOrder).Select(d => d.Direction!.Name).ToList(),
            OpenDeals = db.CrmDeals.Count(d => d.ClientId == c.Id && open.Contains(d.Stage)),
            Equipment = db.CrmEquipment.Count(e => e.ClientId == c.Id && e.InUse),
            LastActivity = db.CrmActivities.Where(a => a.ClientId == c.Id).Max(a => (DateOnly?)a.Date),
            Step = db.CrmActivities.Where(a => a.ClientId == c.Id && a.NextStep != null && a.NextStepDoneAt == null)
                .OrderBy(a => a.NextStepDue).Select(a => new { a.NextStep, a.NextStepDue }).FirstOrDefault(),
            Sales12m = db.CrmSales.Where(x => x.ClientId == c.Id && x.Date > yearAgo).Sum(x => (decimal?)x.Amount) ?? 0,
            // Долг = отгружено − оплачено: оплаты гасят отгрузки клиента, остаток сверх отгрузок — аванс (отрицательная разница).
            Balance = (db.CrmSales.Where(x => x.ClientId == c.Id).Sum(x => (decimal?)x.Amount) ?? 0) - (db.CrmReceipts.Where(x => x.ClientId == c.Id).Sum(x => (decimal?)x.Amount) ?? 0),
        });
        rows = (s.Sort, s.Desc) switch
        {
            ("sales12m", false) => rows.OrderBy(r => r.Sales12m).ThenBy(r => r.Name),
            ("sales12m", true) => rows.OrderByDescending(r => r.Sales12m).ThenBy(r => r.Name),
            ("debt", false) => rows.OrderBy(r => r.Balance).ThenBy(r => r.Name),
            ("debt", true) => rows.OrderByDescending(r => r.Balance).ThenBy(r => r.Name),
            ("lastActivity", false) => rows.OrderBy(r => r.LastActivity).ThenBy(r => r.Name),
            ("lastActivity", true) => rows.OrderByDescending(r => r.LastActivity).ThenBy(r => r.Name),
            ("nextStep", false) => rows.OrderBy(r => r.Step == null).ThenBy(r => r.Step!.NextStepDue).ThenBy(r => r.Name),
            ("nextStep", true) => rows.OrderBy(r => r.Step == null).ThenByDescending(r => r.Step!.NextStepDue).ThenBy(r => r.Name),
            ("openDeals", false) => rows.OrderBy(r => r.OpenDeals).ThenBy(r => r.Name),
            ("openDeals", true) => rows.OrderByDescending(r => r.OpenDeals).ThenBy(r => r.Name),
            ("created", false) => rows.OrderBy(r => r.CreatedAt),
            ("created", true) => rows.OrderByDescending(r => r.CreatedAt),
            (_, true) => rows.OrderByDescending(r => r.Name),
            _ => rows.OrderBy(r => r.Name),
        };
        var today = Today;
        var list = await rows.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var items = list.Select(r => new CrmClientRow(r.Id, r.Name, r.LegalName, r.Inn, r.Status.ToString(), r.Segment, r.Region, r.Manager, r.Directions, r.Phone,
                r.OpenDeals, r.Equipment, r.LastActivity, r.Step?.NextStep, r.Step?.NextStepDue, r.Step?.NextStepDue < today, r.ArchivedAt != null,
                r.Sales12m, Math.Max(0, r.Balance)))
            .ToList();
        return new PageResult<CrmClientRow>(items, total, page, pageSize);
    }

    public async Task<CrmClientCard> GetClientAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var c = await db.CrmClients.AsNoTracking()
                    .Include(x => x.Segment).Include(x => x.Region).Include(x => x.Source).Include(x => x.Manager)
                    .Include(x => x.Directions).ThenInclude(d => d.Direction).Include(x => x.Contacts)
                    .FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new FieldNotFoundException("Клиент не найден.");
        var contacts = c.Contacts.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.Name)
            .Select(x => new CrmContactRow(x.Id, x.Name, x.Position, x.Phone, x.Email, x.Notes, x.IsPrimary)).ToList();
        var equipment = await EquipmentRowsAsync(db.CrmEquipment.Where(e => e.ClientId == id).OrderByDescending(e => e.InUse).ThenBy(e => e.Model), ct);
        var deals = await DealRowsAsync(db.CrmDeals.Where(d => d.ClientId == id).OrderByDescending(d => d.CreatedAt), ct);
        var activities = await ActivityRowsAsync(ctx, db.CrmActivities.Where(a => a.ClientId == id).OrderByDescending(a => a.Date).ThenByDescending(a => a.CreatedAt).Take(200), ct);
        var sales = await ClientSalesAsync(ctx, id, c.PaymentTermDays, ct);
        return new CrmClientCard(c.Id, c.Name, c.LegalName, c.Inn, c.Status.ToString(), Ref(c.SegmentId, c.Segment?.Name), Ref(c.RegionId, c.Region?.Name),
            Ref(c.SourceId, c.Source?.Name), Ref(c.ManagerId, c.Manager?.FullName), c.Phone, c.Email, c.Address, c.Website, c.ClipSupplier, c.ClipSizes, c.Notes,
            c.Directions.Where(d => d.Direction is not null).OrderBy(d => d.Direction!.SortOrder).Select(d => new CrmRef(d.DirectionId, d.Direction!.Name)).ToList(),
            c.ArchivedAt != null, c.CreatedAt, CanEdit(ctx, c.ManagerId), contacts, equipment, deals, activities, c.PaymentTermDays, sales);
    }

    public async Task<Guid> CreateClientAsync(CrmContext ctx, CrmClientInput input, CancellationToken ct)
    {
        var client = new CrmClient { Name = "", CreatedById = ctx.UserId };
        await ApplyClientAsync(ctx, client, input, true, ct);
        db.CrmClients.Add(client);
        Audit(ctx, "crm.client.create", "crm.client", client.Id, new { client.Name });
        await db.SaveChangesAsync(ct);
        return client.Id;
    }

    public async Task UpdateClientAsync(CrmContext ctx, Guid id, CrmClientInput input, CancellationToken ct)
    {
        var client = await db.CrmClients.Include(x => x.Directions).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Клиент не найден.");
        RequireEdit(ctx, client.ManagerId, "Клиента");
        await ApplyClientAsync(ctx, client, input, false, ct);
        client.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.client.update", "crm.client", client.Id, new { client.Name });
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyClientAsync(CrmContext ctx, CrmClient client, CrmClientInput input, bool creating, CancellationToken ct)
    {
        // Сначала все проверки, потом запись: при ошибке карточка не меняется наполовину.
        var name = Required(input.Name, 200, "Название клиента");
        var lower = name.ToLower();
        if (await db.CrmClients.AnyAsync(x => x.Id != client.Id && x.Name.ToLower() == lower, ct))
        {
            throw new FieldValidationException($"Клиент «{name}» уже есть.");
        }

        var inn = NormalizeInn(input.Inn);
        if (inn is not null && await db.CrmClients.AnyAsync(x => x.Id != client.Id && x.Inn == inn, ct))
        {
            throw new FieldValidationException($"Клиент с ИНН {inn} уже есть.");
        }

        var status = Parse<CrmClientStatus>(input.Status, "Статус") ?? client.Status;
        var segment = await DictionaryAsync(input.SegmentId, CrmDictionaryKind.Segment, "Сегмент", client.SegmentId, ct);
        var region = await DictionaryAsync(input.RegionId, CrmDictionaryKind.Region, "Регион", client.RegionId, ct);
        var source = await DictionaryAsync(input.SourceId, CrmDictionaryKind.Source, "Источник", client.SourceId, ct);
        var manager = await ManagerAsync(ctx, input.ManagerId, client.ManagerId, creating, ct);
        var (legalName, phone, email, address) = (Text(input.LegalName, 300, "Юридическое название"), Text(input.Phone, 200, "Телефон"), Email(input.Email),
            Text(input.Address, 500, "Адрес"));
        var (website, clipSupplier, clipSizes, notes) = (Text(input.Website, 200, "Сайт"), Text(input.ClipSupplier, 200, "Поставщик клипс"),
            Text(input.ClipSizes, 500, "Размеры клипс"), Text(input.Notes, 4000, "Примечание"));
        if (input.PaymentTermDays is < 0 or > 365)
        {
            throw new FieldValidationException("Отсрочка оплаты — от 0 до 365 дней.");
        }

        var directionIds = (input.DirectionIds ?? []).Distinct().ToList();
        var known = client.Directions.Select(d => d.DirectionId).ToHashSet();
        var added = directionIds.Where(d => !known.Contains(d)).ToList();
        if (added.Count > 0 && await db.CrmDictionary.CountAsync(x => added.Contains(x.Id) && x.Kind == CrmDictionaryKind.Direction && x.IsActive, ct) != added.Count)
        {
            throw new FieldValidationException("Направление не найдено в справочнике.");
        }

        (client.Name, client.LegalName, client.Inn, client.Status, client.SegmentId, client.RegionId, client.SourceId, client.ManagerId) =
            (name, legalName, inn, status, segment, region, source, manager);
        (client.Phone, client.Email, client.Address, client.Website, client.ClipSupplier, client.ClipSizes, client.Notes) =
            (phone, email, address, website, clipSupplier, clipSizes, notes);
        client.PaymentTermDays = input.PaymentTermDays;
        foreach (var gone in client.Directions.Where(d => !directionIds.Contains(d.DirectionId)).ToList())
        {
            client.Directions.Remove(gone);
        }

        foreach (var id in added)
        {
            client.Directions.Add(new CrmClientDirection { ClientId = client.Id, DirectionId = id });
        }
    }

    /// <summary>Архив: клиент не показывается в списке по умолчанию; сделки, история и оборудование остаются.</summary>
    public async Task ArchiveClientAsync(CrmContext ctx, Guid id, bool archived, CancellationToken ct)
    {
        var client = await db.CrmClients.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Клиент не найден.");
        RequireEdit(ctx, client.ManagerId, "Клиента");
        client.ArchivedAt = archived ? client.ArchivedAt ?? clock.GetUtcNow() : null;
        client.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, archived ? "crm.client.archive" : "crm.client.restore", "crm.client", client.Id, new { client.Name });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Удаление — только руководитель и только клиента без сделок, продаж и оплат (с ними — в архив): вместе с ним удаляются контакты, история,
    /// оборудование и запросы.
    /// </summary>
    public async Task DeleteClientAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        RequireManage(ctx);
        var client = await db.CrmClients.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Клиент не найден.");
        if (await db.CrmDeals.AnyAsync(d => d.ClientId == id, ct))
        {
            throw new FieldValidationException("У клиента есть сделки — переведите его в архив.");
        }

        // И отменённые продажи и оплаты: они остаются в истории клиента.
        if (await db.CrmSales.IgnoreQueryFilters().AnyAsync(s => s.ClientId == id, ct) || await db.CrmReceipts.IgnoreQueryFilters().AnyAsync(r => r.ClientId == id, ct)
            || await db.CrmSaleDocuments.AnyAsync(d => d.ClientId == id, ct) || await db.CrmChanges.AnyAsync(c => c.ClientId == id, ct)
            || await db.CrmServicePayments.AnyAsync(p => p.ClientId == id, ct))
        {
            throw new FieldValidationException("У клиента есть продажи или оплаты — переведите его в архив.");
        }

        // Заявки снабжения для клиента (настраиваемые закупки) — тоже история клиента.
        if (await db.ProcurementRequests.AnyAsync(r => r.ClientId == id, ct))
        {
            throw new FieldValidationException("Для клиента есть заявки на закупку — переведите его в архив.");
        }

        db.CrmClients.Remove(client);
        Audit(ctx, "crm.client.delete", "crm.client", client.Id, new { client.Name });
        await db.SaveChangesAsync(ct);
    }

    // ---------- Контакты ----------

    public async Task<Guid> AddContactAsync(CrmContext ctx, Guid clientId, CrmContactInput input, CancellationToken ct)
    {
        var client = await db.CrmClients.Include(x => x.Contacts).FirstOrDefaultAsync(x => x.Id == clientId, ct) ?? throw new FieldNotFoundException("Клиент не найден.");
        RequireEdit(ctx, client.ManagerId, "Клиента");
        var contact = new CrmContact { ClientId = clientId, Name = "" };
        ApplyContact(contact, input, client.Contacts.Count == 0);
        if (contact.IsPrimary)
        {
            client.Contacts.ForEach(x => x.IsPrimary = false);
        }

        // Явно через набор: найденный по навигации новый контакт с уже заданным Id EF счёл бы существующим (UPDATE вместо INSERT).
        db.CrmContacts.Add(contact);

        Audit(ctx, "crm.contact.create", "crm.client", clientId, new { contact.Name });
        await db.SaveChangesAsync(ct);
        return contact.Id;
    }

    public async Task UpdateContactAsync(CrmContext ctx, Guid id, CrmContactInput input, CancellationToken ct)
    {
        var contact = await db.CrmContacts.Include(x => x.Client).ThenInclude(c => c!.Contacts).FirstOrDefaultAsync(x => x.Id == id, ct)
                      ?? throw new FieldNotFoundException("Контакт не найден.");
        RequireEdit(ctx, contact.Client!.ManagerId, "Клиента");
        ApplyContact(contact, input, false);
        contact.UpdatedAt = clock.GetUtcNow();
        if (contact.IsPrimary)
        {
            contact.Client.Contacts.Where(x => x.Id != contact.Id).ToList().ForEach(x => x.IsPrimary = false);
        }

        Audit(ctx, "crm.contact.update", "crm.client", contact.ClientId, new { contact.Name });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteContactAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var contact = await db.CrmContacts.Include(x => x.Client).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Контакт не найден.");
        RequireEdit(ctx, contact.Client!.ManagerId, "Клиента");
        db.CrmContacts.Remove(contact);
        Audit(ctx, "crm.contact.delete", "crm.client", contact.ClientId, new { contact.Name });
        await db.SaveChangesAsync(ct);
    }

    private static void ApplyContact(CrmContact contact, CrmContactInput input, bool first)
    {
        var name = Required(input.Name, 200, "Имя контакта");
        var (position, phone, email, notes) = (Text(input.Position, 200, "Должность"), Text(input.Phone, 200, "Телефон"), Email(input.Email), Text(input.Notes, 1000, "Примечание"));
        if (phone is null && email is null)
        {
            throw new FieldValidationException("Укажите телефон или email контакта.");
        }

        (contact.Name, contact.Position, contact.Phone, contact.Email, contact.Notes, contact.IsPrimary) = (name, position, phone, email, notes, input.IsPrimary || first);
    }
}
