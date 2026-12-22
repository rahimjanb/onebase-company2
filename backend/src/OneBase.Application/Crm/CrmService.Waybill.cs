using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Finance;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// Накладная по продаже: всё — из уже проведённой продажи, ничего не записывается. Поставщик — реквизиты из «CRM → Настройки КП» (те же, что
/// в шапке КП); покупатель — юридическое название, ИНН и адрес клиента; расчётный счёт и МФО — из контрагента 1С с тем же ИНН (счёт в сумах,
/// иначе первый). Позиции — строки продажи по порядку: цена и сумма с НДС, стоимость поставки — без НДС по ставке настроек КП.
/// Отменённая продажа накладной не даёт.
/// </summary>
public sealed partial class CrmService
{
    public async Task<CrmWaybill> WaybillAsync(Guid saleDocumentId, CancellationToken ct)
    {
        var doc = await db.CrmSaleDocuments.AsNoTracking().IgnoreQueryFilters().Where(d => d.Id == saleDocumentId).Select(d => new
        {
            d.Number,
            d.Date,
            d.Status,
            d.Client!.Name,
            d.Client.LegalName,
            d.Client.Inn,
            d.Client.Address,
            ClientManager = d.Client.Manager == null ? null : d.Client.Manager.FullName,
            Lines = d.Lines.OrderBy(l => l.LineNo).Select(l => new
            {
                l.Article, l.Quantity, l.Unit, l.Price, l.Amount, Manager = l.Manager == null ? null : l.Manager.FullName,
            }).ToList(),
        }).FirstOrDefaultAsync(ct) ?? throw new FieldNotFoundException("Продажа не найдена.");
        if (doc.Status == CrmSaleDocumentStatus.Cancelled)
        {
            throw new FieldConflictException("Продажа отменена — накладная по ней не формируется.");
        }

        var settings = await db.CrmQuoteSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1, ct) ?? new CrmQuoteSettings();
        var supplier = new CrmWaybillParty(WaybillText(settings.SupplierName), WaybillText(settings.LegalAddress) ?? WaybillText(settings.OfficeAddress), WaybillText(settings.Inn),
            WaybillText(settings.BankAccount), WaybillText(settings.Mfo));

        var inn = WaybillText(doc.Inn);
        var counterparty = inn is null
            ? null
            : await db.OneCCounterparties.AsNoTracking().Where(c => c.Inn == inn && !c.IsDeleted && !c.IsGroup).OrderByDescending(c => c.ImportedAt)
                .Select(c => new { c.FullName, c.Address, c.BankAccounts }).FirstOrDefaultAsync(ct);
        var bank = WaybillBank(counterparty?.BankAccounts);
        var buyer = new CrmWaybillParty(WaybillText(doc.LegalName) ?? WaybillText(counterparty?.FullName) ?? doc.Name, WaybillText(doc.Address) ?? WaybillText(counterparty?.Address), inn,
            WaybillText(bank?.Account), WaybillText(bank?.Mfo));

        var vat = settings.VatPercent;
        var lines = doc.Lines.Select((l, i) => new CrmWaybillLine(i + 1, l.Article, WaybillText(l.Unit) ?? CrmWaybillMath.DefaultUnit, l.Quantity, l.Price, l.Amount,
            CrmWaybillMath.WithoutVat(l.Amount, vat))).ToList();
        var sellers = doc.Lines.Select(l => l.Manager).OfType<string>().Distinct().ToList();
        var seller = sellers.Count > 0 ? string.Join(", ", sellers) : doc.ClientManager;
        return new CrmWaybill(doc.Number, doc.Date, supplier, buyer, lines, vat, seller);
    }

    private sealed record WaybillBankAccount(string? Account, string? Mfo, string? Bank, string? Currency);

    /// <summary>Банковский счёт контрагента 1С для накладной: в сумах, иначе первый; данные не читаются — без счёта.</summary>
    private static WaybillBankAccount? WaybillBank(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var accounts = JsonSerializer.Deserialize<List<WaybillBankAccount>>(json, OneCFormat.Json) ?? [];
            var usable = accounts.Where(a => !string.IsNullOrWhiteSpace(a.Account)).ToList();
            return usable.FirstOrDefault(a => string.Equals(a.Currency, "UZS", StringComparison.OrdinalIgnoreCase)) ?? usable.FirstOrDefault();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? WaybillText(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
