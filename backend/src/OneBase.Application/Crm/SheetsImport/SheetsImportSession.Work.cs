using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

internal sealed partial class SheetsImportSession
{
    // ---------- Клиент строки ----------

    /// <summary>Клиент строки листа операций; не найден — строка в «несопоставленные» и пропускается.</summary>
    private ClientRef? RowClient(SheetGrid g, int row, string name, Section section, string what, string? context = null)
    {
        if (ClientByName(name) is { } client)
        {
            return client;
        }

        section.Skipped++;
        Unmatched.Add(new SheetsImportIssue(g.Name, row, name.Length == 0
            ? $"{what}: не указан клиент{(string.IsNullOrWhiteSpace(context) ? "" : $" («{Text(context, 80)}»)")} — строка пропущена."
            : $"{what}: клиента «{name}» нет в листе «Клиенты» и в OneBase — строка пропущена. Исправьте название в таблице или заведите клиента."));
        return null;
    }

    // ---------- Оборудование у клиентов ----------

    private sealed record MachineRef(Guid Id, Guid ClientId, string Manufacturer, string Model, string? Serial, CrmEquipment Entity);

    private readonly List<MachineRef> machines = [];
    private readonly Dictionary<Guid, CrmEquipment> dbEquipment = [];

    private sealed record EquipmentRow(ClientRef Client, string Manufacturer, Guid? ManufacturerId, string Model, string? Serial, int? Year, DateOnly? Installed,
        DateOnly? Warranty, DateOnly? LastService, string? Notes);

    public async Task ReadEquipmentAsync(ReportDocument doc, CancellationToken ct)
    {
        var section = Open("equipment", "Оборудование у клиентов", "Оборудование у клиентов");
        foreach (var e in await db.CrmEquipment.ToListAsync(ct))
        {
            dbEquipment[e.Id] = e;
        }

        if (SheetGrid.Find(doc, "Оборудование у клиентов", "Клиент") is not { HeaderRow: > 0 } g)
        {
            return;
        }

        int client = g.Col("Клиент"), maker = g.Col("Производитель"), model = g.Col("Модель"), type = g.Col("Тип оборудования"), serial = g.Col("Серийный номер"),
            installed = g.Col("Дата установки"), warranty = g.Col("Гарантия до"), consumables = g.Col("Какие расходники"), service = g.Col("Последний сервис"),
            comment = g.Col("Комментарий"), contract = g.Col("Договор с клиентом"), supplierContract = g.Col("Договор с поставщиком");
        var parsed = new List<(int, string, string, EquipmentRow)>();
        foreach (var row in g.DataRows())
        {
            var name = g.Cell(row, client);
            if (name.Length == 0 && g.Cell(row, model).Length == 0)
            {
                continue;
            }

            section.Rows++;
            if (RowClient(g, row, name, section, "Оборудование") is not { } owner)
            {
                continue;
            }

            var makerName = g.Cell(row, maker);
            var modelText = Text(g.Cell(row, model), 200);
            var typeText = g.Cell(row, type);
            if (modelText is null)
            {
                modelText = Text(typeText, 200) ?? "Модель не указана";
                Warnings.Add(new SheetsImportIssue(g.Name, row, $"«{name}»: модель не указана — записан тип оборудования «{modelText}»."));
            }

            var installedText = g.Cell(row, installed);
            var installedDate = Date(installedText);
            int? year = installedDate?.Year;
            if (installedDate is null && Regex.Match(installedText, @"\b(19|20)\d{2}\b") is { Success: true } y)
            {
                year = int.Parse(y.Value);
            }
            else if (installedDate is null && installedText.Length > 0)
            {
                Warnings.Add(new SheetsImportIssue(g.Name, row, $"«{name}»: дата установки «{installedText}» не узнана — записана в заметки."));
            }

            var warrantyDate = Date(g.Cell(row, warranty));
            var notes = Join("\n", Text(g.Cell(row, comment), 1500), Lines(
                ("Тип оборудования", typeText),
                ("Какие расходники нужны", g.Cell(row, consumables)),
                ("Договор с клиентом", g.Cell(row, contract)),
                ("Договор с поставщиком", g.Cell(row, supplierContract)),
                ("Дата установки в таблице", installedDate is null && year is null ? installedText : null)));
            var serialText = Text(g.Cell(row, serial), 100);
            var data = new EquipmentRow(owner, makerName, Dict(CrmDictionaryKind.Manufacturer, makerName), modelText, serialText, year, installedDate,
                warrantyDate is { } w && (installedDate is null || w >= installedDate) ? w : null, Date(g.Cell(row, service)), Text(notes ?? "", 2000));
            var key = $"{TableImport.Norm(name)}|{TableImport.Norm(makerName)}|{TableImport.Norm(modelText)}|{TableImport.Norm(serialText)}";
            var hash = SheetGrid.Hash(owner.Id.ToString(), makerName, modelText, serialText, installedText, Invariant(data.Warranty), Invariant(data.LastService), data.Notes);
            parsed.Add((row, key, hash, data));
        }

        var lines = Keyed(parsed);
        var keys = lines.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        var taken = new HashSet<Guid>();
        foreach (var line in lines)
        {
            var d = line.Data;
            var (act, link) = Match(g.Name, Entities.Equipment, line, keys);
            CrmEquipment? entity = null;
            if (link is not null && dbEquipment.TryGetValue(link.EntityId, out var linked))
            {
                entity = linked;
                if (act == Act.Same)
                {
                    section.Same++;
                }
                else
                {
                    section.Changed++;
                    if (apply)
                    {
                        var before = Snapshot(linked);
                        FillEquipment(linked, d);
                        Change("equipment", linked.Id, linked.ClientId, g.Name, line.Row, before, Snapshot(linked));
                    }

                    Relink(link, line);
                }
            }
            else
            {
                var serialKey = TableImport.Norm(d.Serial);
                entity = dbEquipment.Values.FirstOrDefault(e => !taken.Contains(e.Id) && !linkedIds.Contains(e.Id) && (serialKey.Length > 0
                    ? TableImport.Norm(e.SerialNumber) == serialKey && e.ManufacturerId == d.ManufacturerId
                    : e.ClientId == d.Client.Id && e.ManufacturerId == d.ManufacturerId && TableImport.Norm(e.Model) == TableImport.Norm(d.Model) && e.SerialNumber is null));
                if (entity is not null)
                {
                    section.Matched++;
                }
                else
                {
                    entity = new CrmEquipment { ClientId = d.Client.Id, Model = d.Model };
                    FillEquipment(entity, d);
                    if (apply)
                    {
                        db.CrmEquipment.Add(entity);
                    }

                    section.New++;
                }

                Link(g.Name, line.Key, line.Row, Entities.Equipment, entity.Id, line.Hash);
            }

            taken.Add(entity.Id);
            machines.Add(new MachineRef(entity.Id, d.Client.Id, d.Manufacturer, d.Model, d.Serial, entity));
        }
    }

