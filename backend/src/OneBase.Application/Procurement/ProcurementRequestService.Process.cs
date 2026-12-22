using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Procurement;

/// <summary>Покрытие позиции складом: сколько ещё нужно выдать, сколько уже в резерве заявки, сколько свободно на складе.</summary>
public sealed record ProcurementStockCover(Guid RequestItemId, string Name, decimal Need, decimal Reserved, decimal Free)
{
    /// <summary>Позиция закрывается складом целиком (резерв заявки и свободный остаток).</summary>
    public bool Covered => Need <= 0 || Reserved + Free >= Need;

    public bool Partly => Need > 0 && Reserved + Free > 0;
}

/// <summary>
/// Для процесса типа закупки (procurement.Types → workflow): склад решает процесс, а не автор заявки. Резерв — всего, что есть (до
/// невыданного количества), снятие резерва, отмена позиций, утверждение и история заявки. Сохраняет вызывающий.
/// </summary>
public sealed partial class ProcurementRequestService
{
    /// <summary>Покрытие складом по активным позициям (позиции без карточки склада со склада не берутся).</summary>
    internal async Task<List<ProcurementStockCover>> StockCoverAsync(ProcurementRequest r, CancellationToken ct)
    {
        var active = r.Items.Where(i => i.Status != ProcurementItemStatus.Cancelled).OrderBy(i => i.LineNo).ToList();
        var reserved = await db.ProcurementStockReservations.AsNoTracking()
            .Where(x => x.RequestId == r.Id && x.Status == ProcurementReservationStatus.Active)
            .ToDictionaryAsync(x => x.RequestItemId, x => x.Quantity - x.Issued, ct);
        var catalog = active.Where(i => i.ItemId is not null).Select(i => i.ItemId!.Value).Distinct().ToList();
        var free = new Dictionary<Guid, decimal>();
        if (catalog.Count > 0)
        {
            var warehouse = await ledger.DefaultWarehouseIdAsync(ct);
            var balances = await ledger.BalancesAsync(warehouse, catalog, ct);
            var unusable = await ledger.UnusableAsync(warehouse, catalog, ct);
            foreach (var id in catalog)
            {
                free[id] = Math.Max(0, balances[id].OnHand - balances[id].Reserved - unusable.GetValueOrDefault(id));
            }
        }

        return active.Select(i => new ProcurementStockCover(i.Id, i.Name, Math.Max(0, i.Quantity - i.IssuedQty), reserved.GetValueOrDefault(i.Id),
            i.ItemId is { } item ? free.GetValueOrDefault(item) : 0)).ToList();
    }

    /// <summary>
    /// Зарезервировать всё, что есть на складе, под невыданное количество позиций (уже зарезервированное дополняется, а не дублируется);
    /// «со склада» = выдано + в резерве, остальное — к закупке. Текст для истории или null (резервировать нечего).
    /// </summary>
    internal async Task<string?> ReserveAvailableAsync(ProcurementRequest r, CancellationToken ct)
    {
        var active = r.Items.Where(i => i.Status != ProcurementItemStatus.Cancelled).OrderBy(i => i.LineNo).ToList();
        foreach (var item in active.Where(i => i.ItemId is null))
        {
            item.FromStock = Math.Min(item.Quantity, item.IssuedQty);
        }

        var catalog = active.Where(i => i.ItemId is not null).ToList();
        if (catalog.Count == 0)
        {
            Totals(r);
            return null;
        }

        var warehouse = await ledger.DefaultWarehouseIdAsync(ct);
        var balances = await ledger.BalancesAsync(warehouse, catalog.Select(i => i.ItemId!.Value), ct);
        var unusable = await ledger.UnusableAsync(warehouse, catalog.Select(i => i.ItemId!.Value), ct);
        var existing = await db.ProcurementStockReservations.Where(x => x.RequestId == r.Id && x.Status == ProcurementReservationStatus.Active)
            .ToDictionaryAsync(x => x.RequestItemId, ct);
        var reserved = new List<string>();
        foreach (var item in catalog)
        {
            var balance = balances[item.ItemId!.Value];
            var held = existing.TryGetValue(item.Id, out var reservation) ? reservation.Quantity - reservation.Issued : 0;
            var need = Math.Max(0, item.Quantity - item.IssuedQty - held);
            var free = Math.Max(0, balance.OnHand - balance.Reserved - unusable.GetValueOrDefault(item.ItemId.Value));
            var take = Math.Min(need, free);
            if (take > 0)
            {
                balance.Reserved += take;
                balance.UpdatedAt = Now;
                if (reservation is not null)
                {
                    reservation.Quantity += take;
                }
                else
                {
                    db.ProcurementStockReservations.Add(new ProcurementStockReservation
                    {
                        WarehouseId = warehouse,
                        ItemId = item.ItemId.Value,
                        RequestId = r.Id,
                        RequestItemId = item.Id,
                        Quantity = take,
                    });
                }

                reserved.Add($"{item.Name} — {ProcurementRules.Quantity(take)} {item.UnitCode}");
            }

            item.FromStock = Math.Min(item.Quantity, item.IssuedQty + held + take);
            item.UpdatedAt = Now;
        }

        Refresh(r);
        return reserved.Count > 0 ? string.Join(", ", reserved) : null;
    }

