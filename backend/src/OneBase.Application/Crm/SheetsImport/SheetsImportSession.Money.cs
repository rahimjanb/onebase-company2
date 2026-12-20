using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// Продажи и оплаты по направлениям (клипсы и петли, запчасти, курица). Долг клиента в OneBase считается из журнала (продажи минус оплаты),
/// поэтому переносятся строки журнала, а не посчитанные в таблице столбцы. Где таблица считает оплату без строки оплаты (отметка «Оплачено»
/// у клипс до банковского учёта, розница «оплата в кассе»), заводится «производная» оплата с пометкой — тогда долги совпадают с таблицей.
/// </summary>
internal sealed partial class SheetsImportSession
{
    /// <summary>Ключ оплаты по отметке «Оплачено?» у продажи клипс.</summary>
    public const string DerivedPaid = "paid|";

    /// <summary>Ключ оплаты розничной продажи (в кассе).</summary>
    public const string DerivedRetail = "retail|";

    private const string Clips = "Клипсы и петли";
    private const string Parts = "Запчасти";
    private const string Chicken = "Курица";

    private List<CrmSale> dbSales = [];
    private List<CrmReceipt> dbReceipts = [];

    /// <summary>Оплаты клиента, проведённые по сервисным заявкам: загрузка их узнаёт (не задваивает), но не исправляет.</summary>
    private HashSet<Guid> serviceReceipts = [];
    private readonly HashSet<Guid> takenMoney = [];
    private readonly Dictionary<(Guid Client, string Direction), (string Name, decimal Sales, decimal Paid)> balances = [];
    private Section? derivedSection;

    public async Task LoadMoneyAsync(CancellationToken ct)
    {
        dbSales = await db.CrmSales.ToListAsync(ct);
        dbReceipts = await db.CrmReceipts.ToListAsync(ct);
        serviceReceipts = (await db.CrmServicePayments.Where(p => p.ReceiptId != null).Select(p => p.ReceiptId!.Value).ToListAsync(ct)).ToHashSet();
    }

    private sealed record SaleRow(ClientRef Client, string Direction, DateOnly Date, string Article, decimal Quantity, string Unit, decimal? Price, decimal Amount,
        DateOnly Due, string? Document, Guid? Manager, Guid? LotId, string? Notes);

    private sealed record ReceiptRow(ClientRef Client, string Direction, DateOnly Date, decimal Amount, CrmReceiptMethod Method, string? Document, string? Notes);

    /// <summary>Оплата, которую таблица считает без строки оплаты: заводится рядом с продажей.</summary>
    private sealed record Derived(string Prefix, decimal Amount, DateOnly Date, CrmReceiptMethod Method, string Notes);

    // ---------- Клипсы ----------

    public void ReadClipSales(ReportDocument doc)
    {
        var section = Open("clip-sales", "Продажи клипс и петель", "Клипсы продажи");
        if (SheetGrid.Find(doc, "Клипсы продажи", "Дата") is not { HeaderRow: > 0 } g)
        {
            return;
        }

        int date = g.Col("Дата"), client = g.Col("Клиент"), article = g.Col("Артикул"), qty = g.Col("Кол-во"), price = g.Col("Цена прод"), amount = g.Col("Выручка"),
            due = g.Col("Дата оплаты"), paidMark = g.Col("Оплачено?"), rest = g.Col("Остаток к оплате"), comment = g.Col("Комментарий"), allocated = g.Col("Оплачено по банку");
        var parsed = new List<(int, string, string, SaleRow)>();
        var derived = new Dictionary<int, Derived>();
        foreach (var row in g.DataRows())
        {
            var name = g.Cell(row, client);
            if (Date(g.Cell(row, date)) is not { } day)
            {
                if (name.Length > 0)
                {
                    section.Rows++;
                    section.Skipped++;
                    Errors.Add(new SheetsImportIssue(g.Name, row, $"«{name}»: нет даты продажи — строка пропущена."));
                }

                continue;
            }

            section.Rows++;
            var sum = Number(g.Cell(row, amount)) ?? 0;
            var articleText = g.Cell(row, article);
            if (sum <= 0)
            {
                section.Skipped++;
                Notes.Add(new SheetsImportIssue(g.Name, row, $"«{name}», {articleText}: сумма 0 ({Text(g.Cell(row, comment), 80) ?? "без комментария"}) — не продажа, не перенесена."));
                continue;
            }

            var quantity = Number(g.Cell(row, qty));
            if (quantity is not > 0)
            {
                section.Skipped++;
                Errors.Add(new SheetsImportIssue(g.Name, row, $"«{name}», {articleText}: нет количества — строка пропущена."));
                continue;
            }

            if (RowClient(g, row, name, section, "Продажа клипс") is not { } owner)
            {
                continue;
            }

            var dueDate = Due(g, row, day, g.Cell(row, due), owner);
            var mark = TableImport.Norm(g.Cell(row, paidMark));
            var partRest = Number(g.Cell(row, rest));
            var data = new SaleRow(owner, Clips, day, Text(articleText, 200) ?? "Клипсы", quantity!.Value, "шт", Number(g.Cell(row, price)), sum, dueDate, null,
                owner.Entity.ManagerId, null,
                Text(Lines(("Комментарий", g.Cell(row, comment)), ("«Оплачено?» в таблице", g.Cell(row, paidMark)),
                    ("Остаток к оплате (частично)", partRest is { } pr ? Fmt(pr) : null)) ?? "", 2000));
            var key = string.Join('|', Invariant(day), TableImport.Norm(name), TableImport.Norm(articleText), Invariant(quantity), Invariant(sum));
            parsed.Add((row, key, SaleHash(data), data));

            // Таблица: долг = выручка − max(разнесено из банка и кассы, отмеченная оплата). Отмеченное сверх разнесённого — оплата без строки.
            var marked = mark switch
            {
                "да" => sum,
                "частично" when partRest is { } r => Math.Max(0, sum - r),
                _ => 0,
            };
            if (mark == "частично" && partRest is null)
            {
                Warnings.Add(new SheetsImportIssue(g.Name, row, $"«{name}»: «Оплачено? — частично», но остаток не указан — оплата по отметке не заведена."));
            }

            var extra = Math.Round(marked - (Number(g.Cell(row, allocated)) ?? 0), 2);
            if (extra > 0)
            {
                // Дата оплаты в таблице не указана — ставится дата продажи (решение при аудите таблицы).
                derived[row] = new Derived(DerivedPaid, extra, Min(day, Today), CrmReceiptMethod.Bank,
                    $"Оплата по отметке «Оплачено? — {g.Cell(row, paidMark)}» в листе «{g.Name}» (продажа {Fmt(day)}, {articleText}): дата и способ оплаты в таблице не указаны — поставлена дата продажи.");
            }
        }

        UpsertSales(g, section, parsed, derived);
    }

