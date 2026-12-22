using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Procurement;
using OneBase.Domain.Work;

namespace OneBase.Application.Procurement;

/// <summary>Позиция заявки снабжения из сервисной заявки: карточка склада, сколько нужно, ориентир цены (себестоимость), комментарий.</summary>
public sealed record ServiceSupplyLine(Guid ItemId, decimal Quantity, decimal? EstimatedPrice, string? Comment);

/// <summary>
/// Заявка снабжения по сервисной заявке: кто отправляет, номер сервисной заявки, клиент, срочность, к какому сроку, ключ повтора формы,
/// позиции; QuoteFirst — платная заявка до согласования КП: снабжению нужна цена поставщика для КП, заказ — после согласования и оплаты.
/// </summary>
public sealed record ServiceSupplyRequest(Guid ActorId, Guid TicketId, int TicketNumber, string ClientName, ProcurementPriority Priority, DateOnly? DesiredDate,
    Guid? ClientKey, IReadOnlyList<ServiceSupplyLine> Lines, bool QuoteFirst = false, Guid? ClientId = null, Guid? EquipmentId = null, bool Warranty = false);

/// <summary>
/// Процесс для заявки снабжения из сервиса (тип из «Настройки → Закупки → Типы»): запустить процесс типа по новой заявке (ещё не
/// сохранённой — в той же записи) и закрыть процесс, когда сервис снял все позиции.
/// </summary>
public interface IServiceSupplyProcess
{
    Task StartAsync(ProcurementRequest request, Guid actorId, CancellationToken ct);

    Task CloseAsync(IReadOnlyCollection<Guid> requestIds, Guid actorId, string reason, CancellationToken ct);
}

/// <summary>Строка выдачи по сервисной заявке: позиция заявки снабжения, сколько, себестоимость единицы, как назвать в журнале.</summary>
public sealed record ServiceIssueLine(Guid RequestItemId, decimal Quantity, decimal? UnitCost, string Label);

/// <summary>
/// Запчасти сервисных заявок через снабжение и склад: заявка снабжения типа «Сервис» (без маршрута согласования — сразу «утверждена» и
/// передана в снабжение, часть со склада резервируется), выдача по сервисной заявке из её резерва (гарантийная выдача WR- или отгрузка по
/// продаже) и снятие ненужных позиций (резерв возвращается в доступное, невыданное не закупается). Всё — без сохранения: сохраняет
/// вызывающий сервис одной записью вместе с заявкой сервиса.
/// </summary>
public sealed partial class ProcurementRequestService
{
    /// <summary>Номера заявок снабжения по сервисной заявке, уже созданных этим ключом формы (повтор нажатия).</summary>
    public async Task<bool> ServiceRequestExistsAsync(Guid actorId, Guid clientKey, CancellationToken ct) =>
        await db.ProcurementRequests.AsNoTracking().AnyAsync(r => r.InitiatorId == actorId && r.ClientKey == clientKey, ct);