    /// <summary>Снять активный резерв заявки (как при отклонении и отмене).</summary>
    internal Task ReleaseReserveAsync(ProcurementRequest r, CancellationToken ct) => ReleaseAsync(r, ct);

    /// <summary>Отклонена или отменена процессом: невыданные позиции отменяются, резерв снимается.</summary>
    internal async Task CloseByProcessAsync(ProcurementRequest r, bool rejected, CancellationToken ct)
    {
        await ReleaseAsync(r, ct);
        CancelOpenItems(r);
        if (!rejected)
        {
            r.CancelledAt = Now;
        }
    }

    /// <summary>Утверждена процессом: кто и когда (null — без решения человека), снимок позиций — для правки утверждённой заявки.</summary>
    internal static void MarkApproved(ProcurementRequest r, Guid? by, DateTimeOffset now)
    {
        r.ApprovedAt = now;
        r.ApprovedById = by;
        r.ApprovedSnapshot = JsonSerializer.Serialize(Lines(r), Json);
    }

    /// <summary>Статусы позиций и суммы после изменения процессом.</summary>
    internal static void RefreshByProcess(ProcurementRequest r) => Refresh(r);

    /// <summary>Тип закупки для новой заявки: действующий и не в архиве.</summary>
    internal async Task<ProcurementType> ActiveTypeAsync(Guid typeId, CancellationToken ct)
    {
        var type = await db.ProcurementTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == typeId, ct)
                   ?? throw new FieldValidationException("Тип закупки не найден — обновите страницу.");
        if (!type.IsActive || type.ArchivedAt is not null)
        {
            throw new FieldValidationException($"Тип закупки «{type.Name}» отключён — выберите другой.");
        }