    public void ReadClipReceipts(ReportDocument doc)
    {
        if (SheetGrid.Find(doc, "Клипсы оплаты", "Дата оплаты") is not { HeaderRow: > 0 } g)
        {
            Open("clip-receipts", "Оплаты за клипсы и петли", "Клипсы оплаты");
            return;
        }

        var map = BankNames(g, g.Col("Название в банке"), g.Col("Клиент в CRM"));
        int date = g.Col("Дата оплаты"), bank = g.Col("Из банка");
        ReadReceipts(g, Open("clip-cash", "Оплаты за клипсы и петли — наличные (вручную)", "Клипсы оплаты"), "касса", Clips, map,
            date, g.Col("Клиент", date), g.Col("Сумма", date), g.Col("Способ оплаты", date), -1, CrmReceiptMethod.Cash,
            [("Комментарий", g.Col("Комментарий", date))], -1);
        ReadReceipts(g, Open("clip-bank", "Оплаты за клипсы и петли — банк", "Клипсы оплаты"), "банк", Clips, map,
            bank, g.Col("Клиент", bank), g.Col("Сумма", bank), -1, -1, CrmReceiptMethod.Bank,
            [("Назначение платежа", g.Col("Назначение платежа", bank)), ("Счёт", g.Col("Счёт", bank))], g.Col("Контрагент в банке", bank));
    }

    // ---------- Запчасти ----------

