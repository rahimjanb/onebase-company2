using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Crm;

/// <summary>
/// Блок «Закупки и инвойсы» карточки сервисной заявки — только чтение из снабжения: предложения поставщиков с инвойсом (пока заказа нет) и
/// заказы поставщику по позициям заявок снабжения этой заявки — поставщик, артикулы и количество, инвойс, оплата поставщику и затраты
/// (строки платёжного календаря со ссылкой на заказ), доставка, приход на склад. Вносят это в снабжении и финансах; здесь — сводка.
/// </summary>
public sealed partial class CrmService
{
    private async Task<List<ServicePurchaseRow>> ServicePurchasesAsync(IReadOnlyCollection<CrmServicePart> parts, CancellationToken ct)
    {
        var articles = parts.Where(p => p.RequestItemId != null).GroupBy(p => p.RequestItemId!.Value).ToDictionary(g => g.Key, g => g.First().Article);
        var itemIds = articles.Keys.ToList();
        if (itemIds.Count == 0)
        {
            return [];
        }

        var requests = await db.ProcurementRequestItems.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Name, i.RequestId, i.Request!.Number }).ToDictionaryAsync(i => i.Id, ct);
        var orderItems = await db.ProcurementPurchaseOrderItems.AsNoTracking().Where(i => itemIds.Contains(i.RequestItemId)).OrderBy(i => i.LineNo).ToListAsync(ct);
        var orderIds = orderItems.Select(i => i.OrderId).Distinct().ToList();
        var orders = await db.ProcurementPurchaseOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
            .Select(o => new { Order = o, Supplier = o.Supplier!.Name }).ToListAsync(ct);
        var money = await db.FinancePlannedPayments.AsNoTracking().Where(p => p.PurchaseOrderId != null && orderIds.Contains(p.PurchaseOrderId.Value)).ToListAsync(ct);
        var receipts = await db.ProcurementStockDocuments.AsNoTracking()
            .Where(d => d.OrderId != null && orderIds.Contains(d.OrderId.Value) && d.Status == ProcurementStockDocumentStatus.Posted)
            .OrderBy(d => d.PostedAt).Select(d => new { OrderId = d.OrderId!.Value, d.Number, d.PostedAt }).ToListAsync(ct);

        static List<ServiceMoney> Totals(IEnumerable<FinancePlannedPayment> rows) =>
            rows.GroupBy(p => p.Currency).OrderBy(g => g.Key).Select(g => new ServiceMoney(g.Key, g.Sum(p => p.Amount))).ToList();

        var rows = orders.OrderBy(o => o.Order.CreatedAt).Select(x =>
        {
            var o = x.Order;
            var mine = orderItems.Where(i => i.OrderId == o.Id).ToList();
            var request = requests[mine[0].RequestItemId];
            var pay = money.Where(p => p.PurchaseOrderId == o.Id && p.CostKind == null).ToList();
            var costs = money.Where(p => p.PurchaseOrderId == o.Id && p.CostKind != null && p.InCost)
                .Sum(p => ProcurementOrderCosts.Uzs(p.Amount, p.Currency, p.Rate));
            var docs = receipts.Where(r => r.OrderId == o.Id).Select(r => r.PostedAt is { } at ? $"{r.Number} от {FieldClock.LocalDate(at):dd.MM.yyyy}" : r.Number)
                .ToList();
            return new ServicePurchaseRow("Order", o.Id, o.Number, o.Status.ToString(), ProcurementOrderRules.Label(o.Status), x.Supplier, request.RequestId,
                request.Number, o.OrderDate, o.ExpectedDate, null, o.InvoiceNumber, o.InvoiceDate, o.InvoiceCurrency, o.InvoiceAmount,
                Totals(pay.Where(p => p.PaidOn != null)), Totals(pay.Where(p => p.PaidOn == null)), Math.Round(costs, 2), o.ShippedOn, o.ClearedOn,
                o.CustomsDeclaration, DeliveryLabel(o), docs,
                mine.Select(i => new ServicePurchaseLine(i.Name, articles.GetValueOrDefault(i.RequestItemId), i.Quantity, i.UnitPrice, i.ReceivedQty)).ToList(),
                money.Where(p => p.PurchaseOrderId == o.Id && p.CostKind != null).OrderBy(p => p.Date).ThenBy(p => p.CreatedAt)
                    .Select(p => new ServicePurchaseCost(p.CostKind!.Value.ToString(), ProcurementOrderService.CostLabel(p.CostKind.Value), p.Amount, p.Currency, p.PaidOn,
                        p.InCost)).ToList());
        }).ToList();

        // Предложения поставщиков, по которым заказа ещё нет: цена и инвойс для КП.
        var ordered = orders.Where(o => o.Order.OfferId != null && o.Order.Status != ProcurementOrderStatus.Cancelled).Select(o => o.Order.OfferId!.Value).ToHashSet();
        var requestIds = requests.Values.Select(r => r.RequestId).Distinct().ToList();
        var offers = await db.ProcurementOffers.AsNoTracking().Where(o => requestIds.Contains(o.RequestId) && o.Status != ProcurementOfferStatus.Rejected)
            .OrderBy(o => o.CreatedAt).Select(o => new { Offer = o, Supplier = o.Supplier!.Name, Items = o.Items.Where(i => itemIds.Contains(i.RequestItemId)).ToList() })
            .ToListAsync(ct);
        foreach (var x in offers.Where(x => !ordered.Contains(x.Offer.Id) && x.Items.Count > 0))
        {
            var o = x.Offer;
            var request = requests[x.Items[0].RequestItemId];
            rows.Add(new ServicePurchaseRow("Offer", o.Id, null, o.Status.ToString(),
                o.Status == ProcurementOfferStatus.Selected ? "Выбрано" : o.InvoiceNumber is null ? "Цена поставщика" : "Инвойс получен", x.Supplier, request.RequestId,
                request.Number, null, null, o.DeliveryDays, o.InvoiceNumber, o.InvoiceDate, o.InvoiceCurrency, o.InvoiceAmount, [], [], 0, null, null, null,
                "Не заказано", [],
                x.Items.Select(i => new ServicePurchaseLine(requests[i.RequestItemId].Name, articles.GetValueOrDefault(i.RequestItemId), i.Quantity, i.UnitPrice, 0))
                    .ToList()));
        }

        return rows;
    }

    /// <summary>Статус доставки словами: от заказа до прихода на склад.</summary>
    public static string DeliveryLabel(ProcurementPurchaseOrder o) => o.Status switch
    {
        ProcurementOrderStatus.Cancelled => "Заказ отменён",
        ProcurementOrderStatus.Draft or ProcurementOrderStatus.AwaitingApproval or ProcurementOrderStatus.Approved => "Ещё не заказано",
        ProcurementOrderStatus.Delivered or ProcurementOrderStatus.Completed => o.Direct ? "Куплено, на складе" : "Принято на склад",
        ProcurementOrderStatus.PartiallyDelivered => "Принято частично",
        _ when o.ClearedOn is { } cleared => $"Растаможено {cleared:dd.MM.yyyy}",
        _ when o.ShippedOn is { } shipped => $"Отгружено поставщиком {shipped:dd.MM.yyyy}",
        _ => o.ExpectedDate is { } expected ? $"Заказано, ожидается {expected:dd.MM.yyyy}" : "Заказано",
    };
}
