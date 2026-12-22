using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Procurement;
using OneBase.Application.Procurement.Process;

namespace OneBase.Application.Crm;

/// <summary>
/// Предоплата клиента за запчасти сервисной заявки — для этапа оплаты процесса «Запчасти»: гарантия — не нужна; платная — КП принято
/// клиентом, не устарело и внесена предоплата по КП (как условие заказа у поставщика в сервисном цикле — ServiceFlow.Orderable).
/// </summary>
public sealed class ServiceProcurementPayment(IAppDbContext db, ServiceTicketSync sync) : IProcurementServicePayment
{
    public async Task<(bool Paid, string Text)> PrepaidAsync(Guid ticketId, CancellationToken ct)
    {
        var ticket = await db.CrmServiceTickets.FirstOrDefaultAsync(t => t.Id == ticketId, ct);
        if (ticket is null)
        {
            return (false, "сервисная заявка не найдена");
        }

        var f = await sync.FactsAsync(ticket, ct);
        if (f.Warranty == true)
        {
            return (true, $"сервисная заявка №{ticket.Number}: гарантия — предоплата клиента не требуется");
        }

        if (f.Warranty is null)
        {
            return (false, $"сервисная заявка №{ticket.Number}: ждём решения сервиса — гарантия или платный ремонт");
        }

        if (f.Quote != ServiceQuoteState.Accepted)
        {
            return (false, $"сервисная заявка №{ticket.Number}: ждём согласования КП клиентом");
        }

        if (f.QuoteOutdated)
        {
            return (false, $"сервисная заявка №{ticket.Number}: КП устарело — сервис согласует новую редакцию");
        }

        return ServiceFlow.Orderable(f)
            ? (true, $"сервисная заявка №{ticket.Number}: предоплата по КП получена ({ProcurementRules.Money(f.Paid)} из {ProcurementRules.Money(f.Required)})")
            : (false, $"сервисная заявка №{ticket.Number}: ждём предоплату по КП — получено {ProcurementRules.Money(f.Paid)} из {ProcurementRules.Money(f.Required)}");
    }
}