    public void ReadPartSales(ReportDocument doc)
    {
        var section = Open("part-sales", "Продажи запчастей", "Запчасти продажи");
        if (SheetGrid.Find(doc, "Запчасти продажи", "Дата") is not { HeaderRow: > 0 } g)
        {
            return;
        }

        int date = g.Col("Дата"), number = g.Col("№ реализации"), client = g.Col("Клиент"), counterparty = g.Col("Контрагент в 1С"), maker = g.Col("Производитель"),
            name = g.Col("Наименование"), qty = g.Col("Кол-во"), net = g.Col("Сумма без НДС"), gross = g.Col("Сумма с НДС"), paid = g.Col("Оплачено?"),
            manager = g.Col("Менеджер"), comment = g.Col("Комментарий");
        var parsed = new List<(int, string, string, SaleRow)>();
        var derived = new Dictionary<int, Derived>();
        var termNoted = false;
        foreach (var row in g.DataRows())
        {
            var who = g.Cell(row, client);
            var part = g.Cell(row, name);
            if (Date(g.Cell(row, date)) is not { } day)
            {
                if (who.Length > 0 || part.Length > 0)
                {
                    section.Rows++;
                    section.Skipped++;
                    Errors.Add(new SheetsImportIssue(g.Name, row, $"«{who}», {part}: нет даты продажи — строка пропущена."));
                }

                continue;
            }

            section.Rows++;
            var sum = Number(g.Cell(row, gross)) ?? 0;
            var quantity = Number(g.Cell(row, qty));
            if (sum <= 0 || quantity is not > 0)
            {
                section.Skipped++;
                Errors.Add(new SheetsImportIssue(g.Name, row, $"«{who}», {part}: нет суммы с НДС или количества — строка пропущена."));
                continue;
            }

            if (RowClient(g, row, who, section, "Продажа запчастей") is not { } owner)
            {
                continue;
            }

            var retail = TableImport.Norm(owner.Name).StartsWith("розничн", StringComparison.Ordinal);
            if (!retail && !termNoted && owner.Entity.PaymentTermDays is null)
            {
                termNoted = true;
                Notes.Add(new SheetsImportIssue(g.Name, 0,
                    $"У продаж запчастей в таблице нет срока оплаты: срок — по условиям клиента в OneBase, не заданы — {CrmService.DefaultTermDays} дней после продажи."));
            }

            var docNo = Number(g.Cell(row, number)) is { } n ? SheetGrid.Qty(n) : Text(g.Cell(row, number), 100);
            var managerName = g.Cell(row, manager);
            var data = new SaleRow(owner, Parts, day, Text(part, 200) ?? "Запчасть", quantity!.Value, "шт", Math.Round(sum / quantity.Value, 2), sum,
                retail ? day : day.AddDays(owner.Entity.PaymentTermDays ?? CrmService.DefaultTermDays), docNo,
                Person(managerName, g.Name, row) ?? owner.Entity.ManagerId, null,
                Text(Lines(("Производитель", g.Cell(row, maker)), ("Контрагент в 1С", g.Cell(row, counterparty)),
                    ("Сумма без НДС", Number(g.Cell(row, net)) is { } v ? Fmt(v) : null), ("«Оплачено?» в таблице", g.Cell(row, paid)),
                    ("Менеджер в таблице", managerName), ("Комментарий", g.Cell(row, comment))) ?? "", 2000));
            var key = string.Join('|', Invariant(day), TableImport.Norm(who), docNo ?? "", TableImport.Norm(part), Invariant(quantity), Invariant(sum));
            parsed.Add((row, key, SaleHash(data), data));
            if (retail)
            {
                // «Розница — оплата в кассе, не сверяется» (сводка листа «Запчасти оплаты»): долга у розницы нет.
                derived[row] = new Derived(DerivedRetail, sum, day, CrmReceiptMethod.Cash, $"Розница: оплата в кассе при продаже ({Fmt(day)}, {part}) — так в таблице, строкой оплаты не ведётся.");
            }
        }

        UpsertSales(g, section, parsed, derived);
    }

    public void ReadPartReceipts(ReportDocument doc)
    {
        if (SheetGrid.Find(doc, "Запчасти оплаты", "Дата оплаты") is not { HeaderRow: > 0 } g)
        {
            Open("part-receipts", "Оплаты за запчасти", "Запчасти оплаты");
            return;
        }

        var map = BankNames(g, g.Col("Название в банке"), g.Col("Клиент в CRM"));
        int date = g.Col("Дата оплаты"), calendar = g.Col("Из платёжного календаря");
        ReadReceipts(g, Open("part-manual", "Оплаты за запчасти — вручную (банк до 01.11, наличные, карты)", "Запчасти оплаты"), "вручную", Parts, map,
            date, g.Col("Клиент", date), g.Col("Сумма", date), g.Col("Способ оплаты", date), g.Col("Договор", date), CrmReceiptMethod.Bank,
            [("Назначение / комментарий", g.Col("Назначение", date)), ("Источник", g.Col("Источник", date))], -1);
        ReadReceipts(g, Open("part-bank", "Оплаты за запчасти — банк (платёжный календарь)", "Запчасти оплаты"), "банк", Parts, map,
            calendar, g.Col("Клиент", calendar), g.Col("Сумма", calendar), -1, -1, CrmReceiptMethod.Bank,
            [("Назначение платежа", g.Col("Назначение платежа", calendar)), ("Счёт", g.Col("Счёт", calendar))], g.Col("Контрагент в банке", calendar));
    }

    // ---------- Курица ----------