    /// <summary>
    /// Заявка снабжения по сервисной заявке. Со склада берётся столько, сколько доступно (на складе − резерв − непригодные партии), — это
    /// резервируется под заявку; остальное — к закупке, снабжению уходит уведомление. Отдел — отдел отправителя, без отдела — «Сервис».
    /// </summary>
    public async Task<(ProcurementRequest Request, IReadOnlyList<ProcurementRequestItem> Items)> CreateServiceRequestAsync(ServiceSupplyRequest input, CancellationToken ct)
    {
        if (input.Lines.Count == 0)
        {
            throw new FieldValidationException("Нет запчастей для передачи на склад и в снабжение.");
        }

        var actor = await db.Users.AsNoTracking().Where(u => u.Id == input.ActorId).Select(u => new { u.DepartmentId, u.FullName }).FirstAsync(ct);
        var departmentId = actor.DepartmentId
                           ?? await db.Departments.AsNoTracking().Where(d => d.Code == "service").Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct)
                           ?? throw new FieldConflictException("Не найден отдел «Сервис» — укажите отдел в карточке сотрудника.");
        var itemIds = input.Lines.Select(l => l.ItemId).Distinct().ToList();
        var cards = await db.ProcurementItems.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var warehouse = await ledger.DefaultWarehouseIdAsync(ct);
        await ledger.RequireManualAsync(warehouse, ct);
        var balances = await ledger.BalancesAsync(warehouse, itemIds, ct);
        var unusable = await ledger.UnusableAsync(warehouse, itemIds, ct);
        var now = Now;
        var type = await ServiceTypeAsync(ct);
        var request = new ProcurementRequest
        {
            Number = await numbers.NextAsync(ProcurementRules.RequestPrefix, ct),
            Title = Cut($"Запчасти по сервисной заявке №{input.TicketNumber} — {input.ClientName}", 200),
            Kind = ProcurementRequestKind.Service,
            ServiceTicketId = input.TicketId,
            DepartmentId = departmentId,
            InitiatorId = input.ActorId,
            Priority = input.Priority,
            DesiredDate = input.DesiredDate,
            Reason = Cut($"Ремонт оборудования клиента по сервисной заявке №{input.TicketNumber}", 2000),
            ClientKey = input.ClientKey,
            Status = ProcurementRequestStatus.Approved,
            SubmittedAt = now,
            ApprovedAt = now,
            ApprovalRound = 1,
        };
        if (type is not null)
        {
            // Процесс типа: склад (проверка и резерв), предоплата клиента по КП сервиса, согласование, заказ — решает процесс.
            request.TypeId = type.Id;
            request.ClientId = input.ClientId;
            request.EquipmentId = input.EquipmentId;
            request.Warranty = input.Warranty;
            request.Status = ProcurementRequestStatus.Submitted;
            request.ApprovedAt = null;
            request.ApprovalRound = 1;
        }

        db.ProcurementRequests.Add(request);
        var reserved = new List<string>();
        var purchase = new List<string>();
        var lineNo = 0;
        foreach (var line in input.Lines)
        {
            var card = cards.GetValueOrDefault(line.ItemId) ?? throw new FieldValidationException("Запчасть не найдена на складе.");
            var balance = balances[card.Id];
            var available = type is not null ? 0 : Math.Max(0, balance.OnHand - balance.Reserved - unusable.GetValueOrDefault(card.Id));
            var fromStock = Math.Min(available, line.Quantity);
            var item = new ProcurementRequestItem
            {
                RequestId = request.Id,
                LineNo = ++lineNo,
                Name = Cut($"{card.Sku} {card.Name}", 300),
                ItemId = card.Id,
                CategoryId = card.CategoryId,
                UnitCode = card.UnitCode,
                Quantity = line.Quantity,
                FromStock = fromStock,
                EstimatedPrice = line.EstimatedPrice is > 0 ? line.EstimatedPrice : null,
                Comment = line.Comment is null ? null : Cut(line.Comment, 500),
                PurchaseReason = type is not null ? "Для ремонта по сервисной заявке — склад, предоплату и заказ ведёт процесс"
                    : fromStock >= line.Quantity ? null
                    : input.QuoteFirst ? "Нет на складе — нужна цена поставщика для КП клиенту; заказ — после согласования КП и предоплаты"
                    : "Нет на складе — для ремонта по сервисной заявке",
            };
            request.Items.Add(item);
            if (fromStock > 0)
            {
                balance.Reserved += fromStock;
                balance.UpdatedAt = now;
                db.ProcurementStockReservations.Add(new ProcurementStockReservation
                {
                    WarehouseId = warehouse, ItemId = card.Id, RequestId = request.Id, RequestItemId = item.Id, Quantity = fromStock,
                });
                reserved.Add($"{item.Name} — {ProcurementRules.Quantity(fromStock)} {item.UnitCode}");
            }

            if (item.ToPurchase > 0)
            {
                purchase.Add($"{item.Name} — {ProcurementRules.Quantity(item.ToPurchase)} {item.UnitCode}");
            }
        }

