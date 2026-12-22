using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Security;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Application.FinanceAgent;

/// <summary>
/// Кто действует в «AI-финансисте» и к каким юрлицам у него доступ. Управляющий (finagent.manage) видит все активные юрлица с уровнем
/// «подтверждать»; остальные — только юрлица из своей строки доступа. Подтверждать операции — ещё и право finagent.approve.
/// Справочники ДДС (статьи, правила, счета, пороги) — право «Финансы: план» (finance.plan); прогноз из CRM, отгрузок и кредитов в ДДС —
/// право «Финансы» (finance.read).
/// </summary>
public sealed record FinanceAgentActor(
    Guid UserId,
    string Name,
    bool CanUse,
    bool CanApprove,
    bool CanManage,
    IReadOnlyDictionary<Guid, FinanceLegalEntityAccessLevel> Entities,
    bool CanPlan = false,
    bool CanReadFinance = false)
{
    public bool Can(Guid legalEntityId, FinanceLegalEntityAccessLevel level) =>
        Entities.TryGetValue(legalEntityId, out var have) && have >= level && (level != FinanceLegalEntityAccessLevel.Approve || CanApprove);

    /// <summary>Юрлица, куда сотрудник может присылать документы.</summary>
    public IEnumerable<Guid> SubmitEntities => CanUse ? Entities.Where(e => e.Value >= FinanceLegalEntityAccessLevel.Submit).Select(e => e.Key) : [];
}

public static class FinanceAgentAccess
{
    /// <summary>Сотрудник и его доступ; null — пользователя нет или он отключён.</summary>
    public static async Task<FinanceAgentActor?> FinanceAgentActorAsync(this IAppDbContext db, Guid userId, CancellationToken ct)
    {
        var permissions = await db.EffectivePermissionsAsync(userId, ct);
        if (permissions is null)
        {
            return null;
        }

        var name = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.FullName).FirstAsync(ct);
        var manage = permissions.Contains(Permissions.FinAgentManage);
        var use = manage || permissions.Contains(Permissions.FinAgentUse);
        var approve = manage || permissions.Contains(Permissions.FinAgentApprove);
        Dictionary<Guid, FinanceLegalEntityAccessLevel> entities;
        if (manage)
        {
            entities = await db.FinanceLegalEntities.AsNoTracking().Where(e => e.Active)
                .ToDictionaryAsync(e => e.Id, _ => FinanceLegalEntityAccessLevel.Approve, ct);
        }
        else if (use)
        {
            entities = await db.FinanceLegalEntityAccess.AsNoTracking()
                .Where(a => a.UserId == userId && a.LegalEntity!.Active)
                .ToDictionaryAsync(a => a.LegalEntityId, a => a.Level, ct);
        }
        else
        {
            entities = [];
        }

        return new FinanceAgentActor(userId, name, use, approve, manage, entities, permissions.Contains(Permissions.FinancePlan),
            permissions.Contains(Permissions.FinanceRead));
    }

    public static string LevelCode(FinanceLegalEntityAccessLevel level) => level.ToString().ToLowerInvariant();

    public static FinanceLegalEntityAccessLevel? ParseLevel(string? value) =>
        Enum.TryParse<FinanceLegalEntityAccessLevel>(value?.Trim(), true, out var level) && Enum.IsDefined(level) ? level : null;
}