    public async Task ReadChickenSalesAsync(ReportDocument doc, CancellationToken ct)
    {
        var section = Open("chicken-sales", "Продажи курицы", "Курица продажи");
        if (SheetGrid.Find(doc, "Курица продажи", "Дата отгрузки") is not { HeaderRow: > 0 } g)
        {
            return;
        }

        var lots = await db.CrmLots.AsNoTracking().ToDictionaryAsync(l => l.Number, l => l.Id, ct);
        var lotsMissing = new SortedDictionary<int, int>();
        int date = g.Col("Дата отгрузки"), contract = g.Col("№ договора"), client = g.Col("Клиент"), product = g.Col("Продукт"), qty = g.Col("Кол-во"),
            price = g.Col("Цена"), amount = g.Col("Сумма"), terms = g.Col("Условия оплаты"), first = g.Col("Дата первого платежа"), count = g.Col("Число платежей"),
            interval = g.Col("Интервал"), each = g.Col("Сумма одного платежа"), last = g.Col("Последний платёж"), comment = g.Col("Комментарий"), lot = g.Col("Партия");
        var parsed = new List<(int, string, string, SaleRow)>();
        foreach (var row in g.DataRows())
        {
            var who = g.Cell(row, client);
            if (Date(g.Cell(row, date)) is not { } day)
            {
                if (who.Length > 0)
                {
                    section.Rows++;
                    section.Skipped++;
                    Errors.Add(new SheetsImportIssue(g.Name, row, $"«{who}»: нет даты отгрузки — строка пропущена."));
                }

                continue;
            }

            section.Rows++;
            var sum = Number(g.Cell(row, amount)) ?? 0;
            var kg = Number(g.Cell(row, qty));
            if (sum <= 0 || kg is not > 0)
            {
                section.Skipped++;
                Errors.Add(new SheetsImportIssue(g.Name, row, $"«{who}»: нет суммы или количества — строка пропущена."));
                continue;
            }

            if (RowClient(g, row, who, section, "Продажа курицы") is not { } owner)
            {
                continue;
            }

            Guid? lotId = null;
            var lotText = g.Cell(row, lot);
            if (Number(lotText) is { } lotNo)
            {
                if (lots.TryGetValue((int)lotNo, out var id))
                {
                    lotId = id;
                }
                else
                {
                    lotsMissing[(int)lotNo] = lotsMissing.GetValueOrDefault((int)lotNo) + 1;
                }
            }

            var dueDate = Date(g.Cell(row, last)) is { } r && r >= day ? r : day;
            var schedule = Join(", ",
                Date(g.Cell(row, first)) is { } f ? $"первый платёж {Fmt(f)}" : null,
                Number(g.Cell(row, count)) is { } c ? $"платежей {SheetGrid.Qty(c)}" : null,
                Number(g.Cell(row, interval)) is { } i && i > 0 ? $"через {SheetGrid.Qty(i)} дн." : null,
                Number(g.Cell(row, each)) is { } e && e != sum ? $"по {Fmt(e)}" : null,
                $"последний {Fmt(dueDate)}");
            var data = new SaleRow(owner, Chicken, day, Text(g.Cell(row, product), 200) ?? "Курица", kg!.Value, "кг", Number(g.Cell(row, price)), sum, dueDate,
                Text(g.Cell(row, contract), 100), owner.Entity.ManagerId, lotId,
                Text(Lines(("Условия оплаты", g.Cell(row, terms)), ("График", schedule), ("Партия", lotId is null && lotText.Length > 0 ? lotText : null),
                    ("Комментарий", g.Cell(row, comment))) ?? "", 2000));
            var key = string.Join('|', Invariant(day), TableImport.Norm(g.Cell(row, contract)), TableImport.Norm(who), Invariant(kg), Invariant(sum));
            parsed.Add((row, key, SaleHash(data), data));
        }

        if (lotsMissing.Count > 0)
        {
            Warnings.Add(new SheetsImportIssue(g.Name, 0,
                $"Партий {string.Join(", ", lotsMissing.Keys.Select(k => $"№ {k}"))} нет в OneBase («Сырьё → Партии») — у {lotsMissing.Values.Sum()} продаж номер партии записан в заметки. Заведите партии и загрузите файл ещё раз — продажи привяжутся к ним."));
        }

        UpsertSales(g, section, parsed, []);
    }

    public void ReadChickenReceipts(ReportDocument doc)
    {
        if (SheetGrid.Find(doc, "Курица оплаты", "Дата оплаты") is not { HeaderRow: > 0 } g)
        {
            Open("chicken-receipts", "Оплаты за курицу", "Курица оплаты");
            return;
        }

        var map = BankNames(g, g.Col("Название в банке"), g.Col("Клиент в CRM"));
        int date = g.Col("Дата оплаты"), bank = g.Col("Из банка");
        ReadReceipts(g, Open("chicken-cash", "Оплаты за курицу — вручную (наличные)", "Курица оплаты"), "вручную", Chicken, map,
            date, g.Col("Клиент", date), g.Col("Сумма", date), g.Col("Способ оплаты", date), g.Col("№ договора", date), CrmReceiptMethod.Cash,
            [("Комментарий", g.Col("Комментарий", date))], -1);
        ReadReceipts(g, Open("chicken-bank", "Оплаты за курицу — банк", "Курица оплаты"), "банк", Chicken, map,
            bank, g.Col("Клиент", bank), g.Col("Сумма", bank), -1, g.Col("№ сделки", bank), CrmReceiptMethod.Bank,
            [("Назначение платежа", g.Col("Назначение платежа", bank)), ("Счёт", g.Col("Счёт", bank))], g.Col("Контрагент в банке", bank));
    }

    // ---------- Общее: продажи ----------

    private DateOnly Due(SheetGrid g, int row, DateOnly day, string text, ClientRef owner)
    {
        var term = owner.Entity.PaymentTermDays ?? CrmService.DefaultTermDays;
        if (Date(text) is { } due && due >= day && due <= day.AddDays(366))
        {
            return due;
        }

        Warnings.Add(new SheetsImportIssue(g.Name, row, text.Length == 0
            ? $"«{owner.Name}»: нет срока оплаты — {Fmt(day.AddDays(term))} ({term} дней)."
            : $"«{owner.Name}»: срок оплаты «{text}» не узнан или раньше продажи — {Fmt(day.AddDays(term))} ({term} дней)."));
        return day.AddDays(term);
    }