        Refresh(request);
        if (type is not null)
        {
            Log(request, input.ActorId, "created", null, ProcurementRequestStatus.Draft,
                $"Создана из сервисной заявки №{input.TicketNumber}: {Positions(request.Items.Count)}; идёт процессом типа «{type.Name}»", null, null);
            return (request, request.Items.OrderBy(i => i.LineNo).ToList());
        }

        request.ApprovedSnapshot = JsonSerializer.Serialize(Lines(request), Json);
        Log(request, input.ActorId, "created", null, ProcurementRequestStatus.Draft,
            $"Создана из сервисной заявки №{input.TicketNumber}: {Positions(request.Items.Count)}", null, null);
        Log(request, input.ActorId, "auto_approved", ProcurementRequestStatus.Submitted, ProcurementRequestStatus.Approved,
            "Запчасти для сервиса — передана в снабжение без согласования"
            + (reserved.Count > 0 ? $"; зарезервировано на складе: {string.Join(", ", reserved)}" : "")
            + (purchase.Count > 0 ? $"; {(input.QuoteFirst ? "нужна цена поставщика для КП (заказ — после согласования КП)" : "к закупке")}: {string.Join(", ", purchase)}" : ""),
            null, null);
        if (purchase.Count > 0)
        {
            foreach (var id in (await RoleUsersAsync(Permissions.ProcurementManage, ct)).Where(id => id != input.ActorId))
            {
                notifier.Notify(id, UserNotificationKind.ProcurementRequest,
                    input.QuoteFirst ? $"Запчасти для сервиса: нужна цена поставщика для КП — {request.Number}" : $"Запчасти для сервиса к закупке: {request.Number}",
                    $"Сервисная заявка №{input.TicketNumber} · {input.ClientName} · {actor.FullName}: {string.Join(", ", purchase)}"
                    + (input.QuoteFirst ? ". Внесите предложение поставщика с ценой и сроком; заказывать — после согласования КП клиентом и предоплаты" : ""),
                    $"/requests/{request.Id}");
            }
        }

