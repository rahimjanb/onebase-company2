using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

public sealed partial class CrmService
{
    /// <summary>Отсрочка оплаты отгрузки, если у клиента своя не указана, дней.</summary>
    public const int DefaultTermDays = 30;

    /// <summary>Клиент «спит» или потерян, но купил за последние столько дней — снова действующий.</summary>
    private const int ReviveDays = 90;

    /// <summary>Предел сумм и количеств: столбцы numeric(18, 2/3) — больше не поместится.</summary>
    private const decimal MaxValue = 999_999_999_999m;

    private static readonly CrmRequestStatus[] OpenRequests = [CrmRequestStatus.New, CrmRequestStatus.Quoted, CrmRequestStatus.Ordered];

    // ---------- Расчёты ----------

    /// <summary>Расчёты клиентов clientIds (null — всех): все их отгрузки и оплаты, сколько оплачено по каждой отгрузке.</summary>
    private async Task<CrmLedger> LedgerAsync(IReadOnlyCollection<Guid>? clientIds, CancellationToken ct)
    {
        var sales = db.CrmSales.AsNoTracking();
        var receipts = db.CrmReceipts.AsNoTracking();
        if (clientIds is not null)
        {
            sales = sales.Where(s => clientIds.Contains(s.ClientId));
            receipts = receipts.Where(r => clientIds.Contains(r.ClientId));
        }

        var s = await sales.Select(x => new { x.Id, x.ClientId, x.DirectionId, x.Date, x.DueDate, x.Amount }).ToListAsync(ct);
        var r = await receipts.Select(x => new { x.ClientId, x.DirectionId, x.Date, x.Amount, x.CreatedAt }).ToListAsync(ct);
        return CrmLedger.Build(
            s.Select(x => new CrmLedgerSale(x.Id, x.ClientId, x.DirectionId, x.Date, x.DueDate, x.Amount)),
            r.Select(x => new CrmLedgerReceipt(x.ClientId, x.DirectionId, x.Date, x.Amount, x.CreatedAt)));
    }

    private static CrmAging Aging(IEnumerable<(CrmLedgerSale Sale, decimal Remaining)> open, DateOnly today)
    {
        decimal current = 0, d30 = 0, d60 = 0, d90 = 0, over = 0;
        foreach (var (sale, left) in open)
        {
            switch (today.DayNumber - sale.DueDate.DayNumber)
            {
                case <= 0:
                    current += left;
                    break;
                case <= 30:
                    d30 += left;
                    break;
                case <= 60:
                    d60 += left;
                    break;
                case <= 90:
                    d90 += left;
                    break;
                default:
                    over += left;
                    break;
            }
        }

        return new CrmAging(current, d30, d60, d90, over);
    }

    private static CrmAging Add(CrmAging a, CrmAging b) =>
        new(a.Current + b.Current, a.Days30 + b.Days30, a.Days60 + b.Days60, a.Days90 + b.Days90, a.Over90 + b.Over90);

    private void CheckDate(DateOnly date, DateOnly? current, string what)
    {
        if (date != current && Math.Abs(date.DayNumber - Today.DayNumber) > 366)
        {
            throw new FieldValidationException($"{what} — не дальше года от сегодняшнего дня.");
        }
    }

    private static decimal Positive(decimal? value, string missing, string notPositive, int decimals)
    {
        var number = value ?? throw new FieldValidationException(missing);
        if (number <= 0)
        {
            throw new FieldValidationException(notPositive);
        }

        return number < MaxValue ? Math.Round(number, decimals) : throw new FieldValidationException("Слишком большое число.");
    }

    // ---------- Журнал отгрузок ----------

    public async Task<CrmSaleForm> SaleFormAsync(Guid? clientId, CancellationToken ct)
    {
        var since = Today.AddYears(-2);
        var recent = await db.CrmSales.AsNoTracking().Where(x => x.Date >= since)
            .OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt).Take(5000)
            .Select(x => new { x.ClientId, x.Article, x.Unit, x.Price, x.DirectionId }).ToListAsync(ct);
        // Последняя цена — этого клиента, если он позицию брал, иначе последняя по всем; чаще отгружаемые — первыми.
        var articles = recent.GroupBy(x => x.Article.ToLowerInvariant())
            .Select(g =>
            {
                var last = g.FirstOrDefault(x => x.ClientId == clientId) ?? g.First();
                return (Mine: g.Any(x => x.ClientId == clientId), Item: new CrmSaleArticle(last.Article, last.Unit, last.Price, last.DirectionId, g.Count()));
            })
            .OrderByDescending(x => x.Mine).ThenByDescending(x => x.Item.Count).ThenBy(x => x.Item.Article).Take(300).Select(x => x.Item).ToList();
        var client = clientId is { } id
            ? await db.CrmClients.AsNoTracking().Where(c => c.Id == id).Select(c => new
            {
                c.Id, c.Name, c.PaymentTermDays, Directions = c.Directions.Select(d => d.DirectionId).ToList(),
                Manager = c.Manager == null ? null : new CrmRef(c.Manager.Id, c.Manager.FullName),
            }).FirstOrDefaultAsync(ct)
            : null;
        CrmSaleClient? card = null;
        if (client is not null)
        {
            // Долг и просрочка — тем же расчётом, что «Долги» (DebtsAsync): по журналу, оплаты гасят самые ранние по сроку отгрузки.
            var today = Today;
            var debt = (await LedgerAsync([client.Id], ct)).Debt(client.Id, today);
            card = new CrmSaleClient(client.Id, client.Name, debt.Debt, debt.Overdue, debt.OldestDue is { } due && due < today ? today.DayNumber - due.DayNumber : 0,
                client.PaymentTermDays ?? DefaultTermDays, client.PaymentTermDays is not null, client.Manager);
        }