    private static string SaleHash(SaleRow d) => SheetGrid.Hash(d.Client.Id.ToString(), d.Direction, Invariant(d.Date), d.Article, Invariant(d.Quantity), d.Unit,
        Invariant(d.Price), Invariant(d.Amount), Invariant(d.Due), d.Document, d.Manager?.ToString(), d.LotId?.ToString(), d.Notes);

    private void UpsertSales(SheetGrid g, Section section, List<(int Row, string Key, string Hash, SaleRow Data)> parsed, Dictionary<int, Derived> derived)
    {
        ReportRepeats(g.Name, parsed, "Продажа", "дата, клиент, позиция, количество, сумма");
        var lines = Keyed(parsed);
        var keys = lines.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        var derivedLines = new List<(Line<SaleRow> Sale, Derived Paid, CrmSale Entity)>();
        foreach (var line in lines)
        {
            var d = line.Data;
            SalesFound++;
            AddDirection(d.Client, d.Direction);
            Balance(d.Client, d.Direction, d.Amount, 0);
            var (act, link) = Match(g.Name, Entities.Sale, line, keys);
            CrmSale? sale;
            if (link is not null)
            {
                sale = dbSales.FirstOrDefault(x => x.Id == link.EntityId);
                if (sale is null)
                {
                    section.Skipped++;
                    Notes.Add(new SheetsImportIssue(g.Name, line.Row, $"«{d.Client.Name}», {Fmt(d.Date)}, {d.Article}: продажа, перенесённая раньше, отменена в OneBase — заново не заводится."));
                    Balance(d.Client, d.Direction, -d.Amount, 0);
                    continue;
                }

                if (act == Act.Same)
                {
                    section.Same++;
                }
                else if (sale.SaleDocumentId is not null)
                {
                    section.Same++;
                    Warnings.Add(new SheetsImportIssue(g.Name, line.Row, $"«{d.Client.Name}», {Fmt(d.Date)}: строка изменилась, но продажа оформлена в OneBase документом — исправьте её в OneBase."));
                }
                else
                {
                    section.Changed++;
                    if (apply)
                    {
                        var before = Snapshot(sale);
                        FillSale(sale, d, existing: true);
                        Change("sale", sale.Id, sale.ClientId, g.Name, line.Row, before, Snapshot(sale));
                    }

                    Relink(link, line);
                }
            }
            else
            {
                sale = dbSales.FirstOrDefault(x => !takenMoney.Contains(x.Id) && !linkedIds.Contains(x.Id) && x.ClientId == d.Client.Id && x.Date == d.Date
                                                   && x.Amount == d.Amount && TableImport.Norm(x.Article) == TableImport.Norm(d.Article));
                if (sale is not null)
                {
                    section.Matched++;
                }
                else
                {
                    sale = new CrmSale { ClientId = d.Client.Id, Article = d.Article, CreatedById = ctx.UserId };
                    FillSale(sale, d, existing: false);
                    if (apply)
                    {
                        db.CrmSales.Add(sale);
                    }

                    section.New++;
                }

                Link(g.Name, line.Key, line.Row, Entities.Sale, sale.Id, line.Hash);
            }

            takenMoney.Add(sale.Id);
            if (derived.TryGetValue(line.Row, out var paid))
            {
                derivedLines.Add((line, paid, sale));
            }
        }

        if (derivedLines.Count == 0)
        {
            return;
        }

        derivedSection ??= Open("derived", "Оплаты без строки оплаты (отметка «Оплачено», розница в кассе)", g.Name);
        sheetsRead.Add(g.Name);
        var derivedKeys = derivedLines.Select(x => x.Paid.Prefix + x.Sale.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var (saleLine, paid, _) in derivedLines)
        {
            var d = saleLine.Data;
            var row = new ReceiptRow(d.Client, d.Direction, paid.Date, paid.Amount, paid.Method, d.Document, paid.Notes);
            var line = new Line<ReceiptRow>(saleLine.Row, paid.Prefix + saleLine.Key, ReceiptHash(row), row);
            derivedSection.Rows++;
            UpsertReceipt(g.Name, derivedSection, line, derivedKeys, natural: false);
        }
    }

    private static object Snapshot(CrmSale s) => new
    {
        s.ClientId, s.DirectionId, s.Date, s.Article, s.Quantity, s.Unit, s.Price, s.Amount, s.DueDate, s.DocumentNumber, s.ManagerId, s.LotId, s.Notes,
    };