        return (request, request.Items.OrderBy(i => i.LineNo).ToList());
    }

    /// <summary>
    /// Тип закупки для запчастей сервиса из настроек снабжения — только действующий, не в архиве и с опубликованным процессом; иначе null
    /// (прежний путь: сразу в снабжение без согласования).
    /// </summary>
    internal async Task<ProcurementType?> ServiceTypeAsync(CancellationToken ct)
    {
        var id = await db.ProcurementSettings.AsNoTracking().Select(x => x.ServiceTypeId).FirstOrDefaultAsync(ct);
        if (id is null)
        {
            return null;
        }

        var type = await db.ProcurementTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.IsActive && t.ArchivedAt == null, ct);
        return type is not null && await db.WorkflowDefinitions.AnyAsync(d => d.Id == type.DefinitionId && d.PublishedVersionId != null && d.IsActive, ct)
            ? type
            : null;
    }

    /// <summary>
    /// Выдача по сервисной заявке из резерва её позиций: складской документ kind (гарантийная выдача или отгрузка по продаже) на каждом складе
    /// резерва, остаток и резерв уменьшаются вместе, «выдано» в позициях заявки снабжения, заявка — выполнена или частично. Больше резерва не
    /// выдать. Возвращает документы (первый получает ключ повтора формы).
    /// </summary>
    public async Task<IReadOnlyList<ProcurementStockDocument>> IssueForServiceAsync(ProcurementStockDocumentKind kind, Guid actorId, Guid ticketId, string? receiver,
        string? comment, string? reference, Guid? clientKey, IReadOnlyList<ServiceIssueLine> lines, CancellationToken ct)
    {
        var movement = kind switch
        {
            ProcurementStockDocumentKind.WarrantyIssue => ProcurementMovementKind.WarrantyIssue,
            ProcurementStockDocumentKind.Sale => ProcurementMovementKind.Sale,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var ids = lines.Select(l => l.RequestItemId).Distinct().ToList();
        var items = await db.ProcurementRequestItems.Include(i => i.Request).Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        await db.ProcurementStockReservations.Where(x => ids.Contains(x.RequestItemId)).LoadAsync(ct);
        var reservations = db.ProcurementStockReservations.Local.Where(x => ids.Contains(x.RequestItemId) && x.Status == ProcurementReservationStatus.Active)
            .ToDictionary(x => x.RequestItemId);
        var docs = new List<ProcurementStockDocument>();
        foreach (var group in lines.GroupBy(l => reservations.GetValueOrDefault(l.RequestItemId)?.WarehouseId ?? Guid.Empty))
        {
            if (group.Key == Guid.Empty)
            {
                var first = items.GetValueOrDefault(group.First().RequestItemId);
                throw new FieldConflictException($"«{first?.Name ?? group.First().Label}»: резерва на складе нет — выдавать нечего.");
            }

            await ledger.RequireManualAsync(group.Key, ct);
            var warehouse = await db.ProcurementWarehouses.AsNoTracking().FirstAsync(w => w.Id == group.Key, ct);
            var doc = await ledger.DocumentAsync(kind, group.Key, actorId, ct);
            doc.ServiceTicketId = ticketId;
            doc.Receiver = receiver is null ? null : Cut(receiver, 200);
            doc.Comment = comment is null ? null : Cut(comment, 1000);
            doc.Reference = reference is null ? null : Cut(reference, 100);
            doc.ClientKey = docs.Count == 0 ? clientKey : null;
            docs.Add(doc);
            var balances = await ledger.BalancesAsync(group.Key, group.Select(l => reservations[l.RequestItemId].ItemId).Distinct(), ct);
            foreach (var line in group)
            {
                var item = items.GetValueOrDefault(line.RequestItemId) ?? throw new FieldValidationException("Позиция заявки снабжения не найдена.");
                var reservation = reservations[line.RequestItemId];
                doc.RequestId ??= item.RequestId;
                var left = reservation.Quantity - reservation.Issued;
                if (line.Quantity <= 0 || line.Quantity > left)
                {
                    throw new FieldConflictException($"«{line.Label}»: в резерве под заявку {ProcurementRules.Quantity(left)} {item.UnitCode} — больше не выдать.");
                }

                var balance = balances[reservation.ItemId];
                if (ledger.Tracks(reservation.ItemId))
                {
                    foreach (var (batch, quantity) in await ledger.PickAsync(balance, warehouse.Name, line.Label, line.Quantity, null, usableOnly: true, keepReserve: false, ct))
                    {
                        ledger.MoveBatch(doc, balance, batch, movement, -quantity, line.Label, batch.Batch?.UnitCost ?? line.UnitCost, item.Id, fromReserve: true);
                    }
                }
                else
                {
                    ledger.Move(doc, balance, movement, -line.Quantity, line.Label, line.UnitCost, item.Id, fromReserve: true);
                }

                reservation.Issued += line.Quantity;
                if (reservation.Issued >= reservation.Quantity)
                {
                    reservation.Status = ProcurementReservationStatus.Issued;
                    reservation.ClosedAt = Now;
                }

                item.IssuedQty += line.Quantity;
                item.UpdatedAt = Now;
            }
        }

        foreach (var request in items.Values.Select(i => i.Request!).DistinctBy(r => r.Id))
        {
            var from = request.Status;
            Refresh(request);
            if (ProcurementRules.ApprovedEditable(request.Status))
            {
                var active = request.Items.Where(i => i.Status != ProcurementItemStatus.Cancelled).ToList();
                request.Status = active.All(i => i.IssuedQty >= i.Quantity) ? ProcurementRequestStatus.Fulfilled : ProcurementRequestStatus.PartiallyFulfilled;
            }

            request.UpdatedAt = Now;
            var issued = lines.Where(l => items[l.RequestItemId].RequestId == request.Id)
                .Select(l => $"{items[l.RequestItemId].Name} — {ProcurementRules.Quantity(l.Quantity)} {items[l.RequestItemId].UnitCode}");
            Log(request, actorId, "issued", from != request.Status ? from : null, from != request.Status ? request.Status : null,
                $"Выдано по сервисной заявке ({string.Join(", ", docs.Select(d => d.Number))}): {string.Join(", ", issued)}{(receiver is { } who ? $"; получил: {who}" : "")}",
                comment, null);
        }

        return docs;
    }

    /// <summary>
    /// Снять позиции заявок снабжения, которые сервису больше не нужны: невыданный резерв возвращается в доступное, позиция отменяется
    /// (поступившее по уже размещённому заказу придёт на склад свободным остатком). Заявка без действующих позиций — отменена, всё
    /// выдано — выполнена.
    /// </summary>
    public async Task ReleaseServiceItemsAsync(IReadOnlyCollection<Guid> requestItemIds, Guid actorId, string reason, CancellationToken ct)
    {
        if (requestItemIds.Count == 0)
        {
            return;
        }

        var items = await db.ProcurementRequestItems.Include(i => i.Request).ThenInclude(r => r!.Items).Where(i => requestItemIds.Contains(i.Id)).ToListAsync(ct);
        await db.ProcurementStockReservations.Where(x => requestItemIds.Contains(x.RequestItemId)).LoadAsync(ct);
        var active = db.ProcurementStockReservations.Local.Where(x => requestItemIds.Contains(x.RequestItemId) && x.Status == ProcurementReservationStatus.Active).ToList();
        foreach (var group in active.GroupBy(x => x.WarehouseId))
        {
            var balances = await ledger.BalancesAsync(group.Key, group.Select(x => x.ItemId), ct);
            foreach (var reservation in group)
            {
                var balance = balances[reservation.ItemId];
                balance.Reserved = Math.Max(0, balance.Reserved - (reservation.Quantity - reservation.Issued));
                balance.UpdatedAt = Now;
                reservation.Status = ProcurementReservationStatus.Released;
                reservation.ClosedAt = Now;
            }
        }

        foreach (var request in items.Select(i => i.Request!).DistinctBy(r => r.Id))
        {
            var mine = items.Where(i => i.RequestId == request.Id).ToList();
            foreach (var item in mine)
            {
                item.Status = ProcurementItemStatus.Cancelled;
                item.UpdatedAt = Now;
            }

            var from = request.Status;
            Refresh(request);
            var left = request.Items.Where(i => i.Status != ProcurementItemStatus.Cancelled).ToList();
            if (left.Count == 0 && request.Items.All(i => i.IssuedQty == 0))
            {
                request.Status = ProcurementRequestStatus.Cancelled;
                request.CancelledAt = Now;
            }
            else if (ProcurementRules.ApprovedEditable(request.Status) && left.All(i => i.IssuedQty >= i.Quantity))
            {
                request.Status = ProcurementRequestStatus.Fulfilled;
            }

            request.UpdatedAt = Now;
            Log(request, actorId, "service_released", from != request.Status ? from : null, from != request.Status ? request.Status : null,
                $"Сервис снял позиции: {string.Join(", ", mine.Select(i => i.Name))} — резерв возвращён в доступное, к закупке больше не нужно", reason, null);

            // Уже заказанное у поставщика заказ не отменяет: снабжению — уведомление, решить с заказом (поступившее придёт в свободный остаток).
            var ordered = mine.Where(i => i.OrderedQty > i.ReceivedQty).ToList();
            if (ordered.Count > 0)
            {
                foreach (var id in (await RoleUsersAsync(Permissions.ProcurementManage, ct)).Where(id => id != actorId))
                {
                    notifier.Notify(id, UserNotificationKind.ProcurementRequest, $"Сервис снял заказанные запчасти: {request.Number}",
                        $"{string.Join(", ", ordered.Select(i => $"{i.Name} — заказано {ProcurementRules.Quantity(i.OrderedQty - i.ReceivedQty)} {i.UnitCode}"))}. {reason}",
                        $"/requests/{request.Id}");
                }
            }
        }
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