        return new CrmSaleForm(articles, DefaultTermDays, client?.PaymentTermDays, client?.Directions ?? [], card);
    }

    public async Task<CrmSalePage> SearchSalesAsync(CrmContext ctx, CrmSaleSearch s, CancellationToken ct)
    {
        var q = db.CrmSales.AsNoTracking();
        if (s.ClientId is { } client)
        {
            q = q.Where(x => x.ClientId == client);
        }

        if (s.DirectionId is { } direction)
        {
            q = q.Where(x => x.DirectionId == direction);
        }

        if ((s.Mine ? ctx.UserId : s.ManagerId) is { } manager)
        {
            q = q.Where(x => x.ManagerId == manager || (x.ManagerId == null && x.Client!.ManagerId == manager));
        }

        if (s.From is { } from)
        {
            q = q.Where(x => x.Date >= from);
        }

        if (s.To is { } to)
        {
            q = q.Where(x => x.Date <= to);
        }

        if (!string.IsNullOrWhiteSpace(s.Search))
        {
            var text = s.Search.Trim().ToLower();
            q = q.Where(x => x.Article.ToLower().Contains(text) || x.Client!.Name.ToLower().Contains(text)
                             || (x.DocumentNumber != null && x.DocumentNumber.ToLower().Contains(text)) || (x.Notes != null && x.Notes.ToLower().Contains(text)));
        }

        // Оплачено ли — считается по всем расчётам клиента, поэтому найденные строки отбираются и листаются здесь, а не в базе.
        var found = await q.Select(x => new { x.Id, x.ClientId, x.Date, x.CreatedAt, x.Quantity, x.Amount }).ToListAsync(ct);
        var ledger = await LedgerAsync(found.Select(x => x.ClientId).Distinct().ToList(), ct);
        var today = Today;
        var hits = s.Pay?.Trim().ToLowerInvariant() switch
        {
            null or "" or "all" => found,
            "unpaid" => found.Where(x => ledger.Remaining(x.Id) > 0).ToList(),
            "overdue" => found.Where(x => ledger.IsOverdue(x.Id, today)).ToList(),
            "paid" => found.Where(x => ledger.Remaining(x.Id) <= 0).ToList(),
            _ => throw new FieldValidationException($"Оплата: неизвестное значение «{s.Pay!.Trim()}»."),
        };
        var pageSize = Math.Clamp(s.PageSize, 5, 500);
        var page = Math.Max(s.Page, 1);
        var ids = hits.OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).Select(x => x.Id).ToList();
        var items = await SaleRowsAsync(ctx, db.CrmSales.Where(x => ids.Contains(x.Id)).OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt), ledger, ct);
        return new CrmSalePage(items, hits.Count, page, pageSize, hits.Sum(x => x.Quantity), hits.Sum(x => x.Amount), hits.Sum(x => ledger.Remaining(x.Id)),
            hits.Where(x => ledger.IsOverdue(x.Id, today)).Sum(x => ledger.Remaining(x.Id)));
    }

    private async Task<List<CrmSaleRow>> SaleRowsAsync(CrmContext ctx, IQueryable<CrmSale> q, CrmLedger ledger, CancellationToken ct)
    {
        var rows = await q.AsNoTracking().Select(x => new
        {
            x.Id, x.Date, x.Article, x.Quantity, x.Unit, x.Price, x.Amount, x.DueDate, x.DocumentNumber, x.Notes, x.SaleDocumentId, x.ItemId,
            SaleNumber = x.SaleDocument == null ? null : x.SaleDocument.Number,
            Client = new CrmRef(x.ClientId, x.Client!.Name),
            ClientManagerId = x.Client.ManagerId,
            Direction = x.Direction == null ? null : new CrmRef(x.Direction.Id, x.Direction.Name),
            Manager = x.Manager != null ? new CrmRef(x.Manager.Id, x.Manager.FullName)
                : x.Client.Manager != null ? new CrmRef(x.Client.Manager.Id, x.Client.Manager.FullName) : null,
        }).ToListAsync(ct);
        var today = Today;
        return rows.Select(r => new CrmSaleRow(r.Id, r.Client, r.Direction, r.Date, r.Article, r.Quantity, r.Unit, r.Price, r.Amount, r.DueDate,
            ledger.Paid(r.Id), ledger.Remaining(r.Id), ledger.IsOverdue(r.Id, today), r.DocumentNumber, r.Manager, r.Notes, CanEdit(ctx, r.ClientManagerId),
            r.SaleDocumentId, r.SaleNumber, r.ItemId)).ToList();
    }

    /// <summary>Отгрузка — продажа из одной позиции (CreateSaleDocumentAsync); возвращает id строки журнала.</summary>
    public async Task<Guid> CreateSaleAsync(CrmContext ctx, CrmSaleInput input, CancellationToken ct) =>
        (await CreateSaleDocumentAsync(ctx, OneLine(input), ct)).FirstLineId;

    private static CrmSaleDocumentInput OneLine(CrmSaleInput i) =>
        new(i.ClientId, i.Date, i.DueDate, i.DirectionId, i.ManagerId, i.DocumentNumber, i.Notes,
            [new CrmSaleLineInput(i.ItemId, i.Article, i.Quantity, i.Unit, i.Price, i.Amount)], i.ClientKey, i.Reason);

    /// <summary>
    /// Исправить строку журнала (причина обязательна). Товар и количество не меняются — строка правится на месте, в журнале исправлений —
    /// было и стало. Меняется товар или количество — исправление всей продажи: она отменяется (товар — сторно) и проводится заново с новой
    /// строкой. Возвращает id исправленной строки (при исправлении продажи — новой).
    /// </summary>
    public async Task<Guid> UpdateSaleAsync(CrmContext ctx, Guid id, CrmSaleInput input, CancellationToken ct)
    {
        var found = await db.CrmSales.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new
            {
                x.SaleDocumentId, x.ItemId, x.Quantity, x.LineNo, Lines = x.SaleDocument == null ? 1 : x.SaleDocument.Lines.Count(l => l.CancelledAt == null),
                ServiceTicketId = x.SaleDocument == null ? null : x.SaleDocument.ServiceTicketId,
            })
            .FirstOrDefaultAsync(ct) ?? throw new FieldNotFoundException("Отгрузка не найдена или отменена.");
        await RequireNotServiceSaleAsync(found.ServiceTicketId, ct);
        var quantity = input.Quantity is { } q ? Math.Round(q, 3) : (decimal?)null;
        var restock = input.ItemId != found.ItemId || (found.ItemId is not null && quantity != found.Quantity);
        if (restock && found.SaleDocumentId is { } docId)
        {
            var doc = await stock.RetryAsync(async () =>
            {
                if (await PostedByKeyAsync(input.ClientKey, ct) is { } done)
                {
                    return (done.Id, LineNo: found.LineNo);
                }

                var lines = await db.CrmSales.AsNoTracking().Where(l => l.SaleDocumentId == docId).OrderBy(l => l.LineNo).ToListAsync(ct);
                var replaced = lines.Select(l => l.Id == id
                    ? new CrmSaleLineInput(input.ItemId, input.Article, input.Quantity, input.Unit, input.Price, input.Amount, input.DirectionId, null)
                    : new CrmSaleLineInput(l.ItemId, l.Article, l.Quantity, l.Unit, l.Price, l.Amount, l.DirectionId, l.Notes)).ToList();
                var posted = await CorrectCoreAsync(ctx, docId, OneLine(input) with { Lines = replaced }, ct);
                await db.SaveChangesAsync(ct);
                return (posted.Id, LineNo: lines.FindIndex(l => l.Id == id) + 1);
            });
            return await db.CrmSales.AsNoTracking().Where(l => l.SaleDocumentId == doc.Id && l.LineNo == doc.LineNo).Select(l => l.Id).FirstAsync(ct);
        }

        if (restock)
        {
            throw new FieldValidationException("Товар со склада выбирают в новой продаже: отмените эту отгрузку и проведите продажу заново.");
        }

        var sale = await db.CrmSales.Include(x => x.Client).Include(x => x.SaleDocument).FirstAsync(x => x.Id == id, ct);
        RequireEdit(ctx, sale.Client!.ManagerId, "Клиента");
        var reason = Reason(input.Reason, "исправления");
        var before = Snapshot(sale, sale.Client.Name);
        var (clientBefore, dateBefore, article, unit) = (sale.ClientId, sale.Date, sale.Article, sale.Unit);
        await ApplySaleAsync(ctx, sale, input, false, ct);
        if (sale.ItemId is not null)
        {
            (sale.Article, sale.Unit) = (article, unit); // позиция и единица товара склада — из карточки
        }

        if (sale.SaleDocument is { } header && (sale.ClientId != clientBefore || sale.Date != dateBefore))
        {
            if (found.Lines > 1)
            {
                throw new FieldValidationException($"В продаже {header.Number} несколько позиций — клиента и дату меняют исправлением всей продажи.");
            }

            (header.ClientId, header.Date, header.UpdatedAt) = (sale.ClientId, sale.Date, clock.GetUtcNow());
        }

        var client = sale.ClientId == clientBefore ? sale.Client.Name : await db.CrmClients.Where(c => c.Id == sale.ClientId).Select(c => c.Name).FirstAsync(ct);
        var after = Snapshot(sale, client);
        if (JsonSerializer.Serialize(before, ChangeJson) == JsonSerializer.Serialize(after, ChangeJson))
        {
            return sale.Id;
        }

        sale.UpdatedAt = clock.GetUtcNow();
        Change(ctx, CrmChanges.Sale, sale.SaleDocumentId ?? sale.Id, CrmChanges.Update, clientBefore, reason, before, after);
        Audit(ctx, "crm.sale.update", "crm.client", sale.ClientId, new { Sale = sale.Id, sale.Date, sale.Article, sale.Quantity, sale.Amount, reason });
        await db.SaveChangesAsync(ct);
        return sale.Id;
    }

    /// <summary>
    /// Отменить отгрузку (причина обязательна): отменяется вся её продажа, товар возвращается на склад сторно. Строка, записанная до
    /// документов продаж, склад не трогала — отменяется одна. Повторная отмена ничего не делает.
    /// </summary>
    public async Task CancelSaleAsync(CrmContext ctx, Guid id, CrmCancelInput input, CancellationToken ct)
    {
        var docId = await db.CrmSales.AsNoTracking().IgnoreQueryFilters().Where(x => x.Id == id).Select(x => new { x.SaleDocumentId }).FirstOrDefaultAsync(ct)
                    ?? throw new FieldNotFoundException("Отгрузка не найдена.");
        if (docId.SaleDocumentId is { } doc)
        {
            await CancelSaleDocumentAsync(ctx, doc, input, ct);
            return;
        }

        var sale = await db.CrmSales.IgnoreQueryFilters().Include(x => x.Client).FirstAsync(x => x.Id == id, ct);
        RequireEdit(ctx, sale.Client!.ManagerId, "Клиента");
        if (sale.CancelledAt is not null)
        {
            return;
        }

        var reason = Reason(input.Reason, "отмены");
        Change(ctx, CrmChanges.Sale, sale.Id, CrmChanges.Cancel, sale.ClientId, reason, Snapshot(sale, sale.Client.Name), null);
        sale.CancelledAt = clock.GetUtcNow();
        Audit(ctx, "crm.sale.cancel", "crm.client", sale.ClientId, new { Sale = sale.Id, sale.Date, sale.Article, sale.Quantity, sale.Amount, reason });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Правка строки на месте (товар и количество не меняются): клиент, дата, позиция, цена, сумма, срок оплаты, продавец, направление,
    /// документ, примечание. Сумма — указанная или количество × цена; срок оплаты — указанный или дата + отсрочка клиента. Клиент становится
    /// действующим, направление отгрузки — его направлением.
    /// </summary>
    private async Task ApplySaleAsync(CrmContext ctx, CrmSale sale, CrmSaleInput input, bool creating, CancellationToken ct)
    {
        var clientId = input.ClientId ?? throw new FieldValidationException("Выберите клиента.");
        var client = await db.CrmClients.Include(c => c.Directions).FirstOrDefaultAsync(c => c.Id == clientId, ct) ?? throw new FieldValidationException("Клиент не найден.");
        RequireEdit(ctx, client.ManagerId, "Клиента");
        var date = input.Date ?? throw new FieldValidationException("Укажите дату отгрузки.");
        CheckDate(date, creating ? null : sale.Date, "Дата отгрузки");
        var article = Required(input.Article ?? (sale.ItemId is null ? null : sale.Article), 200, "Позиция");
        var quantity = Positive(input.Quantity, "Укажите количество.", "Количество должно быть больше нуля.", 3);
        if (input.Price is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Цена указана неверно.");
        }

        var price = input.Price is { } p ? Math.Round(p, 2) : (decimal?)null;
        var amount = Positive(input.Amount ?? (price is { } x ? quantity * x : null), "Укажите цену или сумму.", "Сумма отгрузки должна быть больше нуля.", 2);
        var due = DueDate(input.DueDate, date, client.PaymentTermDays);
        var direction = await DictionaryAsync(input.DirectionId, CrmDictionaryKind.Direction, "Направление", creating ? null : sale.DirectionId, ct);
        var manager = await SaleManagerAsync(ctx, client.ManagerId, input.ManagerId, creating ? null : sale.ManagerId, ct);
        var (unit, document, notes) = (Text(input.Unit, 16, "Единица"), Text(input.DocumentNumber, 100, "Номер документа"), Text(input.Notes, 2000, "Примечание"));

        (sale.ClientId, sale.DirectionId, sale.Date, sale.Article, sale.Quantity, sale.Unit, sale.Price, sale.Amount) =
            (clientId, direction, date, article, quantity, unit, price, amount);
        (sale.DueDate, sale.DocumentNumber, sale.ManagerId, sale.Notes) = (due, document, manager, notes);
        TouchClient(client, date, [direction]);
    }

    // ---------- Оплаты ----------

    public async Task<CrmReceiptPage> SearchReceiptsAsync(CrmContext ctx, CrmReceiptSearch s, CancellationToken ct)
    {
        var q = db.CrmReceipts.AsNoTracking();
        if (s.ClientId is { } client)
        {
            q = q.Where(x => x.ClientId == client);
        }

        if (s.DirectionId is { } direction)
        {
            q = q.Where(x => x.DirectionId == direction);
        }

        if ((s.Mine ? ctx.UserId : s.ManagerId) is { } manager)
        {
            q = q.Where(x => x.Client!.ManagerId == manager);
        }

        if (Parse<CrmReceiptMethod>(s.Method, "Способ оплаты") is { } method)
        {
            q = q.Where(x => x.Method == method);
        }

        if (s.From is { } from)
        {
            q = q.Where(x => x.Date >= from);
        }

        if (s.To is { } to)
        {
            q = q.Where(x => x.Date <= to);
        }

        if (!string.IsNullOrWhiteSpace(s.Search))
        {
            var text = s.Search.Trim().ToLower();
            q = q.Where(x => x.Client!.Name.ToLower().Contains(text) || (x.DocumentNumber != null && x.DocumentNumber.ToLower().Contains(text))
                             || (x.Notes != null && x.Notes.ToLower().Contains(text)));
        }

        var total = await q.CountAsync(ct);
        var amount = await q.SumAsync(x => (decimal?)x.Amount, ct) ?? 0;
        var pageSize = Math.Clamp(s.PageSize, 5, 500);
        var page = Math.Max(s.Page, 1);
        var items = await ReceiptRowsAsync(ctx, q.OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize), ct);
        return new CrmReceiptPage(items, total, page, pageSize, amount);
    }

    private async Task<List<CrmReceiptRow>> ReceiptRowsAsync(CrmContext ctx, IQueryable<CrmReceipt> q, CancellationToken ct)
    {
        var rows = await q.AsNoTracking().Select(x => new
        {
            x.Id, x.Date, x.Amount, x.Method, x.DocumentNumber, x.Notes,
            Client = new CrmRef(x.ClientId, x.Client!.Name),
            ClientManagerId = x.Client.ManagerId,
            Direction = x.Direction == null ? null : new CrmRef(x.Direction.Id, x.Direction.Name),
        }).ToListAsync(ct);
        return rows.Select(r => new CrmReceiptRow(r.Id, r.Client, r.Direction, r.Date, r.Amount, r.Method.ToString(), r.DocumentNumber, r.Notes, CanEdit(ctx, r.ClientManagerId)))
            .ToList();
    }

    /// <summary>Записать оплату. Повтор с тем же ключом формы возвращает уже записанную.</summary>
    public Task<Guid> CreateReceiptAsync(CrmContext ctx, CrmReceiptInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        if (input.ClientKey is { } key && await db.CrmReceipts.AsNoTracking().IgnoreQueryFilters().Where(r => r.ClientKey == key).Select(r => (Guid?)r.Id)
                .FirstOrDefaultAsync(ct) is { } done)
        {
            return done;
        }

        var receipt = new CrmReceipt { CreatedById = ctx.UserId, ClientKey = input.ClientKey };
        await ApplyReceiptAsync(ctx, receipt, input, true, ct);
        db.CrmReceipts.Add(receipt);
        Audit(ctx, "crm.receipt.create", "crm.client", receipt.ClientId, new { Receipt = receipt.Id, receipt.Date, receipt.Amount, Method = receipt.Method.ToString() });
        await db.SaveChangesAsync(ct);
        return receipt.Id;
    });

    /// <summary>Исправить оплату (причина обязательна): в журнале исправлений — было и стало; без изменений ничего не пишется.</summary>
    public async Task UpdateReceiptAsync(CrmContext ctx, Guid id, CrmReceiptInput input, CancellationToken ct)
    {
        var receipt = await db.CrmReceipts.Include(x => x.Client).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Оплата не найдена или отменена.");
        RequireEdit(ctx, receipt.Client!.ManagerId, "Клиента");
        await RequireNotServiceReceiptAsync(receipt, ct);
        var reason = Reason(input.Reason, "исправления");
        var (before, clientBefore) = (Snapshot(receipt, receipt.Client.Name), receipt.ClientId);
        await ApplyReceiptAsync(ctx, receipt, input, false, ct);
        var client = receipt.ClientId == clientBefore ? receipt.Client.Name : await db.CrmClients.Where(c => c.Id == receipt.ClientId).Select(c => c.Name).FirstAsync(ct);
        var after = Snapshot(receipt, client);
        if (JsonSerializer.Serialize(before, ChangeJson) == JsonSerializer.Serialize(after, ChangeJson))
        {
            return;
        }

        receipt.UpdatedAt = clock.GetUtcNow();
        Change(ctx, CrmChanges.Receipt, receipt.Id, CrmChanges.Update, clientBefore, reason, before, after);
        Audit(ctx, "crm.receipt.update", "crm.client", receipt.ClientId, new { Receipt = receipt.Id, receipt.Date, receipt.Amount, Method = receipt.Method.ToString(), reason });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Отменить оплату (не удаляется): причина обязательна, кто и когда; долг пересчитывается. Повторная отмена ничего не делает.</summary>
    public async Task CancelReceiptAsync(CrmContext ctx, Guid id, CrmCancelInput input, CancellationToken ct)
    {
        var receipt = await db.CrmReceipts.IgnoreQueryFilters().Include(x => x.Client).FirstOrDefaultAsync(x => x.Id == id, ct)
                      ?? throw new FieldNotFoundException("Оплата не найдена.");
        RequireEdit(ctx, receipt.Client!.ManagerId, "Клиента");
        if (receipt.CancelledAt is not null)
        {
            return;
        }

        await RequireNotServiceReceiptAsync(receipt, ct);

        var reason = Reason(input.Reason, "отмены");
        Change(ctx, CrmChanges.Receipt, receipt.Id, CrmChanges.Cancel, receipt.ClientId, reason, Snapshot(receipt, receipt.Client.Name), null);
        (receipt.CancelledAt, receipt.CancelledById, receipt.CancelReason, receipt.UpdatedAt) = (clock.GetUtcNow(), ctx.UserId, reason, clock.GetUtcNow());
        Audit(ctx, "crm.receipt.cancel", "crm.client", receipt.ClientId, new { Receipt = receipt.Id, receipt.Date, receipt.Amount, Method = receipt.Method.ToString(), reason });
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyReceiptAsync(CrmContext ctx, CrmReceipt receipt, CrmReceiptInput input, bool creating, CancellationToken ct)
    {
        var clientId = input.ClientId ?? throw new FieldValidationException("Выберите клиента.");
        var client = await db.CrmClients.AsNoTracking().Where(c => c.Id == clientId).Select(c => new { c.ManagerId }).FirstOrDefaultAsync(ct)
                     ?? throw new FieldValidationException("Клиент не найден.");
        RequireEdit(ctx, client.ManagerId, "Клиента");
        var date = input.Date ?? throw new FieldValidationException("Укажите дату оплаты.");
        CheckDate(date, creating ? null : receipt.Date, "Дата оплаты");
        var amount = Positive(input.Amount, "Укажите сумму оплаты.", "Сумма оплаты должна быть больше нуля.", 2);
        var method = Parse<CrmReceiptMethod>(input.Method, "Способ оплаты") ?? receipt.Method;
        var direction = await DictionaryAsync(input.DirectionId, CrmDictionaryKind.Direction, "Направление", creating ? null : receipt.DirectionId, ct);
        var (document, notes) = (Text(input.DocumentNumber, 100, "Номер документа"), Text(input.Notes, 2000, "Примечание"));
        (receipt.ClientId, receipt.DirectionId, receipt.Date, receipt.Amount, receipt.Method, receipt.DocumentNumber, receipt.Notes) =
            (clientId, direction, date, amount, method, document, notes);
    }

    // ---------- Долги клиентов ----------

    /// <summary>
    /// Долги клиентов на сегодня по журналу: долг, просрочено (срок оплаты прошёл), аванс, по срокам просрочки; последняя отгрузка и оплата,
    /// продажи за 12 месяцев. Показываются клиенты с долгом или авансом (OverdueOnly — только с просрочкой).
    /// </summary>
    public async Task<CrmDebtReport> DebtsAsync(CrmContext ctx, CrmDebtSearch s, CancellationToken ct)
    {
        var today = Today;
        var q = db.CrmClients.AsNoTracking().Where(c => db.CrmSales.Any(x => x.ClientId == c.Id) || db.CrmReceipts.Any(x => x.ClientId == c.Id));
        if ((s.Mine ? ctx.UserId : s.ManagerId) is { } manager)
        {
            q = q.Where(c => c.ManagerId == manager);
        }

        if (!string.IsNullOrWhiteSpace(s.Search))
        {
            var text = s.Search.Trim().ToLower();
            q = q.Where(c => c.Name.ToLower().Contains(text) || (c.LegalName != null && c.LegalName.ToLower().Contains(text)) || (c.Inn != null && c.Inn.Contains(text)));
        }

        var clients = await q.Select(c => new { c.Id, c.Name, c.PaymentTermDays, Manager = c.Manager == null ? null : new CrmRef(c.Manager.Id, c.Manager.FullName) })
            .ToListAsync(ct);
        var ids = clients.Select(c => c.Id).ToList();
        var ledger = await LedgerAsync(ids, ct);
        var yearAgo = today.AddYears(-1);
        var sales = db.CrmSales.Where(x => ids.Contains(x.ClientId));
        if (s.DirectionId is { } direction)
        {
            sales = sales.Where(x => x.DirectionId == direction);
        }

        var stats = await sales.GroupBy(x => x.ClientId)
            .Select(g => new { g.Key, Last = g.Max(x => x.Date), Year = g.Sum(x => x.Date > yearAgo ? x.Amount : 0) })
            .ToDictionaryAsync(x => x.Key, ct);
        var paidOn = await db.CrmReceipts.Where(x => ids.Contains(x.ClientId) && x.Amount > 0).GroupBy(x => x.ClientId)
            .Select(g => new { g.Key, Last = g.Max(x => x.Date) })
            .ToDictionaryAsync(x => x.Key, x => x.Last, ct);

        var rows = clients.Select(c =>
            {
                var debt = ledger.Debt(c.Id, today, s.DirectionId);
                var stat = stats.GetValueOrDefault(c.Id);
                return new CrmDebtRow(new CrmRef(c.Id, c.Name), c.Manager, c.PaymentTermDays ?? DefaultTermDays, debt.Debt, debt.Overdue, debt.Advance, debt.OldestDue,
                    debt.OldestDue is { } due && due < today ? today.DayNumber - due.DayNumber : 0, Aging(ledger.Open(c.Id, s.DirectionId), today),
                    stat?.Last, stat?.Year ?? 0, paidOn.TryGetValue(c.Id, out var paid) ? paid : null);
            })
            .Where(r => s.OverdueOnly ? r.Overdue > 0 : r.Debt > 0 || r.Advance > 0)
            .ToList();
        rows = (s.Sort?.Trim().ToLowerInvariant(), s.Desc) switch
        {
            ("overdue", true) => rows.OrderByDescending(r => r.Overdue).ThenByDescending(r => r.Debt).ToList(),
            ("overdue", false) => rows.OrderBy(r => r.Overdue).ThenBy(r => r.Debt).ToList(),
            ("days", true) => rows.OrderByDescending(r => r.DaysOverdue).ThenByDescending(r => r.Overdue).ToList(),
            ("days", false) => rows.OrderBy(r => r.DaysOverdue).ThenBy(r => r.Overdue).ToList(),
            ("sales", true) => rows.OrderByDescending(r => r.Sales12m).ToList(),
            ("sales", false) => rows.OrderBy(r => r.Sales12m).ToList(),
            ("lastsale", true) => rows.OrderByDescending(r => r.LastSale).ToList(),
            ("lastsale", false) => rows.OrderBy(r => r.LastSale).ToList(),
            ("client", true) => rows.OrderByDescending(r => r.Client.Name).ToList(),
            ("client", false) => rows.OrderBy(r => r.Client.Name).ToList(),
            (_, false) => rows.OrderBy(r => r.Debt - r.Advance).ThenBy(r => r.Client.Name).ToList(),
            _ => rows.OrderByDescending(r => r.Debt).ThenBy(r => r.Advance).ThenBy(r => r.Client.Name).ToList(),
        };
        var aging = rows.Aggregate(new CrmAging(0, 0, 0, 0, 0), (sum, r) => Add(sum, r.Aging));
        return new CrmDebtReport(today, rows, rows.Sum(r => r.Debt), rows.Sum(r => r.Overdue), rows.Sum(r => r.Advance), aging);
    }

    /// <summary>Дебиторка для сводки CRM: итоги и десять крупнейших должников — всех и с просрочкой.</summary>
    private async Task<CrmReceivables> ReceivablesAsync(CrmContext ctx, CancellationToken ct)
    {
        var report = await DebtsAsync(ctx, new CrmDebtSearch(), ct);
        var debtors = report.Rows.Where(r => r.Debt > 0).ToList();
        var overdue = debtors.Where(r => r.Overdue > 0).ToList();
        return new CrmReceivables(report.Debt, report.Overdue, report.Advance, debtors.Count, debtors.Take(10).ToList(), overdue.Count, overdue.Take(10).ToList());
    }

    /// <summary>Продажи клиента для карточки: последние 100 отгрузок, 50 оплат и 50 запросов, долг и продажи за 12 месяцев.</summary>
    private async Task<CrmClientSales> ClientSalesAsync(CrmContext ctx, Guid clientId, int? termDays, CancellationToken ct)
    {
        var today = Today;
        var ledger = await LedgerAsync([clientId], ct);
        var debt = ledger.Debt(clientId, today);
        var yearAgo = today.AddYears(-1);
        var sales12m = await db.CrmSales.Where(x => x.ClientId == clientId && x.Date > yearAgo).SumAsync(x => (decimal?)x.Amount, ct) ?? 0;
        var lastSale = await db.CrmSales.Where(x => x.ClientId == clientId).MaxAsync(x => (DateOnly?)x.Date, ct);
        var sales = await SaleRowsAsync(ctx, db.CrmSales.Where(x => x.ClientId == clientId).OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt).Take(100),
            ledger, ct);
        var receipts = await ReceiptRowsAsync(ctx, db.CrmReceipts.Where(x => x.ClientId == clientId).OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt).Take(50), ct);
        var requests = await RequestRowsAsync(ctx, db.CrmRequests.Where(x => x.ClientId == clientId).OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt).Take(50), ct);
        return new CrmClientSales(termDays ?? DefaultTermDays, sales12m, lastSale, debt.Debt, debt.Overdue, debt.Advance, sales, receipts, requests);
    }

    // ---------- Сводка продаж ----------

    /// <summary>
    /// Сводка продаж за период (по умолчанию — с начала года по сегодня): продано; поступило денег от клиентов за период (возврат товара —
    /// не деньги); сколько из продаж периода ещё не оплачено и процент оплаты; весь долг и просрочка на сегодня; по направлениям, месяцам,
    /// позициям и клиентам.
    /// </summary>
    public async Task<CrmSalesOverview> SalesOverviewAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var today = Today;
        var (f, t) = (from ?? new DateOnly(today.Year, 1, 1), to ?? today);
        if (t < f)
        {
            throw new FieldValidationException("Конец периода раньше начала.");
        }

        if (t.DayNumber - f.DayNumber > 3660)
        {
            throw new FieldValidationException("Период — не больше 10 лет.");
        }

        var sales = await db.CrmSales.AsNoTracking().Where(x => x.Date >= f && x.Date <= t)
            .Select(x => new { x.Id, x.ClientId, Client = x.Client!.Name, x.DirectionId, x.Date, x.Article, x.Quantity, x.Amount }).ToListAsync(ct);
        var received = await db.CrmReceipts.AsNoTracking().Where(x => x.Date >= f && x.Date <= t && x.Method != CrmReceiptMethod.Return)
            .Select(x => new { x.Date, x.Amount }).ToListAsync(ct);
        var ledger = await LedgerAsync(null, ct);
        var directions = await db.CrmDictionary.AsNoTracking().Where(x => x.Kind == CrmDictionaryKind.Direction).OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
            .Select(x => new CrmRef(x.Id, x.Name)).ToListAsync(ct);
        var order = directions.Select((d, i) => (d.Id, i)).ToDictionary(x => x.Id, x => x.i);

        var total = sales.Sum(x => x.Amount);
        var periodDebt = sales.Sum(x => ledger.Remaining(x.Id));
        var open = ledger.Open().ToList();
        static decimal? Percent(decimal part, decimal whole) => whole > 0 ? Math.Round(part / whole * 100, 1) : null;

        var byDirection = sales.GroupBy(x => x.DirectionId)
            .OrderBy(g => g.Key is { } id && order.TryGetValue(id, out var i) ? i : int.MaxValue)
            .Select(g =>
            {
                var (amount, debt) = (g.Sum(x => x.Amount), g.Sum(x => ledger.Remaining(x.Id)));
                return new CrmDirectionSales(g.Key is { } id ? directions.FirstOrDefault(d => d.Id == id) : null, amount, Percent(amount, total) ?? 0, g.Sum(x => x.Quantity),
                    amount - debt, debt, Percent(amount - debt, amount));
            }).ToList();

        var months = new List<CrmSalesMonth>();
        for (var month = new DateOnly(f.Year, f.Month, 1); month <= t; month = month.AddMonths(1))
        {
            var end = month.AddMonths(1);
            var inMonth = sales.Where(x => x.Date >= month && x.Date < end).ToList();
            months.Add(new CrmSalesMonth(month,
                inMonth.GroupBy(x => x.DirectionId).Select(g => new CrmDirectionAmount(g.Key, g.Sum(x => x.Amount))).ToList(),
                inMonth.Sum(x => x.Amount),
                received.Where(x => x.Date >= month && x.Date < end).Sum(x => x.Amount),
                inMonth.Sum(x => ledger.Remaining(x.Id))));
        }

        var articles = sales.GroupBy(x => x.Article.Trim().ToLowerInvariant())
            .Select(g => new CrmSalesTop(null, g.First().Article, g.Sum(x => x.Quantity), g.Sum(x => x.Amount), g.Sum(x => ledger.Remaining(x.Id))))
            .OrderByDescending(x => x.Amount).Take(20).ToList();
        var clients = sales.GroupBy(x => x.ClientId)
            .Select(g => new CrmSalesTop(g.Key, g.First().Client, g.Sum(x => x.Quantity), g.Sum(x => x.Amount), g.Sum(x => ledger.Remaining(x.Id))))
            .OrderByDescending(x => x.Amount).Take(20).ToList();

        return new CrmSalesOverview(f, t, total, received.Sum(x => x.Amount), periodDebt, open.Sum(x => x.Remaining),
            open.Where(x => x.Sale.DueDate < today).Sum(x => x.Remaining), Percent(total - periodDebt, total), byDirection, months, articles, clients);
    }

    // ---------- Запросы на расходники ----------

    public async Task<PageResult<CrmRequestRow>> SearchRequestsAsync(CrmContext ctx, CrmRequestSearch s, CancellationToken ct)
    {
        var q = db.CrmRequests.AsNoTracking();
        var open = OpenRequests;
        q = s.Status?.Trim().ToLowerInvariant() switch
        {
            null or "" or "open" => q.Where(x => open.Contains(x.Status)),
            "closed" => q.Where(x => !open.Contains(x.Status)),
            "all" => q,
            _ => Parse<CrmRequestStatus>(s.Status, "Статус") is { } status ? q.Where(x => x.Status == status) : q,
        };
        if (s.ClientId is { } client)
        {
            q = q.Where(x => x.ClientId == client);
        }

        if (s.ManufacturerId is { } manufacturer)
        {
            q = q.Where(x => x.ManufacturerId == manufacturer);
        }

        if ((s.Mine ? ctx.UserId : s.ManagerId) is { } manager)
        {
            q = q.Where(x => x.ManagerId == manager);
        }

        if (!string.IsNullOrWhiteSpace(s.Search))
        {
            var text = s.Search.Trim().ToLower();
            q = q.Where(x => x.Text.ToLower().Contains(text) || x.Client!.Name.ToLower().Contains(text) || (x.Product != null && x.Product.ToLower().Contains(text))
                             || (x.Comment != null && x.Comment.ToLower().Contains(text)));
        }

        var total = await q.CountAsync(ct);
        var pageSize = Math.Clamp(s.PageSize, 5, 500);
        var page = Math.Max(s.Page, 1);
        var items = await RequestRowsAsync(ctx, q.OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize), ct);
        return new PageResult<CrmRequestRow>(items, total, page, pageSize);
    }

    private async Task<List<CrmRequestRow>> RequestRowsAsync(CrmContext ctx, IQueryable<CrmRequest> q, CancellationToken ct)
    {
        var rows = await q.AsNoTracking().Select(x => new
        {
            x.Id, x.Date, x.Product, x.Text, x.Quantity, x.Price, x.Currency, x.NeededBy, x.Status, x.ClosedOn, x.ManagerId, x.Comment,
            Client = new CrmRef(x.ClientId, x.Client!.Name),
            Manufacturer = x.Manufacturer == null ? null : new CrmRef(x.Manufacturer.Id, x.Manufacturer.Name),
            Manager = x.Manager == null ? null : new CrmRef(x.Manager.Id, x.Manager.FullName),
        }).ToListAsync(ct);
        var today = Today;
        return rows.Select(r => new CrmRequestRow(r.Id, r.Client, r.Date, r.Manufacturer, r.Product, r.Text, r.Quantity, r.Price, r.Currency, r.NeededBy,
            r.Status.ToString(), r.ClosedOn, r.Manager, r.Comment, OpenRequests.Contains(r.Status) && r.NeededBy < today, CanEdit(ctx, r.ManagerId))).ToList();
    }

    public async Task<Guid> CreateRequestAsync(CrmContext ctx, CrmRequestInput input, CancellationToken ct)
    {
        var request = new CrmRequest { Text = "", CreatedById = ctx.UserId };
        await ApplyRequestAsync(ctx, request, input, true, ct);
        db.CrmRequests.Add(request);
        Audit(ctx, "crm.request.create", "crm.client", request.ClientId, new { Request = request.Id, request.Text, Status = request.Status.ToString() });
        await db.SaveChangesAsync(ct);
        return request.Id;
    }

    public async Task UpdateRequestAsync(CrmContext ctx, Guid id, CrmRequestInput input, CancellationToken ct)
    {
        var request = await db.CrmRequests.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Запрос не найден.");
        RequireEdit(ctx, request.ManagerId, "Запрос");
        await ApplyRequestAsync(ctx, request, input, false, ct);
        request.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.request.update", "crm.client", request.ClientId, new { Request = request.Id, request.Text, Status = request.Status.ToString() });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Смена статуса запроса из списка; комментарий, если указан, заменяет прежний.</summary>
    public async Task SetRequestStatusAsync(CrmContext ctx, Guid id, CrmRequestStatusInput input, CancellationToken ct)
    {
        var request = await db.CrmRequests.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Запрос не найден.");
        RequireEdit(ctx, request.ManagerId, "Запрос");
        var status = Parse<CrmRequestStatus>(input.Status, "Статус") ?? throw new FieldValidationException("Укажите статус.");
        var before = request.Status;
        request.Comment = Text(input.Comment, 2000, "Комментарий") ?? request.Comment;
        SetStatus(request, status);
        request.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.request.status", "crm.client", request.ClientId, new { Request = request.Id, From = before.ToString(), To = status.ToString() });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteRequestAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var request = await db.CrmRequests.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Запрос не найден.");
        RequireEdit(ctx, request.ManagerId, "Запрос");
        db.CrmRequests.Remove(request);
        Audit(ctx, "crm.request.delete", "crm.client", request.ClientId, new { Request = request.Id, request.Text });
        await db.SaveChangesAsync(ct);
    }

    private void SetStatus(CrmRequest request, CrmRequestStatus status)
    {
        request.Status = status;
        request.ClosedOn = OpenRequests.Contains(status) ? null : request.ClosedOn ?? Today;
    }

    private async Task ApplyRequestAsync(CrmContext ctx, CrmRequest request, CrmRequestInput input, bool creating, CancellationToken ct)
    {
        var clientId = input.ClientId ?? throw new FieldValidationException("Выберите клиента.");
        if (clientId != request.ClientId && !await db.CrmClients.AnyAsync(c => c.Id == clientId, ct))
        {
            throw new FieldValidationException("Клиент не найден.");
        }

        var date = input.Date ?? (creating ? Today : request.Date);
        CheckDate(date, creating ? null : request.Date, "Дата запроса");
        var text = Required(input.Text, 1000, "Что нужно");
        if (input.Quantity is <= 0 or >= MaxValue)
        {
            throw new FieldValidationException("Количество должно быть больше нуля.");
        }

        if (input.Price is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Цена указана неверно.");
        }

        var currency = input.Currency?.Trim().ToUpperInvariant() ?? request.Currency;
        if (!Currencies.Contains(currency))
        {
            throw new FieldValidationException($"Валюта — одна из: {string.Join(", ", Currencies)}.");
        }

        if (input.NeededBy is { } needed && needed != request.NeededBy && needed < date)
        {
            throw new FieldValidationException("Срок не может быть раньше даты запроса.");
        }

        var status = Parse<CrmRequestStatus>(input.Status, "Статус") ?? request.Status;
        var manufacturer = await DictionaryAsync(input.ManufacturerId, CrmDictionaryKind.Manufacturer, "Производитель", creating ? null : request.ManufacturerId, ct);
        var manager = await ManagerAsync(ctx, input.ManagerId, creating ? null : request.ManagerId, creating, ct);
        var (product, comment) = (Text(input.Product, 100, "Тип"), Text(input.Comment, 2000, "Комментарий"));

        (request.ClientId, request.Date, request.ManufacturerId, request.Product, request.Text) = (clientId, date, manufacturer, product, text);
        (request.Quantity, request.Price, request.Currency, request.NeededBy, request.ManagerId, request.Comment) =
            (input.Quantity is { } q ? Math.Round(q, 3) : null, input.Price is { } p ? Math.Round(p, 2) : null, currency, input.NeededBy, manager, comment);
        SetStatus(request, status);
    }
}
