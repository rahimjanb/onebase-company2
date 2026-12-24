using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Итоги оплат поставщику и ближайший платёж — без базы.</summary>
public class CrmSupplierPaymentRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    private static FinancePlannedPayment Row(int days, decimal amount, string currency = "EUR", bool paid = false, decimal matched = 0) =>
        new() { Date = Today.AddDays(days), Amount = amount, Currency = currency, PaidOn = paid ? Today : null, MatchedAmount = matched };

    [Fact]
    public void Totals_take_the_invoice_as_the_whole_and_count_what_is_left_per_shipment()
    {
        var first = new[] { Row(-20, 10_000, paid: true), Row(-2, 5_000, matched: 1_000), Row(30, 20_000) };
        var second = new[] { Row(5, 3_000, "USD"), Row(-1, 2_000, "USD", paid: true) };
        var cancelled = new[] { Row(-30, 700, paid: true), Row(40, 300) };
        var lines = CrmService.SupplierLines(
        [
            (40_000m, "EUR", false, first),
            (null, "EUR", false, second),
            (9_999m, "EUR", true, cancelled),
        ], Today);

        var eur = lines[0];
        Assert.Equal("EUR", eur.Currency);
        // Инвойс 40 000, в графике 35 000: оплачено 10 000 + сверено 1 000; не распределено 5 000. Отменённая — только её график, без инвойса.
        Assert.Equal((41_000m, 36_000m, 11_700m, 29_300m, 4_000m, 5_000m), (eur.Total, eur.Scheduled, eur.Paid, eur.Left, eur.Overdue, eur.Unscheduled));
        var usd = lines[1];
        Assert.Equal((5_000m, 5_000m, 2_000m, 3_000m, 0m, 0m), (usd.Total, usd.Scheduled, usd.Paid, usd.Left, usd.Overdue, usd.Unscheduled));
    }

    [Fact]
    public void Overpaying_one_shipment_does_not_shrink_the_debt_on_another()
    {
        var lines = CrmService.SupplierLines(
        [
            (1_000m, "EUR", false, new[] { Row(-1, 1_500, paid: true) }),
            (2_000m, "EUR", false, new[] { Row(5, 2_000) }),
        ], Today);
        Assert.Equal((3_000m, 1_500m, 2_000m), (lines.Single().Total, lines.Single().Paid, lines.Single().Left));
    }

    [Fact]
    public void Next_payment_is_the_nearest_open_one_from_today_summed_for_the_same_day()
    {
        var rows = new[] { Row(-3, 100), Row(7, 300, matched: 50), Row(7, 200), Row(7, 999, "USD"), Row(2, 400, paid: true), Row(20, 1_000) };
        Assert.Equal(new SupplierNextPayment(Today.AddDays(7), 450, "EUR"), CrmService.NextSupplierPayment(rows, Today));
        Assert.Null(CrmService.NextSupplierPayment([Row(-1, 100), Row(3, 100, paid: true)], Today));
    }
}