    private static object Snapshot(CrmEquipment e) => new { e.ClientId, e.ManufacturerId, e.Model, e.SerialNumber, e.Year, e.InstalledOn, e.WarrantyUntil, e.LastServiceOn, e.Notes };

    private void FillEquipment(CrmEquipment e, EquipmentRow d)
    {
        e.ClientId = d.Client.Id;
        e.ManufacturerId = d.ManufacturerId;
        e.Model = d.Model;
        e.SerialNumber = d.Serial;
        e.Year = d.Year;
        e.InstalledOn = d.Installed;
        e.WarrantyUntil = d.Warranty;
        e.LastServiceOn = d.LastService is { } s && (e.LastServiceOn is null || s > e.LastServiceOn) ? s : e.LastServiceOn;
        e.Notes = d.Notes;
        e.UpdatedAt = now;
    }

    /// <summary>Id записей, у которых уже есть сопоставление (их не берём как «найденные в OneBase» для другой строки).</summary>
    private HashSet<Guid> linkedIds => linkedIdsCache ??= links.Values.Select(l => l.EntityId).ToHashSet();
    private HashSet<Guid>? linkedIdsCache;

    /// <summary>Машина клиента по тексту «REX RVF 327, S/N 32738161026»: по серийному номеру, иначе по модели.</summary>
    private MachineRef? Machine(Guid clientId, string text)
    {
        if (text.Length == 0)
        {
            return null;
        }

        var own = machines.Where(m => m.ClientId == clientId).ToList();
        if (Regex.Match(text, @"S/?N\s*[:№.]?\s*([^,;]+)", RegexOptions.IgnoreCase) is { Success: true } sn)
        {
            // Серийный номер пишут по-разному («3361 0624», «857.099»): сравниваются только буквы и цифры.
            var serial = ArticleKey(sn.Groups[1].Value);
            if (serial.Length > 0 && own.Where(m => ArticleKey(m.Serial) == serial).ToList() is [var bySerial])
            {
                return bySerial;
            }
        }

        var bare = TableImport.Norm(Regex.Replace(text, @",?\s*S/?N.*$", "", RegexOptions.IgnoreCase));
        var byModel = own.Where(m => bare.Contains(TableImport.Norm(m.Model), StringComparison.Ordinal)).ToList();
        return byModel.Count == 1 ? byModel[0] : null;
    }

    // ---------- Сделки ----------

    private sealed record DealRow(ClientRef Client, string Title, Guid? DirectionId, Guid? ManufacturerId, CrmDealStage Stage, int Probability, decimal Amount,
        string Currency, DateOnly? Expected, Guid? LossReasonId, Guid? Manager, string? Notes);