    private void FillSale(CrmSale sale, SaleRow d, bool existing)
    {
        sale.ClientId = d.Client.Id;
        sale.DirectionId = Dict(CrmDictionaryKind.Direction, d.Direction);
        sale.Date = d.Date;
        sale.Article = d.Article;
        sale.Quantity = d.Quantity;
        sale.Unit = d.Unit;
        sale.Price = d.Price;
        sale.Amount = d.Amount;
        sale.DueDate = d.Due;
        sale.DocumentNumber = d.Document;
        sale.ManagerId = d.Manager;
        sale.LotId = d.LotId;
        sale.Notes = d.Notes;
        sale.UpdatedAt = existing ? now : null;
    }

    /// <summary>Направление у клиента (при записи): продажи по нему есть.</summary>
    private void AddDirection(ClientRef client, string direction)
    {
        if (apply)
        {
            AddDirection(client.Entity, direction);
        }
    }

    private void Balance(ClientRef client, string direction, decimal sales, decimal paid)
    {
        var b = balances.GetValueOrDefault((client.Id, direction), (Name: client.Name, Sales: 0m, Paid: 0m));
        balances[(client.Id, direction)] = (client.Name, b.Sales + sales, b.Paid + paid);
    }

    /// <summary>Одинаковые строки (все поля ключа совпали): переносятся обе, как в таблице, — но это возможный дубль.</summary>
    private void ReportRepeats<T>(string sheet, List<(int Row, string Key, string Hash, T Data)> parsed, string what, string fields)
    {
        var first = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (row, key, _, _) in parsed)
        {
            if (first.TryGetValue(key, out var f))
            {
                Duplicates.Add(new SheetsImportIssue(sheet, row,
                    $"{what}: строка совпадает со строкой {f} ({fields}) — перенесены обе, как считает таблица. Если это повтор — удалите строку в таблице и загрузите файл снова."));
            }
            else
            {
                first[key] = row;
            }
        }
    }

    // ---------- Общее: оплаты ----------

    /// <summary>Сопоставление «название в банке → клиент» из правого блока листа оплат.</summary>
    private static Dictionary<string, string> BankNames(SheetGrid g, int bankCol, int clientCol)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (bankCol < 0 || clientCol < 0)
        {
            return map;
        }

        foreach (var row in g.DataRows())
        {
            if (g.Cell(row, bankCol) is { Length: > 0 } bank && g.Cell(row, clientCol) is { Length: > 0 } client)
            {
                map.TryAdd(BankCore(bank), client);
            }
        }

        return map;
    }

    private static readonly Regex LegalForms = new(
        @"\b(mas\s?uliyati cheklangan jamiyati|masuliyati cheklangan jamiyati|xususiy korxonasi|xususiy korxona|oilaviy korxonasi|fermer xojaligi|mchj|xk|ok|fx|ooo|llc|aj|qk|ип|чп|ооо|мчж|хк|ок)\b",
        RegexOptions.Compiled);

    /// <summary>Название контрагента без формы собственности и кавычек: «"Azizon Mahsulot Servis" Mchj» → «azizon mahsulot servis».</summary>
    public static string BankCore(string? name) => Regex.Replace(LegalForms.Replace(TableImport.Norm(name), " "), @"\s+", " ").Trim();

    private Dictionary<string, List<ClientRef>>? coreIndex;

    /// <summary>Клиент оплаты: из столбца «Клиент»; там «⚠ не найден» или пусто — по таблице сопоставлений, затем по названию в банке без формы собственности.</summary>
    private ClientRef? PayClient(SheetGrid g, int row, string name, string counterparty, Dictionary<string, string> map, out string how)
    {
        how = "";
        if (name.Length > 0 && !name.StartsWith('⚠') && ClientByName(name) is { } byName)
        {
            return byName;
        }

        if (counterparty.Length == 0)
        {
            return null;
        }

        var core = BankCore(counterparty);
        if (map.TryGetValue(core, out var mapped) && ClientByName(mapped) is { } byMap)
        {
            how = $"по таблице сопоставлений листа («{counterparty}» → «{mapped}»)";
            return byMap;
        }

        if (coreIndex is null)
        {
            coreIndex = [];
            foreach (var c in clients.Values.DistinctBy(c => c.Id))
            {
                foreach (var k in new[] { BankCore(c.Name), BankCore(c.Entity.LegalName) }.Where(k => k.Length >= 3).Distinct())
                {
                    (coreIndex.TryGetValue(k, out var list) ? list : coreIndex[k] = []).Add(c);
                }
            }
        }

        if (core.Length >= 3 && coreIndex.TryGetValue(core, out var found) && found.DistinctBy(c => c.Id).Count() == 1)
        {
            how = $"по названию в банке («{counterparty}» = «{found[0].Name}» без формы собственности)";
            return found[0];
        }

        return null;
    }

    private static CrmReceiptMethod? Method(string text) => TableImport.Norm(text) switch
    {
        "" => null,
        var t when t.Contains("налич", StringComparison.Ordinal) || t.Contains("касс", StringComparison.Ordinal) => CrmReceiptMethod.Cash,
        var t when t.Contains("карт", StringComparison.Ordinal) => CrmReceiptMethod.Card,
        var t when t.Contains("зачет", StringComparison.Ordinal) => CrmReceiptMethod.Offset,
        var t when t.Contains("возврат", StringComparison.Ordinal) => CrmReceiptMethod.Return,
        var t when t.Contains("банк", StringComparison.Ordinal) || t.Contains("перечисл", StringComparison.Ordinal) => CrmReceiptMethod.Bank,
        _ => null,
    };

    /// <summary>
    /// Блок оплат листа (столбцы от <paramref name="dateCol"/> до <paramref name="endCol"/>): дата, клиент, сумма, способ, документ, заметки,
    /// контрагент в банке. Оплата без клиента — в «несопоставленные» (после сопоставления в таблице загрузите файл ещё раз).
    /// </summary>
    private void ReadReceipts(SheetGrid g, Section section, string block, string direction, Dictionary<string, string> map, int dateCol, int clientCol, int amountCol,
        int methodCol, int documentCol, CrmReceiptMethod defaultMethod, (string Title, int Col)[] noteCols, int counterpartyCol)
    {
        if (dateCol < 0 || amountCol < 0)
        {
            return;
        }

        var parsed = new List<(int, string, string, ReceiptRow)>();
        foreach (var row in g.DataRows())
        {
            var dateText = g.Cell(row, dateCol);
            var name = g.Cell(row, clientCol);
            var sumText = g.Cell(row, amountCol);
            if (dateText.Length == 0 && sumText.Length == 0)
            {
                continue;
            }

            section.Rows++;
            var sum = Number(sumText);
            if (Date(dateText) is not { } day || sum is not > 0)
            {
                section.Skipped++;
                Errors.Add(new SheetsImportIssue(g.Name, row, $"Оплата ({block}) «{name}»: дата «{dateText}» или сумма «{sumText}» не узнаны — строка пропущена."));
                continue;
            }

            var counterparty = g.Cell(row, counterpartyCol);
            var owner = PayClient(g, row, name, counterparty, map, out var how);
            if (owner is null)
            {
                section.Skipped++;
                Unmatched.Add(new SheetsImportIssue(g.Name, row,
                    $"Оплата {Fmt(sum!.Value)} от {Fmt(day)} ({block}){(counterparty.Length > 0 ? $", в банке «{counterparty}»" : "")}: клиент {(name.Length == 0 || name.StartsWith('⚠') ? "не найден" : $"«{name}» не найден")} — не перенесена. Добавьте сопоставление в таблице (блок «Название в банке → Клиент в CRM») и загрузите файл ещё раз."));
                continue;
            }

            if (how.Length > 0)
            {
                Notes.Add(new SheetsImportIssue(g.Name, row, $"Оплата {Fmt(sum!.Value)} от {Fmt(day)}: клиент «{owner.Name}» найден {how}."));
            }

            var methodText = g.Cell(row, methodCol);
            var noteParts = noteCols.Select(c => (c.Title, (string?)g.Cell(row, c.Col))).ToList();
            var method = Method(methodText) ?? noteParts.Select(p => Method(p.Item2 ?? "")).FirstOrDefault(m => m == CrmReceiptMethod.Card) ?? defaultMethod;
            noteParts.Insert(0, ("Контрагент в банке", counterparty.Length > 0 && TableImport.Norm(counterparty) != TableImport.Norm(owner.Name) ? counterparty : null));
            noteParts.Add(("Клиент в таблице", name.StartsWith('⚠') ? "не найден" : null));
            var data = new ReceiptRow(owner, direction, day, Math.Round(sum!.Value, 2), method, Text(g.Cell(row, documentCol), 100),
                Text(Join("\n", $"Из листа «{g.Name}» ({block}).", Lines([.. noteParts])) ?? "", 2000));
            var key = string.Join('|', block, Invariant(day), TableImport.Norm(name.StartsWith('⚠') ? counterparty : name), Invariant(data.Amount),
                SheetGrid.Hash(noteParts.Select(p => p.Item2).ToArray())[..10]);
            parsed.Add((row, key, ReceiptHash(data), data));
        }

        ReportRepeats(g.Name, parsed, $"Оплата ({block})", "дата, клиент, сумма, назначение");
        var lines = Keyed(parsed);
        var keys = lines.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            UpsertReceipt(g.Name, section, line, keys, natural: true);
        }
    }

    private static string ReceiptHash(ReceiptRow d) =>
        SheetGrid.Hash(d.Client.Id.ToString(), d.Direction, Invariant(d.Date), Invariant(d.Amount), d.Method.ToString(), d.Document, d.Notes);

    private void UpsertReceipt(string sheet, Section section, Line<ReceiptRow> line, HashSet<string> keys, bool natural)
    {
        var d = line.Data;
        var (act, link) = Match(sheet, Entities.Receipt, line, keys);
        Balance(d.Client, d.Direction, 0, d.Amount);
        if (link is not null)
        {
            var receipt = dbReceipts.FirstOrDefault(x => x.Id == link.EntityId);
            if (receipt is null)
            {
                section.Skipped++;
                Balance(d.Client, d.Direction, 0, -d.Amount);
                Notes.Add(new SheetsImportIssue(sheet, line.Row, $"Оплата {Fmt(d.Amount)} от {Fmt(d.Date)} («{d.Client.Name}»), перенесённая раньше, отменена в OneBase — заново не заводится."));
                return;
            }

            takenMoney.Add(receipt.Id);
            if (act == Act.Same)
            {
                section.Same++;
                return;
            }

            if (serviceReceipts.Contains(receipt.Id))
            {
                section.Same++;
                Warnings.Add(new SheetsImportIssue(sheet, line.Row,
                    $"«{d.Client.Name}», {Fmt(d.Date)}: строка изменилась, но это оплата по сервисной заявке — исправьте её в заявке (касса сервиса)."));
                return;
            }

            section.Changed++;
            if (apply)
            {
                var before = Snapshot(receipt);
                FillReceipt(receipt, d, existing: true);
                Change("receipt", receipt.Id, receipt.ClientId, sheet, line.Row, before, Snapshot(receipt));
            }

            Relink(link, line);
            return;
        }

        var existing = natural
            ? dbReceipts.FirstOrDefault(x => !takenMoney.Contains(x.Id) && !linkedIds.Contains(x.Id) && x.ClientId == d.Client.Id && x.Date == d.Date && x.Amount == d.Amount)
            : null;
        if (existing is not null)
        {
            takenMoney.Add(existing.Id);
            section.Matched++;
            Link(sheet, line.Key, line.Row, Entities.Receipt, existing.Id, line.Hash);
            return;
        }

        var created = new CrmReceipt { ClientId = d.Client.Id, CreatedById = ctx.UserId };
        FillReceipt(created, d, existing: false);
        if (apply)
        {
            db.CrmReceipts.Add(created);
        }

        takenMoney.Add(created.Id);
        section.New++;
        Link(sheet, line.Key, line.Row, Entities.Receipt, created.Id, line.Hash);
    }

    private static object Snapshot(CrmReceipt r) => new { r.ClientId, r.DirectionId, r.Date, r.Amount, Method = r.Method.ToString(), r.DocumentNumber, r.Notes };

    private void FillReceipt(CrmReceipt r, ReceiptRow d, bool existing)
    {
        r.ClientId = d.Client.Id;
        r.DirectionId = Dict(CrmDictionaryKind.Direction, d.Direction);
        r.Date = d.Date;
        r.Amount = d.Amount;
        r.Method = d.Method;
        r.DocumentNumber = d.Document;
        r.Notes = d.Notes;
        r.UpdatedAt = existing ? now : null;
    }

    /// <summary>
    /// Производная оплата, основания которой в таблице больше нет (отметку «Оплачено» сняли, пришла оплата из банка, продажу удалили) —
    /// отменяется: иначе она погасила бы чужой долг.
    /// </summary>
    private async Task CancelDerivedAsync(CrmSheetImportLink link, CancellationToken ct)
    {
        var receipt = await db.CrmReceipts.FirstOrDefaultAsync(r => r.Id == link.EntityId, ct);
        derivedSection ??= Open("derived", "Оплаты без строки оплаты (отметка «Оплачено», розница в кассе)", link.Sheet);
        derivedSection.Changed++;
        Notes.Add(new SheetsImportIssue(link.Sheet, link.Row, receipt is null
            ? "Оплата по отметке «Оплачено» / рознице больше не нужна (её основания в таблице нет); в OneBase она уже отменена."
            : $"Оплата {Fmt(receipt.Amount)} от {Fmt(receipt.Date)} по отметке «Оплачено» / рознице отменяется: её основания в таблице больше нет (отметку сняли, оплата пришла строкой или продажа удалена)."));
        if (!apply)
        {
            return;
        }

        if (receipt is not null)
        {
            var before = Snapshot(receipt);
            receipt.CancelledAt = now;
            receipt.CancelledById = ctx.UserId;
            receipt.CancelReason = "Загрузка из таблицы: основания оплаты (отметка «Оплачено», розница) больше нет";
            Change("receipt", receipt.Id, receipt.ClientId, link.Sheet, link.Row, before, new { Cancelled = true }, CrmChanges.Cancel);
        }

        links.Remove((link.Sheet, link.Key));
        db.CrmSheetImportLinks.Remove(link);
    }

    /// <summary>Авансы по направлениям (оплачено больше отгрузок) — в отчёт: в OneBase аванс гасит долги клиента и по другим направлениям.</summary>
    public void ReportAdvances()
    {
        foreach (var ((_, direction), (name, sales, paid)) in balances.Where(b => b.Value.Paid - b.Value.Sales > 0.5m).OrderBy(b => b.Value.Name))
        {
            Warnings.Add(new SheetsImportIssue("", 0,
                $"«{name}», {direction}: оплачено {Fmt(paid)} при отгрузках на {Fmt(sales)} — переплата {Fmt(paid - sales)}. В OneBase это аванс клиента: он гасит и долги клиента по другим направлениям. Если отгрузка не внесена или сумма оплаты ошибочна — исправьте таблицу."));
        }
    }

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}
