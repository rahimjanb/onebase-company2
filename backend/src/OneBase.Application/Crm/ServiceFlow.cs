using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>Состояние КП по заявке для статуса: нет, черновик, выставлено клиенту, принято, отказ.</summary>
public enum ServiceQuoteState
{
    None,
    Draft,
    Sent,
    Accepted,
    Rejected,
}

/// <summary>
/// Запчасть заявки для статуса (только строки карточкой склада, не отменённые): нужно, выдано, в резерве под заявку (ещё не выдано),
/// заказано у поставщика и не поступило, передана ли в снабжение, известна ли цена поставщика (предложение или заказ), поступало ли
/// что-то от поставщика.
/// </summary>
public sealed record ServicePartFacts(decimal Quantity, decimal Issued, decimal Reserved, decimal OnOrder, bool Sent, bool Priced, bool Arrived)
{
    /// <summary>Ещё выдать.</summary>
    public decimal Outstanding => Math.Max(0, Quantity - Issued);

    /// <summary>Не хватает: ещё выдать минус резерв под заявку.</summary>
    public decimal Missing => Math.Max(0, Outstanding - Reserved);
}

/// <summary>
/// Факты заявки, по которым вычисляется статус: текущий статус, инженер, дата выезда в заявке, проведённые и запланированные выезды,
/// диагноз и решение по гарантии, отмечен ли ремонт, запчасти; для платной — КП, сколько нужно оплатить до выдачи и сколько оплачено
/// (наличные у инженера и проведённые, за вычетом возвратов), устарело ли КП (в заявке есть запчасти сверх КП — нужна новая редакция),
/// указана ли в диагнозе стоимость работ по ремонту.
/// </summary>
public sealed record ServiceFacts(
    CrmServiceStatus Current,
    bool HasEngineer,
    bool HasPlannedDate,
    int DoneVisits,
    int PlannedVisits,
    bool Diagnosed,
    bool? Warranty,
    bool Repaired,
    IReadOnlyList<ServicePartFacts> Parts,
    ServiceQuoteState Quote = ServiceQuoteState.None,
    decimal Required = 0,
    decimal Paid = 0,
    bool QuoteOutdated = false,
    bool RepairPriced = false);

/// <summary>
/// Статус сервисной заявки по фактам — не выбирается вручную. Порядок: закрытая остаётся закрытой; ремонт отмечен — «ремонт завершён»; до
/// диагноза — по выездам (новая, назначен инженер, запланирован выезд, в работе, ожидает повторного выезда); после диагноза платная заявка
/// сначала проходит КП (ожидает инвойс, если цены поставщика ещё нет; КП выставлено; принято; КП устарело — снова «диагностика завершена»)
/// и оплату, затем у всех — запчасти: всё в резерве — готово к выдаче (оплаты не хватает — запчасти поступили / ожидает оплаты),
/// недостающее заказано — ожидает поступления, передано в снабжение без заказа — гарантия: ожидает инвойс, платная: КП согласовано /
/// оплачено (ждём заказа); всё выдано — запчасти выданы; запланирован выезд — ожидает повторного выезда.
/// </summary>
public static class ServiceFlow
{
    public static CrmServiceStatus Status(ServiceFacts f)
    {
        if (f.Current is CrmServiceStatus.Done or CrmServiceStatus.Cancelled)
        {
            return f.Current;
        }

        if (f.Repaired)
        {
            return CrmServiceStatus.Repaired;
        }

        var revisit = f.PlannedVisits > 0;
        if (!f.Diagnosed)
        {
            // «Ждём запчасти», поставленное вручную до полного цикла (у заявки нет запчастей карточкой склада), сохраняется.
            if (f.Current == CrmServiceStatus.WaitingParts && f.Parts.Count == 0)
            {
                return CrmServiceStatus.WaitingParts;
            }

            if (f.DoneVisits == 0)
            {
                return revisit || f.HasPlannedDate ? CrmServiceStatus.Planned : f.HasEngineer ? CrmServiceStatus.Assigned : CrmServiceStatus.New;
            }

            return revisit ? CrmServiceStatus.AwaitingRevisit : CrmServiceStatus.InProgress;
        }

        var open = f.Parts.Where(p => p.Outstanding > 0).ToList();
        var paidFlow = f.Warranty == false;
        if (paidFlow && (f.Quote != ServiceQuoteState.Accepted || f.QuoteOutdated))
        {
            if (f.Quote == ServiceQuoteState.Sent && !f.QuoteOutdated)
            {
                return CrmServiceStatus.QuoteSent;
            }

            if (open.Any(p => p.Missing > 0 && p.Sent && !p.Priced))
            {
                return CrmServiceStatus.AwaitingInvoice;
            }

            return revisit ? CrmServiceStatus.AwaitingRevisit : CrmServiceStatus.Diagnosed;
        }

        var payOk = !paidFlow || f.Paid >= f.Required;
        if (open.Count > 0)
        {
            var missing = open.Where(p => p.Missing > 0).ToList();
            if (missing.Count == 0)
            {
                return payOk ? CrmServiceStatus.ReadyToIssue : open.Any(p => p.Arrived) ? CrmServiceStatus.PartsArrived : CrmServiceStatus.AwaitingPayment;
            }

            if (!payOk)
            {
                return CrmServiceStatus.AwaitingPayment;
            }

            if (missing.Any(p => !p.Sent))
            {
                // Недостающее ещё не передано в снабжение — следующий шаг за инженером.
                return paidFlow ? f.Paid > 0 ? CrmServiceStatus.Paid : CrmServiceStatus.QuoteAccepted : CrmServiceStatus.Diagnosed;
            }

            if (missing.All(p => p.OnOrder >= p.Missing))
            {
                return CrmServiceStatus.WaitingParts;
            }

            // Недостающее у снабжения, ещё не заказано: гарантия — ожидает инвойс; платная — цены уже в согласованном КП, ждём заказа.
            return paidFlow ? f.Paid > 0 ? CrmServiceStatus.Paid : CrmServiceStatus.QuoteAccepted : CrmServiceStatus.AwaitingInvoice;
        }

        if (revisit)
        {
            return CrmServiceStatus.AwaitingRevisit;
        }

        if (f.Parts.Any(p => p.Issued > 0))
        {
            return CrmServiceStatus.PartsIssued;
        }

        if (!paidFlow)
        {
            return CrmServiceStatus.Diagnosed;
        }

        return !payOk ? CrmServiceStatus.AwaitingPayment : f.Paid > 0 ? CrmServiceStatus.Paid : CrmServiceStatus.QuoteAccepted;
    }