    public async Task ReadDealsAsync(ReportDocument doc, CancellationToken ct)
    {
        var section = Open("deals", "Сделки", "Сделки");
        if (SheetGrid.Find(doc, "Сделки", "Клиент") is not { HeaderRow: > 0 } g)
        {
            return;
        }

        var dbDeals = await db.CrmDeals.ToListAsync(ct);
        int client = g.Col("Клиент"), direction = g.Col("Направление"), maker = g.Col("Производитель"), m1 = g.Col("Модель / товар 1"), m2 = g.Col("Модель / товар 2"),
            m3 = g.Col("Модель / товар 3"), qty = g.Col("Кол-во"), asked = g.Col("Дата запроса"), makerQuote = g.Col("КП от производителя"), clientQuote = g.Col("КП клиенту"),
            buy = g.Col("Цена закупки"), sell = g.Col("Цена клиенту"), contract = g.Col("Цена по контракту"), currency = g.Col("Валюта"), amount = g.Col("Сумма сделки"),
            margin = g.Col("Маржа"), marginPercent = g.Col("Маржа, %"), stage = g.Col("Стадия"), probability = g.Col("Вероятность"), expected = g.Col("Ожидаемое закрытие"),
            loss = g.Col("Причина отказа"), manager = g.Col("Менеджер"), comment = g.Col("Комментарий"), oldStatus = g.Col("Статус в старом файле");
        var parsed = new List<(int, string, string, DealRow)>();
        foreach (var row in g.DataRows())
        {
            var name = g.Cell(row, client);
            if (name.Length == 0)
            {
                continue;
            }

            section.Rows++;
            if (RowClient(g, row, name, section, "Сделка") is not { } owner)
            {
                continue;
            }

            var models = Join(" + ", g.Cell(row, m1), g.Cell(row, m2), g.Cell(row, m3));
            var directionName = g.Cell(row, direction);
            var makerName = g.Cell(row, maker);
            var stageText = g.Cell(row, stage);
            var stageValue = MapStage(stageText);
            if (stageValue is null)
            {
                Warnings.Add(new SheetsImportIssue(g.Name, row, $"«{name}»: стадия «{stageText}» не узнана — «лид», стадия из таблицы — в заметках."));
            }

            var amountValue = Number(g.Cell(row, amount)) ?? 0;
            var currencyText = g.Cell(row, currency).ToUpperInvariant();
            var currencyValue = currencyText is "EUR" or "USD" or "UZS" ? currencyText : "UZS";
            if (amountValue > 0 && currencyText.Length == 0)
            {
                Warnings.Add(new SheetsImportIssue(g.Name, row, $"«{name}»: у суммы {Fmt(amountValue)} нет валюты — записано в сумах, проверьте."));
            }

            var marginText = Number(g.Cell(row, marginPercent)) is { } mp ? $"{Fmt(Math.Round(mp * 100, 1))} %" : null;
            var notes = Join("\n", Text(g.Cell(row, comment), 2000), Lines(
                ("Стадия в таблице", stageValue is null ? stageText : null),
                ("Статус в старом файле", g.Cell(row, oldStatus)),
                ("Кол-во", g.Cell(row, qty)),
                ("Цена закупки", Number(g.Cell(row, buy)) is { } b ? Fmt(b) : null),
                ("Цена клиенту", Number(g.Cell(row, sell)) is { } s ? Fmt(s) : null),
                ("Цена по контракту", Number(g.Cell(row, contract)) is { } c ? Fmt(c) : null),
                ("Маржа", Join(", ", Number(g.Cell(row, margin)) is { } m ? Fmt(m) : null, marginText)),
                ("Дата запроса", DateText(g.Cell(row, asked))),
                ("КП от производителя", DateText(g.Cell(row, makerQuote))),
                ("КП клиенту", DateText(g.Cell(row, clientQuote)))));
            var managerName = g.Cell(row, manager);
            var managerId = Person(managerName, g.Name, row);
            var stageFinal = stageValue ?? CrmDealStage.Lead;
            var data = new DealRow(owner,
                Text(models ?? Join(" — ", makerName, directionName) ?? "Сделка", 300)!,
                Dict(CrmDictionaryKind.Direction, directionName),
                Dict(CrmDictionaryKind.Manufacturer, makerName),
                stageFinal,
                (int)Math.Round((Number(g.Cell(row, probability)) ?? 0) * 100),
                amountValue,
                currencyValue,
                Date(g.Cell(row, expected)),
                g.Cell(row, loss) is { Length: > 0 } reason ? Dict(CrmDictionaryKind.LossReason, reason) : null,
                managerId,
                Text(notes ?? "", 4000));
            var key = string.Join('|', TableImport.Norm(name), TableImport.Norm(directionName), TableImport.Norm(makerName), TableImport.Norm(models), Invariant(Date(g.Cell(row, asked))));
            var hash = SheetGrid.Hash(owner.Id.ToString(), data.Title, directionName, makerName, stageText, Invariant(data.Probability), Invariant(amountValue), currencyValue,
                Invariant(data.Expected), g.Cell(row, loss), managerName, managerId?.ToString(), data.Notes);
            parsed.Add((row, key, hash, data));
        }

        var lines = Keyed(parsed);
        var keys = lines.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        var taken = new HashSet<Guid>();
        foreach (var line in lines)
        {
            var d = line.Data;
            var (act, link) = Match(g.Name, Entities.Deal, line, keys);
            if (link is not null && dbDeals.FirstOrDefault(x => x.Id == link.EntityId) is { } linked)
            {
                if (act == Act.Same)
                {
                    section.Same++;
                    continue;
                }

                section.Changed++;
                if (apply)
                {
                    var before = Snapshot(linked);
                    FillDeal(linked, d);
                    Change("deal", linked.Id, linked.ClientId, g.Name, line.Row, before, Snapshot(linked));
                }

                Relink(link, line);
                continue;
            }

            var existing = dbDeals.FirstOrDefault(x => !taken.Contains(x.Id) && !linkedIds.Contains(x.Id) && x.ClientId == d.Client.Id
                                                        && TableImport.Norm(x.Title) == TableImport.Norm(d.Title));
            if (existing is not null)
            {
                taken.Add(existing.Id);
                section.Matched++;
                Link(g.Name, line.Key, line.Row, Entities.Deal, existing.Id, line.Hash);
                continue;
            }

            var deal = new CrmDeal { ClientId = d.Client.Id, Title = d.Title, Currency = d.Currency, CreatedById = ctx.UserId };
            FillDeal(deal, d);
            if (apply)
            {
                db.CrmDeals.Add(deal);
            }

            section.New++;
            Link(g.Name, line.Key, line.Row, Entities.Deal, deal.Id, line.Hash);
        }
    }

    private static string? DateText(string value) => Date(value) is { } d ? Fmt(d) : Text(value, 100);

    private static object Snapshot(CrmDeal d) => new
    {
        d.Title, d.DirectionId, d.ManufacturerId, Stage = d.Stage.ToString(), d.Probability, d.Amount, d.Currency, d.ExpectedCloseDate, d.LossReasonId, d.ManagerId, d.Notes,
    };

    private void FillDeal(CrmDeal deal, DealRow d)
    {
        deal.ClientId = d.Client.Id;
        deal.Title = d.Title;
        deal.DirectionId = d.DirectionId;
        deal.ManufacturerId = d.ManufacturerId;
        deal.Stage = d.Stage;
        deal.Probability = Math.Clamp(d.Probability, 0, 100);
        deal.Amount = d.Amount;
        deal.Currency = d.Currency;
        deal.ExpectedCloseDate = d.Expected;
        deal.LossReasonId = d.Stage == CrmDealStage.Lost ? d.LossReasonId : null;
        deal.ClosedOn = d.Stage is CrmDealStage.Completed or CrmDealStage.Lost ? deal.ClosedOn ?? d.Expected ?? Today : null;
        deal.ManagerId = d.Manager;
        deal.Notes = d.Notes;
        deal.UpdatedAt = now;
    }

