using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Workflow;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Procurement.Process;

/// <summary>
/// Тип закупки для формы заявки: базовый вид, обязательные поля (коды каталога), можно ли гарантию; Ready — процесс опубликован, заявку
/// можно отправить.
/// </summary>
public sealed record ProcurementTypeOption(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    ProcurementRequestKind BaseKind,
    IReadOnlyList<string> RequiredFields,
    bool WarrantyAllowed,
    bool Ready);

/// <summary>Строка справочника для выбора: id, название, подсказка (телефон, серийный номер, должность).</summary>
public sealed record ProcurementLookup(Guid Id, string Name, string? Hint = null);

/// <summary>Значения фильтров списка заявок по процессу: типы, названия текущих этапов, ответственные текущих этапов.</summary>
public sealed record ProcurementProcessFilters(IReadOnlyList<ProcurementLookup> Types, IReadOnlyList<string> Steps, IReadOnlyList<ProcurementLookup> Responsible);

/// <summary>Справочники для формы и списка заявок по типам: типы, клиенты и их оборудование, поставщики, сотрудники, значения фильтров.</summary>
public sealed partial class ProcurementProcessService
{
    private const int LookupSize = 20;

    /// <summary>Действующие типы закупки (по порядку настроек) — для выбора в новой заявке.</summary>
    public async Task<List<ProcurementTypeOption>> TypesAsync(ProcurementContext ctx, CancellationToken ct)
    {
        RequireOpen(ctx);
        var rows = await db.ProcurementTypes.AsNoTracking().Where(t => t.IsActive && t.ArchivedAt == null).OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new
            {
                t.Id, t.Code, t.Name, t.Description, t.BaseKind, t.RequiredFields, t.WarrantyAllowed,
                Ready = db.WorkflowDefinitions.Any(d => d.Id == t.DefinitionId && d.IsActive && d.PublishedVersionId != null),
            })
            .ToListAsync(ct);
        return rows.Select(t => new ProcurementTypeOption(t.Id, t.Code, t.Name, t.Description, t.BaseKind, Codes(t.RequiredFields), t.WarrantyAllowed, t.Ready))
            .ToList();
    }

    /// <summary>Клиенты CRM (без архивных) по названию, юр. названию, ИНН или телефону — первые 20.</summary>
    public async Task<List<ProcurementLookup>> ClientsAsync(ProcurementContext ctx, string? search, CancellationToken ct)
    {
        RequireOpen(ctx);
        var q = db.CrmClients.AsNoTracking().Where(c => c.ArchivedAt == null);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim().ToLower();
            q = q.Where(c => c.Name.ToLower().Contains(text) || (c.LegalName != null && c.LegalName.ToLower().Contains(text))
                             || (c.Inn != null && c.Inn.Contains(text)) || (c.Phone != null && c.Phone.Contains(text)));
        }

        return await q.OrderBy(c => c.Name).Take(LookupSize).Select(c => new ProcurementLookup(c.Id, c.Name, c.Phone)).ToListAsync(ct);
    }

    /// <summary>Установленное оборудование клиента: производитель и модель, серийный номер и год.</summary>
    public async Task<List<ProcurementLookup>> EquipmentAsync(ProcurementContext ctx, Guid clientId, CancellationToken ct)
    {
        RequireOpen(ctx);
        return await db.CrmEquipment.AsNoTracking().Where(e => e.ClientId == clientId).OrderByDescending(e => e.InUse).ThenBy(e => e.Model)
            .Select(e => new ProcurementLookup(e.Id, (e.Manufacturer != null ? e.Manufacturer.Name + " " : "") + e.Model,
                e.SerialNumber != null ? (e.Year != null ? e.SerialNumber + " · " + e.Year : e.SerialNumber) : e.Year != null ? e.Year.ToString() : null))
            .ToListAsync(ct);
    }

    /// <summary>Действующие поставщики по названию или ИНН — первые 20.</summary>
    public async Task<List<ProcurementLookup>> SuppliersAsync(ProcurementContext ctx, string? search, CancellationToken ct)
    {
        RequireOpen(ctx);
        var q = db.ProcurementSuppliers.AsNoTracking().Where(s => s.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim().ToLower();
            q = q.Where(s => s.Name.ToLower().Contains(text) || (s.Inn != null && s.Inn.Contains(text)));
        }

        return await q.OrderBy(s => s.Name).Take(LookupSize).Select(s => new ProcurementLookup(s.Id, s.Name, s.Inn)).ToListAsync(ct);
    }

    /// <summary>Действующие сотрудники по имени — для смены исполнителя этапа (первые 20; должность и отдел — подсказкой).</summary>
    public async Task<List<ProcurementLookup>> UsersAsync(ProcurementContext ctx, string? search, CancellationToken ct)
    {
        RequireOpen(ctx);
        var q = db.Users.AsNoTracking().Where(u => u.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim().ToLower();
            q = q.Where(u => u.FullName.ToLower().Contains(text));
        }

        var rows = await q.OrderBy(u => u.FullName).Take(LookupSize)
            .Select(u => new { u.Id, u.FullName, u.Position, Department = u.Department == null ? null : u.Department.Name })
            .ToListAsync(ct);
        return rows.Select(u => new ProcurementLookup(u.Id, u.FullName,
            string.Join(" · ", new[] { u.Position, u.Department }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } hint ? hint : null)).ToList();
    }

    /// <summary>
    /// Значения фильтров «по процессу»: типы — всем; названия текущих этапов и их ответственные — тем, кто видит заявки всех отделов
    /// (снабжение, директор), остальным пусто.
    /// </summary>
    public async Task<ProcurementProcessFilters> FiltersAsync(ProcurementContext ctx, CancellationToken ct)
    {
        RequireOpen(ctx);
        var types = await db.ProcurementTypes.AsNoTracking().OrderBy(t => t.ArchivedAt != null).ThenBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new ProcurementLookup(t.Id, t.Name, t.ArchivedAt != null ? "архив" : null)).ToListAsync(ct);
        if (!(ctx.ReadsAll || ctx.IsDirector))
        {
            return new ProcurementProcessFilters(types, [], []);
        }

        var steps = db.WorkflowSteps.AsNoTracking().Where(s => s.Status == WorkflowStepStatus.Active
                                                               && db.WorkflowInstances.Any(i => i.Id == s.InstanceId && i.Subject == Subject && i.Status == WorkflowInstanceStatus.Running));
        var names = await steps.Select(s => s.Name).Distinct().OrderBy(n => n).ToListAsync(ct);
        var ids = await db.WorkflowAssignments.AsNoTracking().Where(a => a.Status == WorkflowAssignmentStatus.Active && steps.Any(s => s.Id == a.StepId))
            .Select(a => a.UserId).Distinct().ToListAsync(ct);
        var people = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).OrderBy(u => u.FullName)
            .Select(u => new ProcurementLookup(u.Id, u.FullName, null)).ToListAsync(ct);
        return new ProcurementProcessFilters(types, names, people);
    }

    private static List<string> Codes(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, WorkflowGraph.Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
