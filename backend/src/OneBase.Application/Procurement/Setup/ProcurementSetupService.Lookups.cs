using Microsoft.EntityFrameworkCore;
using OneBase.Application.Procurement.Process;

namespace OneBase.Application.Procurement.Setup;

/// <summary>Имена клиентов и поставщиков по id: в условиях процесса и правилах согласования хранится только id.</summary>
public sealed record ProcurementSetupNamesInput(List<Guid>? Clients, List<Guid>? Suppliers);

public sealed record ProcurementSetupNames(Dictionary<Guid, string> Clients, Dictionary<Guid, string> Suppliers);

/// <summary>
/// Справочники экранов настроек: поиск клиента и поставщика (первые 20) и их имена по id. Нужны всем, кто настраивает закупки, — даже без
/// права открывать раздел «Заявки» (например, финансист с правом условий оплаты), поэтому не берутся из справочников процесса заявки.
/// </summary>
public sealed partial class ProcurementSetupService
{
    private const int LookupSize = 20;
    private const int NamesMax = 200;

    /// <summary>Клиенты CRM (без архивных) по названию, юр. названию, ИНН или телефону.</summary>
    public async Task<List<ProcurementLookup>> ClientLookupAsync(ProcurementSetupContext ctx, string? search, CancellationToken ct)
    {
        NeedRead(ctx);
        var q = db.CrmClients.AsNoTracking().Where(c => c.ArchivedAt == null);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim().ToLower();
            q = q.Where(c => c.Name.ToLower().Contains(text) || (c.LegalName != null && c.LegalName.ToLower().Contains(text))
                             || (c.Inn != null && c.Inn.Contains(text)) || (c.Phone != null && c.Phone.Contains(text)));
        }

        return await q.OrderBy(c => c.Name).Take(LookupSize).Select(c => new ProcurementLookup(c.Id, c.Name, c.Phone)).ToListAsync(ct);
    }

    /// <summary>Действующие поставщики по названию или ИНН.</summary>
    public async Task<List<ProcurementLookup>> SupplierLookupAsync(ProcurementSetupContext ctx, string? search, CancellationToken ct)
    {
        NeedRead(ctx);
        var q = db.ProcurementSuppliers.AsNoTracking().Where(s => s.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim().ToLower();
            q = q.Where(s => s.Name.ToLower().Contains(text) || (s.Inn != null && s.Inn.Contains(text)));
        }

        return await q.OrderBy(s => s.Name).Take(LookupSize).Select(s => new ProcurementLookup(s.Id, s.Name, s.Inn)).ToListAsync(ct);
    }

    /// <summary>Имена по id (не больше 200 каждого вида); архивные и отключённые тоже — их id могли сохранить раньше.</summary>
    public async Task<ProcurementSetupNames> NamesAsync(ProcurementSetupContext ctx, ProcurementSetupNamesInput input, CancellationToken ct)
    {
        NeedRead(ctx);
        var clients = (input.Clients ?? []).Distinct().Take(NamesMax).ToList();
        var suppliers = (input.Suppliers ?? []).Distinct().Take(NamesMax).ToList();
        return new ProcurementSetupNames(
            clients.Count == 0 ? [] : await db.CrmClients.AsNoTracking().Where(c => clients.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct),
            suppliers.Count == 0
                ? []
                : await db.ProcurementSuppliers.AsNoTracking().Where(s => suppliers.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct));
    }
}