    /// <summary>Стадии таблицы → этапы OneBase (раздел 9 аудита).</summary>
    private static CrmDealStage? MapStage(string text) => TableImport.Norm(text) switch
    {
        "интерес" => CrmDealStage.Lead,
        "запрос" or "ожидание тз" => CrmDealStage.Qualification,
        "кп отправлено" => CrmDealStage.Proposal,
        "переговоры" => CrmDealStage.Negotiation,
        "контракт" => CrmDealStage.Contract,
        "производство" => CrmDealStage.Prepayment,
        "доставка" => CrmDealStage.Shipment,
        "установка" => CrmDealStage.Installation,
        "выиграна" => CrmDealStage.Completed,
        "проиграна" => CrmDealStage.Lost,
        _ => null,
    };

    // ---------- История ----------

    private sealed record ActivityRow(ClientRef Client, DateOnly Date, CrmActivityKind Kind, string Summary, string? NextStep, DateOnly? Due, bool Done, Guid? Author);

    /// <summary>Начало блока заметок клиента с записями истории без даты.</summary>
    private const string UndatedTitle = "Записи истории без даты (из таблицы):";

    public async Task ReadHistoryAsync(ReportDocument doc, CancellationToken ct)
    {
        var section = Open("history", "История работы с клиентами", "История");
        if (SheetGrid.Find(doc, "История", "Дата") is not { HeaderRow: > 0 } g)
        {
            return;
        }

        var journal = ServiceNumbers(doc);
        var dbActivities = await db.CrmActivities.ToListAsync(ct);
        int date = g.Col("Дата"), client = g.Col("Клиент"), direction = g.Col("Направление"), type = g.Col("Тип события"), what = g.Col("Что произошло"),
            next = g.Col("Следующий шаг"), due = g.Col("Срок следующего шага"), done = g.Col("Выполнено"), manager = g.Col("Менеджер"), source = g.Col("Источник записи");
        var parsed = new List<(int, string, string, ActivityRow)>();
        var undated = new Dictionary<Guid, (ClientRef Client, List<string> Lines)>();
        var auto = 0;
        foreach (var row in g.DataRows())
        {
            var name = g.Cell(row, client);
            var text = g.Cell(row, what);
            if (name.Length == 0 && text.Length == 0)
            {
                continue;
            }

            var sourceText = g.Cell(row, source);
            if (sourceText.StartsWith("Авто:", StringComparison.OrdinalIgnoreCase))
            {
                // Сводки продаж и записи журнала сервиса — повтор листов продаж и «Сервис журнала»: не переносятся. Запись сервиса, которой
                // в журнале уже нет (отменённый план), — единственный след: переносится в историю.
                var number = Regex.Match(sourceText, @"журнал\s+(\S+)", RegexOptions.IgnoreCase);
                if (!number.Success || journal.Contains(number.Groups[1].Value.Trim()))
                {
                    auto++;
                    continue;
                }
            }

            section.Rows++;
            if (RowClient(g, row, name, section, "История", text) is not { } owner)
            {
                continue;
            }

            var typeText = g.Cell(row, type);
            var kindValue = TableImport.Norm(typeText) switch
            {
                "звонок" => CrmActivityKind.Call,
                "встреча" => CrmActivityKind.Meeting,
                "визит на производство" or "визит" => CrmActivityKind.Visit,
                "переписка" or "сообщение" => CrmActivityKind.Message,
                "письмо" or "email" => CrmActivityKind.Email,
                _ => CrmActivityKind.Note,
            };
            var prefix = kindValue == CrmActivityKind.Note && TableImport.Norm(typeText) is not ("" or "заметка") ? $"{typeText}: " : "";
            var directionText = g.Cell(row, direction);
            var clientSource = sourceText.Length > 0 && !sourceText.StartsWith("Авто:", StringComparison.OrdinalIgnoreCase)
                               && owner.Entity.SourceId is { } sid && dictionary.Values.FirstOrDefault(i => i.Id == sid) is { } src
                               && TableImport.Norm(src.Name) == TableImport.Norm(sourceText)
                ? null
                : sourceText.StartsWith("Авто:", StringComparison.OrdinalIgnoreCase) ? null : Text(sourceText, 200);
            var summary = Text(Join(" ", prefix + text, directionText.Length > 0 ? $"[{directionText}]" : null,
                clientSource is not null ? $"(источник: {clientSource})" : null) ?? "", 4000) ?? typeText;
            var dateValue = Date(g.Cell(row, date));
            if (dateValue is null)
            {
                // Без даты запись истории не ставится в хронологию — дату не придумываем: текст уходит в заметки клиента.
                if (!undated.TryGetValue(owner.Id, out var list))
                {
                    undated[owner.Id] = list = (owner, []);
                }

                list.Lines.Add(summary);
                section.Skipped++;
                Notes.Add(new SheetsImportIssue(g.Name, row, $"«{name}»: запись истории без даты — перенесена в заметки клиента («Записи истории без даты»)."));
                continue;
            }

            var nextText = Text(g.Cell(row, next), 500);
            var authorName = g.Cell(row, manager);
            var author = Person(authorName, g.Name, row);
            var data = new ActivityRow(owner, dateValue.Value, kindValue, summary, nextText, Date(g.Cell(row, due)), Yes(g.Cell(row, done)), author);
            var key = string.Join('|', Invariant(dateValue), TableImport.Norm(name), SheetGrid.Hash(text));
            var hash = SheetGrid.Hash(owner.Id.ToString(), Invariant(dateValue), typeText, summary, nextText, Invariant(data.Due), data.Done.ToString(), authorName, author?.ToString());
            parsed.Add((row, key, hash, data));
        }

        if (auto > 0)
        {
            Notes.Add(new SheetsImportIssue(g.Name, 0, $"Строк «Авто: …» — {auto}: это сводки продаж и записи журнала сервиса, они переносятся из своих листов, не повторно."));
        }

        var lines = Keyed(parsed);
        var keys = lines.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        var taken = new HashSet<Guid>();
        foreach (var line in lines)
        {
            var d = line.Data;
            var (act, link) = Match(g.Name, Entities.Activity, line, keys);
            if (link is not null && dbActivities.FirstOrDefault(x => x.Id == link.EntityId) is { } linked)
            {
                if (act == Act.Same)
                {
                    section.Same++;
                    continue;
                }

                section.Changed++;
                if (apply)
                {
                    var before = Snapshot(linked);
                    FillActivity(linked, d);
                    Change("activity", linked.Id, linked.ClientId, g.Name, line.Row, before, Snapshot(linked));
                }

                Relink(link, line);
                continue;
            }

            var existing = dbActivities.FirstOrDefault(x => !taken.Contains(x.Id) && !linkedIds.Contains(x.Id) && x.ClientId == d.Client.Id && x.Date == d.Date
                                                             && TableImport.Norm(x.Summary) == TableImport.Norm(d.Summary));
            if (existing is not null)
            {
                taken.Add(existing.Id);
                section.Matched++;
                Link(g.Name, line.Key, line.Row, Entities.Activity, existing.Id, line.Hash);
                continue;
            }

            var activity = new CrmActivity { ClientId = d.Client.Id, Summary = d.Summary };
            FillActivity(activity, d);
            if (apply)
            {
                db.CrmActivities.Add(activity);
            }

            section.New++;
            Link(g.Name, line.Key, line.Row, Entities.Activity, activity.Id, line.Hash);
        }

        foreach (var (owner, texts) in undated.Values)
        {
            var block = UndatedTitle + "\n" + string.Join("\n", texts.Select(t => $"— {t}"));
            if (apply && (owner.Entity.Notes is null || !owner.Entity.Notes.Contains(block, StringComparison.Ordinal)))
            {
                var start = owner.Entity.Notes?.IndexOf(UndatedTitle, StringComparison.Ordinal) ?? -1;
                var kept = start >= 0 ? owner.Entity.Notes![..start].TrimEnd() : owner.Entity.Notes;
                owner.Entity.Notes = Text(Join("\n\n", kept, block) ?? "", 4000);
            }
        }
    }