        return type;
    }

    /// <summary>
    /// Поля заявки по типу: клиент (не в архиве), оборудование клиента (клиент — из оборудования, если не выбран), поставщик (действующий),
    /// гарантия (если тип допускает гарантийные заявки). Пустое — очищается.
    /// </summary>
    internal async Task ApplyTypeFieldsAsync(ProcurementRequest r, ProcurementType type, ProcurementRequestInput input, CancellationToken ct)
    {
        var clientId = input.ClientId;
        if (input.EquipmentId is { } equipmentId)
        {
            var owner = await db.CrmEquipment.AsNoTracking().Where(e => e.Id == equipmentId).Select(e => (Guid?)e.ClientId).FirstOrDefaultAsync(ct)
                        ?? throw new FieldValidationException("Оборудование не найдено — обновите страницу.");
            if (clientId is not null && clientId != owner)
            {
                throw new FieldValidationException("Оборудование принадлежит другому клиенту — выберите оборудование этого клиента.");
            }

            clientId = owner;
        }

        if (clientId is { } client && client != r.ClientId
            && !await db.CrmClients.AsNoTracking().AnyAsync(c => c.Id == client && c.ArchivedAt == null, ct))
        {
            throw new FieldValidationException("Клиент не найден или в архиве.");
        }

        if (input.SupplierId is { } supplier && supplier != r.SupplierId
            && !await db.ProcurementSuppliers.AsNoTracking().AnyAsync(x => x.Id == supplier && x.IsActive, ct))
        {
            throw new FieldValidationException("Поставщик не найден или отключён.");
        }

        var warranty = input.Warranty ?? false;
        if (warranty && !type.WarrantyAllowed)
        {
            throw new FieldValidationException($"Тип закупки «{type.Name}» не допускает гарантийных заявок.");
        }

        r.ClientId = clientId;
        r.EquipmentId = input.EquipmentId;
        r.SupplierId = input.SupplierId;
        r.Warranty = warranty;
    }

    /// <summary>
    /// Склад заявки по типу ведёт процесс: после правки позиций «со склада» = выдано + зарезервировано процессом (не больше нужного);
    /// резерв сверх нового количества и резерв удалённых позиций снимается.
    /// </summary>
    internal async Task KeepProcessStockAsync(ProcurementRequest r, CancellationToken ct)
    {
        var reservations = await db.ProcurementStockReservations.Where(x => x.RequestId == r.Id && x.Status == ProcurementReservationStatus.Active).ToListAsync(ct);
        var items = r.Items.ToDictionary(i => i.Id);
        foreach (var group in reservations.GroupBy(x => x.WarehouseId))
        {
            var balances = await ledger.BalancesAsync(group.Key, group.Select(x => x.ItemId).Distinct(), ct);
            foreach (var reservation in group)
            {
                var held = reservation.Quantity - reservation.Issued;
                var need = items.TryGetValue(reservation.RequestItemId, out var item) && item.Status != ProcurementItemStatus.Cancelled && item.ItemId == reservation.ItemId
                    ? Math.Max(0, item.Quantity - item.IssuedQty)
                    : 0;
                if (held <= need)
                {
                    continue;
                }

                var excess = held - need;
                var balance = balances[reservation.ItemId];
                balance.Reserved = Math.Max(0, balance.Reserved - excess);
                balance.UpdatedAt = Now;
                reservation.Quantity -= excess;
                if (reservation.Quantity <= reservation.Issued)
                {
                    reservation.Status = ProcurementReservationStatus.Released;
                    reservation.ClosedAt = Now;
                }
            }
        }

        var held2 = reservations.Where(x => x.Status == ProcurementReservationStatus.Active).ToDictionary(x => x.RequestItemId, x => x.Quantity - x.Issued);
        foreach (var item in r.Items)
        {
            item.FromStock = Math.Min(item.Quantity, item.IssuedQty + held2.GetValueOrDefault(item.Id));
        }
    }

    /// <summary>Перед запуском процесса: есть позиции, в составе нет сырья (сырьё — отдельной заявкой «Закупка сырья»).</summary>
    internal async Task RequireSendableAsync(ProcurementRequest r, CancellationToken ct)
    {
        var active = r.Items.Where(i => i.Status != ProcurementItemStatus.Cancelled).OrderBy(i => i.LineNo).ToList();
        if (active.Count == 0)
        {
            throw new FieldValidationException("Добавьте хотя бы одну позицию — пустую заявку не отправить.");
        }

        var categoryIds = active.Select(i => i.CategoryId).Distinct().ToList();
        var categories = await db.ProcurementCategories.AsNoTracking().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        if (KindError(r.Kind, active.Select(i => (i.LineNo, i.Name, categories.GetValueOrDefault(i.CategoryId)))) is { } wrong)
        {
            throw new FieldValidationException(wrong);
        }
    }

    /// <summary>Запись в историю заявки от процесса.</summary>
    internal void LogProcess(ProcurementRequest r, Guid? actorId, string action, ProcurementRequestStatus? from, ProcurementRequestStatus? to, string text,
        string? comment = null) => Log(r, actorId, action, from, to, text, comment, null);
}
