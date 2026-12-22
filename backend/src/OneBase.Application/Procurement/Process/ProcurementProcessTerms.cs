using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Procurement.Setup;
using OneBase.Application.Workflow;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Procurement.Process;

public sealed record ProcurementTermsPart(decimal? Percent, decimal? Amount, string Base, int OffsetDays, string? Note);

/// <summary>Шаблон условий оплаты, закреплённый в заявке: части, вид дней, валюта, краткое описание.</summary>
public sealed record ProcurementTermsTemplate(Guid Id, string Name, string Party, string? Currency, string DayKind, bool Individual, string Summary,
    List<ProcurementTermsPart> Parts)
{
    /// <summary>Ключи частей для графика (номер части в исходных условиях); пусто — по порядку. В снимок заявки не пишется.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<string>? Keys { get; init; }

    /// <summary>Части до поставки (от согласования, заказа или счёта) — это предоплата.</summary>
    public static readonly IReadOnlySet<string> PrepaymentBases = new HashSet<string>
    {
        nameof(ProcurementPaymentBase.Approval), nameof(ProcurementPaymentBase.OrderDate), nameof(ProcurementPaymentBase.InvoiceDate),
    };

    public bool HasPrepayment => Parts.Any(p => PrepaymentBases.Contains(p.Base));

    /// <summary>Процент предоплаты по частям-процентам; null — частей-процентов до поставки нет.</summary>
    public decimal? PrepaymentPercent =>
        Parts.Where(p => PrepaymentBases.Contains(p.Base) && p.Percent is not null).Select(p => p.Percent!.Value).DefaultIfEmpty().Sum() is var sum && sum > 0 ? sum : null;
}

/// <summary>Правила клиента на момент запуска (procurement.ClientTerms).</summary>
public sealed record ProcurementClientRules(bool? RequirePrepayment, decimal? PrepaymentPercent, bool AllowWithoutPrepayment, bool WarrantyWithoutPrepayment,
    decimal? MinOrderAmount, decimal? DebtLimit, bool Overrides);

/// <summary>
/// Условия, закреплённые в заявке при запуске процесса (Requests.TermsSnapshot): поставщику (шаблон поставщика, а без него — типа),
/// клиенту (шаблон клиента, если его правила главнее типа; гарантия — гарантийный шаблон типа; иначе — шаблон типа), правила клиента.
/// Правка настроек после запуска заявку не меняет.
/// </summary>
public sealed record ProcurementTermsSnapshot(ProcurementTermsTemplate? Supplier, ProcurementTermsTemplate? Client, ProcurementClientRules? ClientRules, bool Warranty,
    DateTimeOffset TakenAt)
{
    public string Serialize() => JsonSerializer.Serialize(this, WorkflowGraph.Json);

    public static ProcurementTermsSnapshot? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ProcurementTermsSnapshot>(json, WorkflowGraph.Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Нужна ли предоплата клиента и сколько процентов: нет клиента или предоплату пропустило правило — нет; гарантия — нет, если клиенту
    /// гарантия без предоплаты (по умолчанию так); клиенту можно без предоплаты — нет; правила клиента главнее (или шаблона нет) — их
    /// «требовать предоплату»; иначе — есть ли в шаблоне клиента части до поставки.
    /// </summary>
    public (bool Required, decimal Percent) ClientPrepayment(bool hasClient, bool skipped)
    {
        var rules = ClientRules;
        if (!hasClient || skipped || (Warranty && (rules?.WarrantyWithoutPrepayment ?? true)) || rules?.AllowWithoutPrepayment == true)
        {
            return (false, 0);
        }

        var rulesFirst = rules is not null && (rules.Overrides || Client is null);
        if (rulesFirst && rules!.RequirePrepayment is { } required)
        {
            return required ? (true, rules.PrepaymentPercent ?? Client?.PrepaymentPercent ?? 100) : (false, 0);
        }

        if (Client?.HasPrepayment == true)
        {
            return (true, (rulesFirst ? rules!.PrepaymentPercent : null) ?? Client.PrepaymentPercent ?? 100);
        }

        return rules?.RequirePrepayment == true ? (true, rules.PrepaymentPercent ?? 100) : (false, 0);
    }
}

public static class ProcurementProcessTerms
{
    /// <summary>Снимок условий для заявки типа (при запуске процесса).</summary>
    public static async Task<ProcurementTermsSnapshot> BuildAsync(IAppDbContext db, ProcurementRequest r, ProcurementType type, DateTimeOffset now, CancellationToken ct)
    {
        var supplierTerm = r.SupplierId is { } supplierId
            ? await db.ProcurementSuppliers.AsNoTracking().Where(s => s.Id == supplierId).Select(s => s.PaymentTermId).FirstOrDefaultAsync(ct)
            : null;
        supplierTerm ??= type.SupplierTermId;
        var rules = r.ClientId is { } clientId ? await db.ProcurementClientTerms.AsNoTracking().FirstOrDefaultAsync(c => c.ClientId == clientId, ct) : null;
        var clientTerm = r.ClientId is null ? null
            : rules is { Overrides: true, PaymentTermId: { } own } ? own
            : r.Warranty && type.WarrantyClientTermId is { } warranty ? warranty
            : type.ClientTermId;
        var ids = new[] { supplierTerm, clientTerm }.Where(x => x is not null).Select(x => x!.Value).Distinct().ToList();
        var terms = await db.ProcurementPaymentTerms.AsNoTracking().Include(t => t.Parts).Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        return new ProcurementTermsSnapshot(
            supplierTerm is { } s && terms.TryGetValue(s, out var st) ? Template(st) : null,
            clientTerm is { } c && terms.TryGetValue(c, out var cl) ? Template(cl) : null,
            rules is null ? null : new ProcurementClientRules(rules.RequirePrepayment, rules.PrepaymentPercent, rules.AllowWithoutPrepayment, rules.WarrantyWithoutPrepayment,
                rules.MinOrderAmount, rules.DebtLimit, rules.Overrides),
            r.Warranty, now);
    }

    public static ProcurementTermsTemplate Template(ProcurementPaymentTerm t)
    {
        var parts = t.Parts.OrderBy(p => p.SortOrder).Select(p => new ProcurementTermsPart(p.Percent, p.Amount, p.Base.ToString(), p.OffsetDays, p.Note)).ToList();
        var summary = ProcurementSetupRules.TermSummary(new ProcurementTermInput(t.Name, t.Party.ToString(), t.Currency, t.DayKind.ToString(), t.Individual, t.Note,
            parts.Select(p => new ProcurementTermPartInput(p.Percent, p.Amount, p.Base, p.OffsetDays, p.Note)).ToList()));
        return new ProcurementTermsTemplate(t.Id, t.Name, t.Party.ToString(), t.Currency, t.DayKind.ToString(), t.Individual, summary, parts);
    }
}
