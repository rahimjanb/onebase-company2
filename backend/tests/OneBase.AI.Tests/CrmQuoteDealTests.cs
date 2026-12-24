using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// КП в сделке: привязка к сделке своего клиента (при создании, из карточки сделки, перенос, отвязка), чужая сделка — ошибка, права — как
/// на КП клиента; карточка сделки — привязанные КП, события для истории (создано, выставлено, принято, отменено, привязано, отвязано —
/// и у КП, которое перенесли в другую сделку), КП клиента для привязки; копия остаётся в сделке; удалили сделку — связь снята.
/// </summary>
public class CrmQuoteDealTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    [PostgresFact]
    public async Task Quotes_are_linked_to_deals_of_their_client_and_their_events_show_in_the_deal_history()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 23, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var head = new User { Login = $"qd-head-{s}", FullName = $"Руководитель {s}" };
        var other = new User { Login = $"qd-other-{s}", FullName = $"Менеджер {s}" };
        Guid region;
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            db.Users.AddRange(head, other);
            var settings = await db.CrmQuoteSettings.FirstOrDefaultAsync(x => x.Id == 1);
            if (settings is null)
            {
                settings = new CrmQuoteSettings();
                db.CrmQuoteSettings.Add(settings);
            }

            settings.SupplierName ??= "ООО «Тестовый поставщик»";
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<CrmService>().SeedDefaultsAsync(new CrmContext(head.Id, true), default);
            region = await db.CrmDictionary.Where(d => d.Kind == CrmDictionaryKind.Region && d.Name == "г. Ташкент").Select(d => d.Id).FirstAsync();
        }

        var ctx = new CrmContext(head.Id, true);
        var stranger = new CrmContext(other.Id, false);
        async Task<T> Crm<T>(Func<CrmService, Task<T>> act)
        {
            fixture.Clock.Now = fixture.Clock.Now!.Value.AddMinutes(1); // у каждого шага — своё время: порядок событий однозначен
            using var scope = fixture.Services.CreateScope();
            return await act(scope.ServiceProvider.GetRequiredService<CrmService>());
        }

        Task Run(Func<CrmService, Task> act) => Crm(async c => { await act(c); return 0; });

        Task<Guid> Client(string name) => Crm(c => c.CreateClientAsync(ctx, new CrmClientInput($"{name} {s}", null, null, null, null, region, null, null, null, null,
            null, null, null, null, null, null), default));
        var clientA = await Client("Мясокомбинат");
        var clientB = await Client("Птицефабрика");
        using (var scope = fixture.Services.CreateScope())
        {
            // У клиента A свой менеджер — руководитель: другой менеджер КП и привязку не меняет.
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            await db.CrmClients.Where(c => c.Id == clientA).ExecuteUpdateAsync(u => u.SetProperty(c => c.ManagerId, head.Id));
        }

        Task<Guid> Deal(Guid client, string title, string stage) => Crm(c => c.CreateDealAsync(ctx, new CrmDealInput(client, $"{title} {s}", null, null, stage, null, 100_000,
            "EUR", null, null, null, null, null, null, null, null, null, null, null, null, null), default));
        var dealA1 = await Deal(clientA, "Куттер K 204", "Proposal");
        var dealA2 = await Deal(clientA, "Клипсатор", "Completed");
        var dealB = await Deal(clientB, "Шприц", "Lead");

        // Заготовка из карточки сделки: сделка клиента — в КП, чужая — нет; сделки клиента — открытые выше закрытых.
        var draft = await Crm(c => c.QuoteDraftAsync(ctx, clientA, default, true, dealA1));
        Assert.Equal(dealA1, draft.Deal?.Id);
        Assert.Null((await Crm(c => c.QuoteDraftAsync(ctx, clientA, default, true, dealB))).Deal);
        Assert.Equal([(dealA1, false), (dealA2, true)], draft.ClientCard!.Deals!.Select(d => (d.Id, d.Closed)));

        CrmQuoteInput Input(Guid client, Guid? deal) => new(client, null, null, draft.Date, draft.ValidUntil, "ООО «Покупатель»", null, null, 12, 40, 10, 1000, 14_000, null,
            0, "EUR", null, null, null, null, [new(null, "Manual", null, "Выезд инженера", 1, "усл.", null, null, null, 1_000_000)], DealId: deal);

        var q1 = await Crm(c => c.CreateQuoteAsync(ctx, Input(clientA, dealA1), default));
        Assert.Equal(dealA1, (await Crm(c => c.GetQuoteAsync(ctx, q1, default))).Deal?.Id);
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.CreateQuoteAsync(ctx, Input(clientA, dealB), default)));
        await Run(c => c.SetQuoteStatusAsync(ctx, q1, new CrmQuoteStatusInput("Sent", null), default));
        await Run(c => c.SetQuoteStatusAsync(ctx, q1, new CrmQuoteStatusInput("Accepted", null), default));

        // Второе КП — без сделки; привязали из карточки сделки, выставили, перенесли в другую сделку клиента, там — отказ.
        var q2 = await Crm(c => c.CreateQuoteAsync(ctx, Input(clientA, null), default));
        await Run(c => c.LinkQuoteDealAsync(ctx, q2, new CrmQuoteDealInput(dealA1), default));
        await Run(c => c.LinkQuoteDealAsync(ctx, q2, new CrmQuoteDealInput(dealA1), default)); // та же сделка — ничего не пишется
        await Assert.ThrowsAsync<FieldValidationException>(() => Run(c => c.LinkQuoteDealAsync(ctx, q2, new CrmQuoteDealInput(dealB), default)));
        await Assert.ThrowsAsync<FieldNotFoundException>(() => Run(c => c.LinkQuoteDealAsync(ctx, q2, new CrmQuoteDealInput(Guid.NewGuid()), default)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Run(c => c.LinkQuoteDealAsync(stranger, q2, new CrmQuoteDealInput(null), default)));
        await Run(c => c.SetQuoteStatusAsync(ctx, q2, new CrmQuoteStatusInput("Sent", null), default));
        await Run(c => c.LinkQuoteDealAsync(ctx, q2, new CrmQuoteDealInput(dealA2), default));
        await Run(c => c.SetQuoteStatusAsync(ctx, q2, new CrmQuoteStatusInput("Rejected", "Дорого"), default));
        await Run(c => c.CancelQuoteAsync(ctx, q1, new CrmCancelInput("Клиент выбрал другую комплектацию"), default));
        var copy = await Crm(c => c.CopyQuoteAsync(ctx, q1, default));

        var a1 = await Crm(c => c.DealQuotesAsync(ctx, dealA1, default));
        Assert.True(a1.CanLink);
        Assert.Equal([copy, q1], a1.Quotes.Select(q => q.Id).OrderBy(id => id == q1));
        Assert.Equal("Cancelled", a1.Quotes.Single(q => q.Id == q1).Status);
        var number1 = a1.Quotes.Single(q => q.Id == q1).Number;
        Assert.Equal(
            ["created", "sent", "accepted", "cancelled"],
            a1.Events.Where(e => e.QuoteId == q1).OrderBy(e => e.At).Select(e => e.Kind));
        Assert.Equal("Клиент выбрал другую комплектацию", a1.Events.Single(e => e.QuoteId == q1 && e.Kind == "cancelled").Reason);
        Assert.Equal(number1, a1.Events.Single(e => e.QuoteId == copy && e.Kind == "created").Reason); // копия — от какого КП
        // Перенесённое КП: в карточке этой сделки его нет, в истории — то, что было, пока КП было здесь: привязка, выставление, перенос.
        Assert.Equal(["linked", "sent", "unlinked"], a1.Events.Where(e => e.QuoteId == q2).OrderBy(e => e.At).Select(e => e.Kind));
        Assert.Equal($"Перенесено из сделки «Куттер K 204 {s}» в сделку «Клипсатор {s}»", a1.Events.Single(e => e.QuoteId == q2 && e.Kind == "unlinked").Reason);
        Assert.All(a1.Events, e => Assert.Equal(head.Id, e.Actor?.Id));
        Assert.True(a1.Events.Zip(a1.Events.Skip(1)).All(p => p.First.At >= p.Second.At)); // новые — выше
        // Для привязки: КП клиента не из этой сделки, кроме отменённых, с их текущей сделкой.
        var candidate = Assert.Single(a1.Candidates);
        Assert.Equal((q2, dealA2), (candidate.Id, candidate.Deal?.Id));

        var a2 = await Crm(c => c.DealQuotesAsync(ctx, dealA2, default));
        Assert.Equal(q2, Assert.Single(a2.Quotes).Id);
        // Во второй сделке — перенос и то, что после него; создано КП было вне её.
        Assert.Equal(["linked", "rejected"], a2.Events.OrderBy(e => e.At).Select(e => e.Kind));
        Assert.Equal("Дорого", a2.Events.Single(e => e.Kind == "rejected").Reason);
        Assert.False((await Crm(c => c.DealQuotesAsync(stranger, dealA1, default))).CanLink);
        Assert.Empty((await Crm(c => c.DealQuotesAsync(ctx, dealB, default))).Quotes);
        await Assert.ThrowsAsync<FieldNotFoundException>(() => Crm(c => c.DealQuotesAsync(ctx, Guid.NewGuid(), default)));

        // Список КП: сделка в строке, поиск по названию сделки.
        var found = await Crm(c => c.SearchQuotesAsync(ctx, new CrmQuoteSearch($"клипсатор {s}", null, null, null, false, null, null, 1, 50), default));
        Assert.Equal((q2, dealA2), (Assert.Single(found.Items).Id, found.Items[0].Deal?.Id));

        // Удалили сделку — КП остаётся без сделки, журнал КП не трогается.
        await Run(c => c.DeleteDealAsync(ctx, dealA2, default));
        Assert.Null((await Crm(c => c.GetQuoteAsync(ctx, q2, default))).Deal);
        Assert.Equal(2, (await Crm(c => c.GetQuoteAsync(ctx, q2, default))).Changes.Count(ch => ch.Action == CrmChanges.Deal));
        Assert.Equal(["linked", "sent", "unlinked"], (await Crm(c => c.DealQuotesAsync(ctx, dealA1, default))).Events.Where(e => e.QuoteId == q2).OrderBy(e => e.At).Select(e => e.Kind));
    }
}