    private static object Snapshot(CrmActivity a) => new { a.Date, Kind = a.Kind.ToString(), a.Summary, a.NextStep, a.NextStepDue, a.NextStepDoneAt, a.AuthorId };

    private static void FillActivity(CrmActivity a, ActivityRow d)
    {
        a.ClientId = d.Client.Id;
        a.Date = d.Date;
        a.Kind = d.Kind;
        a.Summary = d.Summary;
        a.NextStep = d.NextStep;
        a.NextStepDue = d.NextStep is null ? null : d.Due;
        a.NextStepDoneAt = d.NextStep is not null && d.Done ? a.NextStepDoneAt ?? Noon(d.Due ?? d.Date) : null;
        a.AuthorId = d.Author;
    }

    /// <summary>Номера записей «Сервис журнала» — чтобы отличить сводку записи, которая в журнале есть, от следа удалённой.</summary>
    private static HashSet<string> ServiceNumbers(ReportDocument doc)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (SheetGrid.Find(doc, "Сервис журнал", "№ записи") is { HeaderRow: > 0 } g)
        {
            var col = g.Col("№ записи");
            foreach (var row in g.DataRows())
            {
                if (g.Cell(row, col) is { Length: > 0 } n)
                {
                    result.Add(n);
                }
            }
        }