/// <summary>
/// Оплаты поставщику на базе: график в карточке поставки — это строки «Плановых платежей»; частичная оплата делит строку; отметка в календаре
/// видна в поставке; привязка уже заведённого платежа; права; плитка «Поставщику» сделки и разница с клиентом в сумах; закупочные суммы
/// поставки без права скрыты.
/// </summary>
public class CrmSupplierPaymentDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    [PostgresFact]
    public async Task Supplier_payments_live_in_the_plan_and_show_up_in_the_shipment_the_calendar_and_the_deal()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        Guid dealId, shipmentId;
        CrmContext manager, other, head, finance;
        using (var seed = fixture.Services.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var users = new[] { "m", "o", "h", "f" }.Select(x => new User { Login = $"supp-{x}-{s}", FullName = $"Сотрудник {x} {s}" }).ToArray();
            db.Users.AddRange(users);
            var factory = new CrmDictionaryItem { Kind = CrmDictionaryKind.Manufacturer, Name = $"Завод Альфа {s}" };
            var client = new CrmClient { Name = $"Колбасный цех {s}", ManagerId = users[0].Id };
            var deal = new CrmDeal
            {
                Client = client, Title = $"Куттер {s}", Currency = "EUR", Amount = 60_000, ExchangeRate = 14_000, ManagerId = users[0].Id, Manufacturer = factory,
                Stage = CrmDealStage.Contract,
            };
            deal.Payments.Add(new CrmDealPayment { DueDate = Today.AddDays(-30), Amount = 10_000, PaidOn = Today.AddDays(-28), PaidAmount = 10_000 });
            deal.Payments.Add(new CrmDealPayment { DueDate = Today.AddDays(60), Amount = 50_000 });
            var shipment = new CrmShipment { Deal = deal, Title = $"Куттер и шприц {s}", InvoiceNumber = "PI-15", InvoiceAmount = 39_100, InvoiceCurrency = "EUR" };
            db.AddRange(factory, client, deal, shipment);
            await db.SaveChangesAsync();
            (dealId, shipmentId) = (deal.Id, shipment.Id);
            (manager, other, head, finance) = (new CrmContext(users[0].Id, false), new CrmContext(users[1].Id, false), new CrmContext(users[2].Id, true),
                new CrmContext(users[3].Id, false));
        }

        var cost = new SupplierAccess(true, false);
        var none = new SupplierAccess(false, false);
        var fin = new SupplierAccess(false, true);
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();

        // Без права на себестоимость сумм поставщика нет; чужой менеджер график не вносит; менеджер сделки оплату не отмечает.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.ShipmentPaymentsAsync(manager, none, shipmentId, default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.DealSupplierAsync(none, dealId, default));
        ShipmentPaymentInput Line(int days, decimal amount, decimal? rate = null) => new(Today.AddDays(days), amount, null, null, null, null, rate);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.AddShipmentPaymentAsync(other, cost, shipmentId, Line(10, 100), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddShipmentPaymentAsync(manager, cost, shipmentId, Line(10, 0), default));

        var advance = await crm.AddShipmentPaymentAsync(manager, cost, shipmentId, Line(-20, 11_730, 14_200), default);
        var balance = await crm.AddShipmentPaymentAsync(manager, cost, shipmentId, Line(30, 27_370), default);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.PayShipmentPaymentAsync(manager, cost, advance, new ShipmentPaymentPayInput(null, null, null), default));
        var view = await crm.ShipmentPaymentsAsync(manager, cost, shipmentId, default);
        Assert.True(view.CanPlan);
        Assert.False(view.CanPay);
        Assert.False(view.CanLink);
        Assert.All(view.Items, i => Assert.Equal(($"Завод Альфа {s}", "PI-15", "EUR"), (i.Counterparty, i.DocumentNumber, i.Currency)));
        Assert.True(view.Items.Single(i => i.Id == advance).Overdue);

        // Руководитель продаж отмечает аванс; финансы — часть второго платежа: остаток — новая строка с тем же сроком.
        await crm.PayShipmentPaymentAsync(head, cost, advance, new ShipmentPaymentPayInput(Today.AddDays(-5), null, null), default);
        await Assert.ThrowsAsync<FieldConflictException>(() => crm.PayShipmentPaymentAsync(head, cost, advance, new ShipmentPaymentPayInput(null, null, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.PayShipmentPaymentAsync(finance, fin, balance, new ShipmentPaymentPayInput(Today, 30_000, null), default));
        await crm.PayShipmentPaymentAsync(finance, fin, balance, new ShipmentPaymentPayInput(Today, 10_000, null), default);
        view = await crm.ShipmentPaymentsAsync(head, cost, shipmentId, default);
        Assert.Equal(3, view.Items.Count);
        var rest = view.Items.Single(i => i.PaidOn is null);
        Assert.Equal((Today.AddDays(30), 17_370m), (rest.Date, rest.Amount));
        var eur = view.Totals.Single();
        Assert.Equal((39_100m, 39_100m, 21_730m, 17_370m, 0m, 0m), (eur.Total, eur.Scheduled, eur.Paid, eur.Left, eur.Overdue, eur.Unscheduled));
        Assert.Equal(new SupplierNextPayment(Today.AddDays(30), 17_370, "EUR"), view.Next);

        // Лишняя строка: просрочка и «в графике больше инвойса»; неоплаченную удаляют, оплаченную — нет.
        var extra = await crm.AddShipmentPaymentAsync(manager, cost, shipmentId, Line(-3, 1_000), default);
        eur = (await crm.ShipmentPaymentsAsync(manager, cost, shipmentId, default)).Totals.Single();
        Assert.Equal((1_000m, -1_000m), (eur.Overdue, eur.Unscheduled));
        await crm.DeleteShipmentPaymentAsync(manager, cost, extra, default);
        await Assert.ThrowsAsync<FieldConflictException>(() => crm.DeleteShipmentPaymentAsync(head, cost, advance, default));

        // Календарь и «Плановые платежи»: остаток — с названием поставки и ссылкой на неё.
        var calendar = await crm.CalendarAsync(Today, 8, default);
        var item = calendar.Items.Single(i => i.Id == rest.Id);
        Assert.Equal(("planned", "Out", 17_370m), (item.Source, item.Flow, item.Amount));
        Assert.Contains($"Поставка «Куттер и шприц {s}»", item.Title);
        var plan = await crm.SearchPlannedAsync(new PlannedSearch(Today.AddDays(-30), Today.AddDays(40), PageSize: 200), default);
        Assert.Equal(3, plan.Items.Count(r => r.Shipment?.Id == shipmentId));

        // Отметка в календаре видна в поставке и попадает в журнал сделки; снятие — тоже.
        var planCtx = new PlanContext(finance.UserId, true);
        await crm.PayPlannedAsync(planCtx, rest.Id, true, Today, default);
        Assert.Equal(0m, (await crm.ShipmentPaymentsAsync(head, cost, shipmentId, default)).Totals.Single().Left);
        await crm.PayPlannedAsync(planCtx, rest.Id, false, null, default);
        Assert.Equal(17_370m, (await crm.ShipmentPaymentsAsync(head, cost, shipmentId, default)).Totals.Single().Left);

        // Уже заведённый в календаре платёж привязывают только финансы; привязанный — в итогах поставки; отвязанный остаётся в плане.
        var earlier = await crm.CreatePlannedAsync(planCtx,
            new PlannedInput(Today.AddDays(-40), "Out", "Supplier", 500, "EUR", $"Завод Альфа {s}", null, "Задаток", Today.AddDays(-40), null), default);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.LinkablePaymentsAsync(cost, shipmentId, null, default));
        var linkable = await crm.LinkablePaymentsAsync(fin, shipmentId, $"Альфа {s}", default);
        Assert.Equal(earlier, linkable.First().Id);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.LinkShipmentPaymentAsync(head, cost, shipmentId, earlier, default));
        await crm.LinkShipmentPaymentAsync(finance, fin, shipmentId, earlier, default);
        Assert.Equal(22_230m, (await crm.ShipmentPaymentsAsync(head, cost, shipmentId, default)).Totals.Single().Paid);
        Assert.DoesNotContain(earlier, (await crm.LinkablePaymentsAsync(fin, shipmentId, null, default)).Select(r => r.Id));
        await crm.UnlinkShipmentPaymentAsync(finance, fin, earlier, default);
        Assert.Equal(21_730m, (await crm.ShipmentPaymentsAsync(head, cost, shipmentId, default)).Totals.Single().Paid);

        // Плитка сделки: от клиента 10 000 EUR × 14 000; поставщику 11 730 × 14 200 (курс строки) + 10 000 × 14 000 (курс сделки).
        var summary = await crm.DealSupplierAsync(cost, dealId, default);
        Assert.Equal((39_100m, 21_730m), (summary.Totals.Single().Total, summary.Totals.Single().Paid));
        Assert.Equal(shipmentId, summary.Shipments.Single().Id);
        Assert.Equal((140_000_000m, 306_566_000m, -166_566_000m), (summary.ClientPaidUzs!.Value, summary.SupplierPaidUzs!.Value, summary.DifferenceUzs!.Value));
        Assert.Empty(summary.MissingRates);

        // Закупочные суммы поставки без права скрыты, а правка поставки без права не стирает инвойс.
        var hidden = await crm.GetShipmentAsync(manager, shipmentId, default, seesCost: false);
        Assert.Equal(((decimal?)null, (decimal?)null, (decimal?)null, false), (hidden.Shipment.InvoiceAmount, hidden.InvoiceUzs, hidden.MarginUzs, hidden.SeesCost));
        await crm.UpdateShipmentAsync(manager, shipmentId,
            new ShipmentInput(dealId, $"Куттер и шприц {s}", "PI-15", null, null, null, null, null, null, Today.AddDays(-30), null, null, null, null, null, null, null), default,
            seesCost: false);
        Assert.Equal(39_100m, (await crm.GetShipmentAsync(head, shipmentId, default)).Shipment.InvoiceAmount);
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            crm.AddShipmentCostAsync(manager, shipmentId, new ShipmentCostInput("Freight", 100, "EUR", null, null), default, seesCost: false));

        // Поставку удалили — оплаты остаются в плане без привязки.
        var ids = (await crm.ShipmentPaymentsAsync(head, cost, shipmentId, default)).Items.Select(i => i.Id).ToList();
        await crm.DeleteShipmentAsync(head, shipmentId, default);
        using var check = fixture.Services.CreateScope();
        var checkDb = check.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var left = await checkDb.FinancePlannedPayments.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync();
        Assert.Equal(3, left.Count);
        Assert.All(left, p => Assert.Null(p.ShipmentId));
        foreach (var action in new[] { "crm.shipment.payment.add", "crm.shipment.payment.paid", "crm.shipment.payment.delete", "crm.shipment.payment.calendar",
                     "crm.shipment.payment.link", "crm.shipment.payment.unlink" })
        {
            Assert.True(await checkDb.AuditLogs.AnyAsync(a => a.Action == action && a.EntityId == dealId.ToString()), action);
        }
    }
}