    /// <summary>
    /// Можно ли заказывать недостающее у поставщика: гарантия — сразу после диагноза; платная — КП согласовано (и не устарело) и внесена
    /// предоплата по КП.
    /// </summary>
    public static bool Orderable(ServiceFacts f) =>
        f.Warranty == true || (f.Warranty == false && f.Quote == ServiceQuoteState.Accepted && !f.QuoteOutdated && f.Paid >= f.Required);

    /// <summary>
    /// Что мешает выполнить заявку: невыданные запчасти, запланированный выезд; у платной — стоимость работ по ремонту не согласована с
    /// клиентом (нет принятого КП) или КП устарело (запчасти изменились после согласования). Пусто — можно закрывать.
    /// </summary>
    public static IReadOnlyList<string> CompletionProblems(ServiceFacts f)
    {
        var problems = new List<string>();
        if (f.Warranty == false && f.RepairPriced && f.Quote != ServiceQuoteState.Accepted)
        {
            problems.Add("стоимость работ по ремонту не согласована с клиентом — согласуйте КП или уберите стоимость работ в диагнозе");
        }

        if (f.Warranty == false && f.Quote == ServiceQuoteState.Accepted && f.QuoteOutdated)
        {
            problems.Add("запчасти изменились после согласования КП — соберите новую редакцию и согласуйте её с клиентом");
        }

        var open = f.Parts.Count(p => p.Outstanding > 0);
        if (open > 0)
        {
            problems.Add($"не выданы запчасти ({open} поз.) — выдайте их или отмените ненужные строки");
        }

        if (f.PlannedVisits > 0)
        {
            problems.Add("есть запланированный выезд — проведите его или удалите");
        }

        return problems;
    }

    public static string Label(CrmServiceStatus status) => status switch
    {
        CrmServiceStatus.New => "Новая",
        CrmServiceStatus.Assigned => "Назначен инженер",
        CrmServiceStatus.Planned => "Запланирован выезд",
        CrmServiceStatus.InProgress => "В работе",
        CrmServiceStatus.Diagnosed => "Диагностика завершена",
        CrmServiceStatus.QuoteSent => "Ожидает согласования КП",
        CrmServiceStatus.QuoteAccepted => "КП согласовано",
        CrmServiceStatus.AwaitingPayment => "Ожидает оплаты",
        CrmServiceStatus.Paid => "Оплачено",
        CrmServiceStatus.AwaitingInvoice => "Ожидает инвойс",
        CrmServiceStatus.WaitingParts => "Ожидает поступления запчастей",
        CrmServiceStatus.PartsArrived => "Запчасти поступили",
        CrmServiceStatus.ReadyToIssue => "Готово к выдаче",
        CrmServiceStatus.PartsIssued => "Запчасти выданы",
        CrmServiceStatus.AwaitingRevisit => "Ожидает повторного выезда",
        CrmServiceStatus.Repaired => "Ремонт завершён",
        CrmServiceStatus.Done => "Выполнена",
        CrmServiceStatus.Cancelled => "Отменена",
        _ => status.ToString(),
    };
}