        return result;
    }

    // ---------- Сервис журнал ----------

    private sealed record ServiceRow(ClientRef Client, string Number, DateOnly Date, MachineRef? Machine, CrmServiceKind Kind, CrmServiceStatus Status, string Title,
        string? Description, string? Resolution, DateOnly? Due, Guid? Engineer, string Work);

    public async Task ReadServiceAsync(ReportDocument doc, CancellationToken ct)
    {
        var section = Open("service", "Сервис: выезды и работы (ремонты)", "Сервис журнал");
        if (SheetGrid.Find(doc, "Сервис журнал", "№ записи") is not { HeaderRow: > 0 } g)
        {
            return;
        }

        var dbTickets = await db.CrmServiceTickets.Include(t => t.Visits).ToListAsync(ct);
        int number = g.Col("№ записи"), date = g.Col("Дата"), client = g.Col("Клиент"), machine = g.Col("Оборудование"), type = g.Col("Тип работ"), engineer = g.Col("Инженер"),
            work = g.Col("Что сделано"), parts = g.Col("Потребность в запчастях"), which = g.Col("Какие запчасти"), status = g.Col("Статус работ"), next = g.Col("Следующий шаг"),
            due = g.Col("Срок шага"), comment = g.Col("Комментарий"), entered = g.Col("Внесено");
        var parsed = new List<(int, string, string, ServiceRow)>();
        foreach (var row in g.DataRows())
        {
            var num = g.Cell(row, number);
            var name = g.Cell(row, client);
            if (num.Length == 0 && name.Length == 0)
            {
                continue;
            }

            section.Rows++;
            if (RowClient(g, row, name, section, $"Сервис № {num}") is not { } owner)
            {
                continue;
            }

            if (Date(g.Cell(row, date)) is not { } day)
            {
                Errors.Add(new SheetsImportIssue(g.Name, row, $"Сервис № {num}: нет даты — строка пропущена."));
                section.Skipped++;
                continue;
            }

            var typeText = g.Cell(row, type);
            var kindValue = TableImport.Norm(typeText) switch
            {
                "пусконаладка" => CrmServiceKind.Commissioning,
                "техосмотр" or "то" or "плановое то" => CrmServiceKind.Maintenance,
                "гарантия" or "гарантийный ремонт" => CrmServiceKind.Warranty,
                "консультация" => CrmServiceKind.Consultation,
                _ => CrmServiceKind.Repair,
            };
            var statusText = g.Cell(row, status);
            var statusValue = TableImport.Norm(statusText) switch
            {
                "выполнено" or "выполнена" => CrmServiceStatus.Done,
                "в работе" => CrmServiceStatus.InProgress,
                "запланировано" or "запланирована" => CrmServiceStatus.Planned,
                "ждем запчасти" or "ожидание запчастей" => CrmServiceStatus.WaitingParts,
                "отменено" or "отменена" or "отменен" => CrmServiceStatus.Cancelled,
                _ => (CrmServiceStatus?)null,
            };
            if (statusValue is null)
            {
                Warnings.Add(new SheetsImportIssue(g.Name, row, $"Сервис № {num}: статус «{statusText}» не узнан — «новая»."));
            }

            var machineText = g.Cell(row, machine);
            var found = Machine(owner.Id, machineText);
            if (found is null && machineText.Length > 0)
            {
                Unmatched.Add(new SheetsImportIssue(g.Name, row, $"Сервис № {num}: машина «{machineText}» не найдена у клиента «{name}» в «Оборудовании у клиентов» — заявка без машины."));
            }

            var workText = g.Cell(row, work);
            var nextText = Join(", до ", g.Cell(row, next), DateText(g.Cell(row, due)));
            var description = Lines(
                ("Машина", found is null ? machineText : null),
                ("Что сделано / что обнаружено", workText),
                ("Потребность в запчастях", Join(": ", g.Cell(row, parts), g.Cell(row, which))),
                ("Следующий шаг", nextText),
                ("Комментарий", g.Cell(row, comment)),
                ("Внесено", DateText(g.Cell(row, entered))));
            var engineerName = g.Cell(row, engineer);
            var engineerId = Person(engineerName, g.Name, row);
            var data = new ServiceRow(owner, num, day, found, kindValue, statusValue ?? CrmServiceStatus.New,
                Text(Join(" · ", typeText.Length > 0 ? typeText : null, num.Length > 0 ? $"№ {num}" : null) ?? "Запись сервиса", 300)!,
                Text(description ?? "", 4000), statusValue == CrmServiceStatus.Done ? Text(workText, 4000) : null, Date(g.Cell(row, due)), engineerId, workText);
            var key = num.Length > 0 ? num : $"{TableImport.Norm(name)}|{Invariant(day)}";
            var hash = SheetGrid.Hash(owner.Id.ToString(), num, Invariant(day), found?.Id.ToString(), typeText, statusText, data.Description, engineerName, engineerId?.ToString());
            parsed.Add((row, key, hash, data));
        }

        RepairsFound = parsed.Count;
        var lines = Keyed(parsed);
        foreach (var line in lines.Where(l => l.Key.Contains('#')))
        {
            Duplicates.Add(new SheetsImportIssue(g.Name, line.Row, $"№ записи «{line.Data.Number}» повторяется в журнале — перенесена отдельной записью."));
        }

        var keys = lines.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var d = line.Data;
            var (act, link) = Match(g.Name, Entities.Service, line, keys);
            if (link is not null && dbTickets.FirstOrDefault(x => x.Id == link.EntityId) is { } linked)
            {
                if (act == Act.Same)
                {
                    section.Same++;
                    continue;
                }

                section.Changed++;
                if (apply)
                {
                    var before = Snapshot(linked);
                    FillTicket(linked, d, saved: true);
                    Change("service", linked.Id, linked.ClientId, g.Name, line.Row, before, Snapshot(linked));
                }

                Relink(link, line);
                continue;
            }

            var ticket = new CrmServiceTicket { ClientId = d.Client.Id, Title = d.Title, CreatedById = ctx.UserId };
            FillTicket(ticket, d, saved: false);
            if (apply)
            {
                db.CrmServiceTickets.Add(ticket);
            }

            section.New++;
            Link(g.Name, line.Key, line.Row, Entities.Service, ticket.Id, line.Hash);
        }
    }

    private static object Snapshot(CrmServiceTicket t) => new
    {
        t.EquipmentId, Kind = t.Kind.ToString(), Status = t.Status.ToString(), t.Title, t.Description, t.Resolution, t.OpenedOn, t.DueDate, t.ClosedOn, t.EngineerId,
    };

    /// <summary>saved — заявка уже в OneBase: новый выезд добавляется явно (иначе EF записал бы его как правку несуществующей строки).</summary>
    private void FillTicket(CrmServiceTicket t, ServiceRow d, bool saved)
    {
        t.ClientId = d.Client.Id;
        t.EquipmentId = d.Machine?.Id;
        t.Kind = d.Kind;
        t.Status = d.Status;
        t.Title = d.Title;
        t.Description = d.Description;
        t.Resolution = d.Resolution;
        t.OpenedOn = d.Date;
        t.DueDate = d.Due;
        t.PlannedOn = d.Status == CrmServiceStatus.Planned ? d.Date : t.PlannedOn;
        t.ClosedOn = d.Status is CrmServiceStatus.Done or CrmServiceStatus.Cancelled ? d.Date : null;
        t.EngineerId = d.Engineer;
        t.Billable = d.Kind is not (CrmServiceKind.Commissioning or CrmServiceKind.Warranty);
        t.UpdatedAt = now;
        // Строка журнала — один выезд или работа инженера в этот день.
        var visit = t.Visits.OrderBy(v => v.Date).FirstOrDefault();
        if (visit is null)
        {
            visit = new CrmServiceVisit { TicketId = t.Id, Date = d.Date, EngineerId = d.Engineer, Summary = Text(d.Work, 4000) };
            if (saved)
            {
                db.CrmServiceVisits.Add(visit);
            }

            t.Visits.Add(visit);
        }
        else
        {
            visit.Date = d.Date;
            visit.EngineerId = d.Engineer;
            visit.Summary = Text(d.Work, 4000);
        }

        if (apply && d.Status == CrmServiceStatus.Done && d.Machine?.Entity is { } machine && (machine.LastServiceOn is null || machine.LastServiceOn < d.Date))
        {
            machine.LastServiceOn = d.Date;
        }
    }

    // ---------- Запчасти: потребности клиентов ----------

    private sealed record RequestRow(ClientRef Client, DateOnly Date, Guid? ManufacturerId, string Text, decimal? Quantity, decimal? Price, string Currency,
        CrmRequestStatus Status, DateOnly? ClosedOn, Guid? Manager, string? Comment);

    public async Task ReadRequestsAsync(ReportDocument doc, CancellationToken ct)
    {
        var section = Open("requests", "Заявки на запчасти (потребности клиентов)", "Запчасти потребности клиентов");
        if (SheetGrid.Find(doc, "Запчасти потребности клиентов", "№ потребности") is not { HeaderRow: > 0 } g)
        {
            return;
        }

        var dbRequests = await db.CrmRequests.ToListAsync(ct);
        int number = g.Col("№ потребности"), date = g.Col("Дата заявки"), client = g.Col("Клиент"), type = g.Col("Тип / источник"), machine = g.Col("Оборудование"),
            node = g.Col("Узел оборудования"), part = g.Col("Запчасть"), qty = g.Col("Кол-во"), journal = g.Col("Из записи журнала"), owner = g.Col("Ответственный"),
            status = g.Col("Статус"), statusDate = g.Col("Дата смены статуса"), next = g.Col("Следующий шаг"), due = g.Col("Срок шага"), quote = g.Col("Сумма КП"),
            quoteCurrency = g.Col("Валюта КП"), prepaid = g.Col("Предоплата получена"), supplier = g.Col("Поставщик"), price = g.Col("Цена поставщика"),
            discounted = g.Col("Сумма поставщику"), paid = g.Col("Дата оплаты поставщику"), expected = g.Col("Ожидаемая дата"), arrived = g.Col("Поступило на склад"),
            closed = g.Col("Дата закрытия"), comment = g.Col("Комментарий");
        var parsed = new List<(int, string, string, RequestRow)>();
        foreach (var row in g.DataRows())
        {
            var num = g.Cell(row, number);
            var name = g.Cell(row, client);
            var partText = g.Cell(row, part);
            if (name.Length == 0 && partText.Length == 0)
            {
                continue;
            }

            section.Rows++;
            if (TableImport.Norm(name).StartsWith("склад", StringComparison.Ordinal))
            {
                section.Skipped++;
                Unmatched.Add(new SheetsImportIssue(g.Name, row, $"Потребность {num}: заявка «в запас» (на склад) — в OneBase заявки ведутся по клиентам, строка пропущена."));
                continue;
            }

            if (RowClient(g, row, name, section, $"Потребность {num}") is not { } who)
            {
                continue;
            }

            if (Date(g.Cell(row, date)) is not { } day)
            {
                Errors.Add(new SheetsImportIssue(g.Name, row, $"Потребность {num}: нет даты заявки — строка пропущена."));
                section.Skipped++;
                continue;
            }

            var statusText = g.Cell(row, status);
            var statusValue = TableImport.Norm(statusText) switch
            {
                "запрос цен" => CrmRequestStatus.New,
                "кп выставлено" or "предоплата получена" => CrmRequestStatus.Quoted,
                "заказ у поставщика" or "в пути" or "поступило на склад" => CrmRequestStatus.Ordered,
                "выдано клиенту" => CrmRequestStatus.Done,
                "отменена" or "отменено" => CrmRequestStatus.Declined,
                _ => (CrmRequestStatus?)null,
            };
            if (statusValue is null)
            {
                Warnings.Add(new SheetsImportIssue(g.Name, row, $"Потребность {num}: статус «{statusText}» не узнан — «новый»."));
            }

            var quantity = Number(g.Cell(row, qty));
            var quoteSum = Number(g.Cell(row, quote));
            var currencyText = g.Cell(row, quoteCurrency).ToUpperInvariant();
            var text = Join(" · ", partText, quantity is { } q ? $"{SheetGrid.Qty(q)} шт." : null, g.Cell(row, node) is { Length: > 0 } n ? $"узел: {n}" : null,
                g.Cell(row, machine) is { Length: > 0 } m ? $"машина: {m}" : null);
            var comment2 = Lines(
                ("№ потребности", num),
                ("Тип", g.Cell(row, type)),
                ("Статус в таблице", Join(" с ", statusText, DateText(g.Cell(row, statusDate)))),
                ("Следующий шаг", Join(", до ", g.Cell(row, next), DateText(g.Cell(row, due)))),
                ("Из записи журнала №", g.Cell(row, journal)),
                ("Сумма КП", quoteSum is { } qs ? $"{Fmt(qs)} {currencyText}".Trim() : null),
                ("Предоплата получена, сум", g.Cell(row, prepaid)),
                ("Поставщик", g.Cell(row, supplier)),
                ("Цена поставщика за шт. по прайсу, EUR", g.Cell(row, price)),
                ("Сумма поставщику со скидкой, EUR", g.Cell(row, discounted)),
                ("Оплата поставщику", DateText(g.Cell(row, paid))),
                ("Ожидаемая дата поступления", DateText(g.Cell(row, expected))),
                ("Поступило на склад", DateText(g.Cell(row, arrived))),
                ("Комментарий", g.Cell(row, comment)));
            var managerName = g.Cell(row, owner);
            var managerId = Person(managerName, g.Name, row);
            var closedOn = statusValue is CrmRequestStatus.Done or CrmRequestStatus.Declined ? Date(g.Cell(row, closed)) ?? Date(g.Cell(row, statusDate)) ?? day : (DateOnly?)null;
            var data = new RequestRow(who, day, Dict(CrmDictionaryKind.Manufacturer, g.Cell(row, supplier)), Text(text ?? partText, 1000)!, quantity,
                quoteSum is { } sum && quantity is > 0 ? Math.Round(sum / quantity.Value, 2) : null,
                currencyText is "EUR" or "USD" or "UZS" ? currencyText : "UZS", statusValue ?? CrmRequestStatus.New, closedOn, managerId, Text(comment2 ?? "", 2000));
            var key = num.Length > 0 ? num : $"{TableImport.Norm(name)}|{Invariant(day)}|{TableImport.Norm(partText)}";
            var hash = SheetGrid.Hash(who.Id.ToString(), Invariant(day), data.Text, Invariant(quantity), Invariant(data.Price), data.Currency, statusText, Invariant(closedOn),
                managerName, managerId?.ToString(), data.Comment);
            parsed.Add((row, key, hash, data));
        }

        var lines = Keyed(parsed);
        var keys = lines.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var d = line.Data;
            var (act, link) = Match(g.Name, Entities.Request, line, keys);
            if (link is not null && dbRequests.FirstOrDefault(x => x.Id == link.EntityId) is { } linked)
            {
                if (act == Act.Same)
                {
                    section.Same++;
                    continue;
                }

                section.Changed++;
                if (apply)
                {
                    var before = Snapshot(linked);
                    FillRequest(linked, d);
                    Change("request", linked.Id, linked.ClientId, g.Name, line.Row, before, Snapshot(linked));
                }

                Relink(link, line);
                continue;
            }

            var request = new CrmRequest { ClientId = d.Client.Id, Text = d.Text, CreatedById = ctx.UserId };
            FillRequest(request, d);
            if (apply)
            {
                db.CrmRequests.Add(request);
            }

            section.New++;
            Link(g.Name, line.Key, line.Row, Entities.Request, request.Id, line.Hash);
        }
    }

    private static object Snapshot(CrmRequest r) => new { r.Date, r.ManufacturerId, r.Text, r.Quantity, r.Price, r.Currency, Status = r.Status.ToString(), r.ClosedOn, r.ManagerId, r.Comment };

    private void FillRequest(CrmRequest r, RequestRow d)
    {
        r.ClientId = d.Client.Id;
        r.Date = d.Date;
        r.ManufacturerId = d.ManufacturerId;
        r.Product = "Запчасти";
        r.Text = d.Text;
        r.Quantity = d.Quantity;
        r.Price = d.Price;
        r.Currency = d.Currency;
        r.Status = d.Status;
        r.ClosedOn = d.ClosedOn;
        r.ManagerId = d.Manager;
        r.Comment = d.Comment;
        r.UpdatedAt = now;
    }

    // ---------- Каталог моделей ----------

    public async Task ReadModelsAsync(ReportDocument doc, CancellationToken ct)
    {
        var section = Open("models", "Каталог моделей оборудования", "Каталог");
        if (SheetGrid.Find(doc, "Каталог", "Производитель") is not { HeaderRow: > 0 } g)
        {
            return;
        }

        var dbModels = await db.CrmCatalogModels.ToListAsync(ct);
        int maker = g.Col("Производитель"), model = g.Col("Модель"), type = g.Col("Тип оборудования"), product = g.Col("Для какого продукта"),
            buy = g.Col("Цена закупки"), sell = g.Col("Цена клиенту"), currency = g.Col("Валюта"), comment = g.Col("Комментарий");
        var parsed = new List<(int, string, string, (Guid? Maker, string Model, string? Type, string? Product, decimal? Buy, decimal? Sell, string? Currency, string? Comment))>();
        foreach (var row in g.DataRows())
        {
            var modelText = Text(g.Cell(row, model), 200);
            if (modelText is null)
            {
                continue;
            }

            section.Rows++;
            var makerName = g.Cell(row, maker);
            var currencyText = g.Cell(row, currency).ToUpperInvariant();
            var data = (Dict(CrmDictionaryKind.Manufacturer, makerName), modelText, Text(g.Cell(row, type), 200), Text(g.Cell(row, product), 500), Number(g.Cell(row, buy)),
                Number(g.Cell(row, sell)), currencyText is "EUR" or "USD" or "UZS" ? currencyText : null, Text(g.Cell(row, comment), 2000));
            parsed.Add((row, $"{TableImport.Norm(makerName)}|{TableImport.Norm(modelText)}",
                SheetGrid.Hash(makerName, modelText, data.Item3, data.Item4, Invariant(data.Item5), Invariant(data.Item6), data.Item7, data.Item8), data));
        }

        var lines = Keyed(parsed);
        var keys = lines.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var d = line.Data;
            var (act, link) = Match(g.Name, Entities.Model, line, keys);
            var entity = link is not null ? dbModels.FirstOrDefault(m => m.Id == link.EntityId) : null;
            if (link is not null && entity is not null && act == Act.Same)
            {
                section.Same++;
                continue;
            }

            var isNew = false;
            if (entity is null)
            {
                entity = dbModels.FirstOrDefault(m => m.ManufacturerId == d.Maker && TableImport.Norm(m.Model) == TableImport.Norm(d.Model));
                if (entity is null)
                {
                    entity = new CrmCatalogModel { ManufacturerId = d.Maker, Model = d.Model };
                    dbModels.Add(entity);
                    isNew = true;
                    if (apply)
                    {
                        db.CrmCatalogModels.Add(entity);
                    }
                }
            }

            if (apply || isNew)
            {
                entity.Model = d.Model;
                entity.Type = d.Type;
                entity.Product = d.Product;
                entity.PurchasePrice = d.Buy;
                entity.ClientPrice = d.Sell;
                entity.Currency = d.Currency;
                entity.Comment = d.Comment;
                entity.UpdatedAt = isNew ? null : now;
            }

            if (link is not null)
            {
                section.Changed++;
                Relink(link, line);
            }
            else
            {
                if (isNew)
                {
                    section.New++;
                }
                else
                {
                    section.Matched++;
                }

                Link(g.Name, line.Key, line.Row, Entities.Model, entity.Id, line.Hash);
            }
        }
    }
}
