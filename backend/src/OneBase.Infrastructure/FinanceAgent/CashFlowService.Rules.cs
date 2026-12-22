using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.FinanceAgent;
using OneBase.Domain.Crm;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Infrastructure.FinanceAgent;

// Правила разнесения: список, создание и правка (с проверкой противоречий), включение, история, кандидаты по истории операций.
public sealed partial class CashFlowService
{
    public async Task<List<ClassificationRuleView>> RulesAsync(Guid userId, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var visible = Visible(actor);
        var rows = await db.ClassificationRules.AsNoTracking().Where(r => r.LegalEntityId == null || visible.Contains(r.LegalEntityId.Value))
            .OrderByDescending(r => r.Enabled).ThenByDescending(r => r.Priority).ThenBy(r => r.Item!.Name).ThenBy(r => r.CreatedAt)
            .Select(r => new
            {
                Rule = r,
                Entity = r.LegalEntity!.Name,
                Account = r.Account!.Name,
                Item = r.Item!.Name,
                r.Item.Kind,
                Project = r.Project!.Name,
                CreatedBy = r.CreatedBy!.FullName,
                Applied = db.CashFlowOperations.Count(o => o.RuleId == r.Id && o.ItemId == r.ItemId && o.DeletedAt == null),
            })
            .ToListAsync(ct);
        return rows.Select(x =>
        {
            var r = x.Rule;
            return new ClassificationRuleView(r.Id, r.LegalEntityId, r.LegalEntityId is null ? null : x.Entity, r.Direction is { } d ? Code(d) : null, r.AccountId,
                r.AccountId is null ? null : x.Account, r.CounterpartyInn, r.Counterparty, r.PurposeWords, r.ItemId, x.Item, r.ProjectId, r.ProjectId is null ? null : x.Project,
                r.Priority, r.Enabled, r.Note, x.Applied, CashFlowClassifier.Describe(Candidate(r, x.Item, x.Kind)), r.Version, r.CreatedAt, x.CreatedBy, r.UpdatedAt);
        }).ToList();
    }

    private static CashFlowRuleCandidate Candidate(ClassificationRule r, string itemName, CashFlowItemKind kind) =>
        new(r.Id, r.LegalEntityId, r.Direction, r.AccountId, r.CounterpartyInn, r.Counterparty, r.PurposeWords, r.ItemId, itemName, kind, r.ProjectId, r.Priority);

    public async Task<Guid> SaveRuleAsync(Guid userId, Guid? id, ClassificationRuleInput input, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        RequirePlan(actor);
        if (input.LegalEntityId is { } entityId)
        {
            Require(actor, entityId, FinanceLegalEntityAccessLevel.View);
        }

        ClassificationRule? rule = null;
        if (id is { } existing)
        {
            rule = await db.ClassificationRules.FirstOrDefaultAsync(r => r.Id == existing, ct) ?? throw new FieldNotFoundException("Правило не найдено.");
            if (rule.LegalEntityId is { } own)
            {
                Require(actor, own, FinanceLegalEntityAccessLevel.View);
            }

            CheckRuleVersion(rule, input.Version);
        }

        var direction = Parse<CashFlowDirection>(input.Direction, "Направление");
        var item = await db.CashFlowItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == input.ItemId, ct) ?? throw new FieldNotFoundException("Статья не найдена.");
        if (item.LegalEntityId is { } itemEntity && itemEntity != input.LegalEntityId)
        {
            throw new FieldValidationException($"Статья «{item.Name}» — только для своего юрлица: укажите это юрлицо в правиле.");
        }

        if (!item.Active && rule?.ItemId != item.Id)
        {
            throw new FieldValidationException($"Статья «{item.Name}» выключена.");
        }

        if (direction is { } d && !CashFlowClassifier.Fits(item.Kind, d))
        {
            throw new FieldValidationException($"Статья «{item.Name}» не подходит к {(d == CashFlowDirection.In ? "поступлениям" : "списаниям")}.");
        }

        if (input.AccountId is { } accountId)
        {
            var accountEntity = await db.FinanceBankAccounts.AsNoTracking().Where(a => a.Id == accountId).Select(a => (Guid?)a.LegalEntityId).FirstOrDefaultAsync(ct)
                                ?? throw new FieldNotFoundException("Счёт не найден.");
            if (accountEntity != input.LegalEntityId)
            {
                throw new FieldValidationException("Правило со счётом — только для юрлица этого счёта: укажите его юрлицо.");
            }
        }

        if (input.ProjectId is { } projectId && projectId != rule?.ProjectId
            && !await db.CrmDictionary.AnyAsync(p => p.Id == projectId && p.Kind == CrmDictionaryKind.Direction && p.IsActive, ct))
        {
            throw new FieldValidationException("Проект (направление) не найден.");
        }

        var inn = InnOf(input.CounterpartyInn);
        var counterparty = Optional(input.Counterparty, 200, "Контрагент");
        if (counterparty is not null && CashFlowText.CounterpartyKey(counterparty).Length == 0)
        {
            throw new FieldValidationException("Контрагент: укажите название, а не только правовую форму.");
        }

        var words = CashFlowText.Words(input.PurposeWords) is { Count: > 0 } list ? string.Join(' ', list) : null;
        if (words is { Length: > 500 })
        {
            throw new FieldValidationException("Слова назначения: не длиннее 500 символов.");
        }

        if (inn is null && counterparty is null && words is null)
        {
            throw new FieldValidationException("Правило без ИНН, контрагента и слов назначения слишком общее — укажите хотя бы одно условие.");
        }

        if (input.Priority is < -1000 or > 1000)
        {
            throw new FieldValidationException("Приоритет — от −1000 до 1000.");
        }

        var creating = rule is null;
        rule ??= new ClassificationRule { CreatedById = userId, CreatedAt = Now };
        rule.LegalEntityId = input.LegalEntityId;
        rule.Direction = direction;
        rule.AccountId = input.AccountId;
        rule.CounterpartyInn = inn;
        rule.Counterparty = counterparty;
        rule.PurposeWords = words;
        rule.ItemId = item.Id;
        rule.ProjectId = input.ProjectId;
        rule.Priority = input.Priority;
        rule.Enabled = input.Enabled;
        rule.Note = Optional(input.Note, 1000, "Примечание");
        rule.UpdatedById = userId;
        if (rule.Enabled)
        {
            await CheckRuleConflictAsync(rule, item.Name, ct);
        }

        if (creating)
        {
            db.ClassificationRules.Add(rule);
        }
        else
        {
            rule.Version++;
            rule.UpdatedAt = Now;
        }

        RuleChange(rule, userId, creating ? "created" : "updated", item.Name);
        await SaveRuleChangesAsync(ct);
        await AuditAsync(userId, creating ? "cashflow.rule.created" : "cashflow.rule.updated", nameof(ClassificationRule), rule.Id,
            new { rule.Counterparty, rule.CounterpartyInn, rule.PurposeWords, Item = item.Name, rule.Priority, rule.Enabled }, ct);
        return rule.Id;
    }

    public async Task SetRuleEnabledAsync(Guid userId, Guid id, bool enabled, int version, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        RequirePlan(actor);
        var rule = await db.ClassificationRules.Include(r => r.Item).FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new FieldNotFoundException("Правило не найдено.");
        if (rule.LegalEntityId is { } own)
        {
            Require(actor, own, FinanceLegalEntityAccessLevel.View);
        }

        CheckRuleVersion(rule, version);
        if (rule.Enabled == enabled)
        {
            return;
        }

        if (enabled)
        {
            if (!rule.Item!.Active)
            {
                throw new FieldValidationException($"Статья «{rule.Item.Name}» выключена — правило не включить.");
            }

            await CheckRuleConflictAsync(rule, rule.Item.Name, ct);
        }

        rule.Enabled = enabled;
        rule.UpdatedById = userId;
        rule.Version++;
        rule.UpdatedAt = Now;
        RuleChange(rule, userId, enabled ? "enabled" : "disabled", rule.Item!.Name);
        await SaveRuleChangesAsync(ct);
        await AuditAsync(userId, enabled ? "cashflow.rule.enabled" : "cashflow.rule.disabled", nameof(ClassificationRule), rule.Id, null, ct);
    }

    public async Task<List<ClassificationRuleChangeView>> RuleHistoryAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var rule = await db.ClassificationRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new FieldNotFoundException("Правило не найдено.");
        if (rule.LegalEntityId is { } own)
        {
            Require(actor, own, FinanceLegalEntityAccessLevel.View);
        }

        return await db.ClassificationRuleChanges.AsNoTracking().Where(c => c.RuleId == id).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new ClassificationRuleChangeView(c.CreatedAt, c.User!.FullName, c.Action, c.Snapshot)).ToListAsync(ct);
    }

    private void CheckRuleVersion(ClassificationRule rule, int? version)
    {
        if (version is null || version != rule.Version)
        {
            throw new FieldConflictException("Правило уже изменили — обновите страницу.");
        }

        db.Entry(rule).Property(r => r.Version).OriginalValue = version.Value;
    }

    private async Task SaveRuleChangesAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            throw new FieldConflictException("Правило уже изменили — обновите страницу.");
        }
    }

    /// <summary>
    /// Противоречие: включённое правило с теми же условиями (юрлицо, направление, счёт, ИНН, контрагент, слова) и тем же приоритетом ведёт к
    /// другой статье — разнесение стало бы неоднозначным. С той же статьёй — повтор.
    /// </summary>
    private async Task CheckRuleConflictAsync(ClassificationRule rule, string itemName, CancellationToken ct)
    {
        var same = await SameConditionRulesAsync(rule, ct);
        if (same.FirstOrDefault(r => r.ItemId == rule.ItemId) is not null)
        {
            throw new FieldConflictException($"Такое правило уже есть: те же условия → «{itemName}».");
        }

        if (same.FirstOrDefault(r => r.Priority == rule.Priority) is { } rival)
        {
            throw new FieldConflictException($"Те же условия уже ведут к статье «{rival.Item}» с тем же приоритетом — измените условия или приоритет.");
        }
    }

    private sealed record RuleTwin(Guid Id, Guid ItemId, string Item, int Priority);

    private async Task<List<RuleTwin>> SameConditionRulesAsync(ClassificationRule rule, CancellationToken ct)
    {
        var rows = await db.ClassificationRules.AsNoTracking()
            .Where(r => r.Id != rule.Id && r.Enabled && r.LegalEntityId == rule.LegalEntityId && r.Direction == rule.Direction && r.AccountId == rule.AccountId
                        && r.CounterpartyInn == rule.CounterpartyInn)
            .Select(r => new { r.Id, r.ItemId, Item = r.Item!.Name, r.Priority, r.Counterparty, r.PurposeWords }).ToListAsync(ct);
        var key = CashFlowText.CounterpartyKey(rule.Counterparty);
        var words = CashFlowText.Words(rule.PurposeWords).Order(StringComparer.Ordinal).ToList();
        return rows.Where(r => CashFlowText.CounterpartyKey(r.Counterparty) == key && CashFlowText.Words(r.PurposeWords).Order(StringComparer.Ordinal).SequenceEqual(words))
            .Select(r => new RuleTwin(r.Id, r.ItemId, r.Item, r.Priority)).ToList();
    }

    private void RuleChange(ClassificationRule rule, Guid userId, string action, string itemName) =>
        db.ClassificationRuleChanges.Add(new ClassificationRuleChange
        {
            RuleId = rule.Id, UserId = userId, Action = action, CreatedAt = Now,
            Snapshot = JsonSerializer.Serialize(new
            {
                legalEntityId = rule.LegalEntityId, direction = rule.Direction is { } d ? Code(d) : null, accountId = rule.AccountId, counterpartyInn = rule.CounterpartyInn,
                counterparty = rule.Counterparty, purposeWords = rule.PurposeWords, itemId = rule.ItemId, item = itemName, projectId = rule.ProjectId, priority = rule.Priority,
                enabled = rule.Enabled, note = rule.Note,
            }),
        });

    /// <summary>
    /// «Запомнить» при ручном разнесении: правило юрлица и направления операции — по ИНН (если есть) или названию контрагента и, если заданы,
    /// словам назначения. Такое же правило с той же статьёй — не повторяется; с другой статьёй — противоречие (правят в справочнике).
    /// </summary>
    private async Task<Guid?> RememberAsync(Guid userId, CashFlowOperation op, CashFlowItem item, string? words, CancellationToken ct)
    {
        var inn = CashFlowText.Inn(op.CounterpartyInn);
        var counterparty = inn is null && CashFlowText.CounterpartyKey(op.Counterparty).Length > 0 ? CashFlowText.Clean(op.Counterparty, 200) : null;
        var purposeWords = CashFlowText.Words(words) is { Count: > 0 } list ? CashFlowText.Clean(string.Join(' ', list), 500) : null;
        if (inn is null && counterparty is null && purposeWords is null)
        {
            throw new FieldValidationException("Нечего запомнить: у операции нет контрагента — укажите слова назначения.");
        }

        var rule = new ClassificationRule
        {
            LegalEntityId = op.LegalEntityId, Direction = op.Direction, CounterpartyInn = inn, Counterparty = counterparty, PurposeWords = purposeWords, ItemId = item.Id,
            ProjectId = op.ProjectId, Note = "Запомнено при разнесении операции.", CreatedById = userId, UpdatedById = userId, CreatedAt = Now,
        };
        var same = await SameConditionRulesAsync(rule, ct);
        if (same.Any(r => r.ItemId == item.Id))
        {
            return null;
        }

        if (same.FirstOrDefault() is { } rival)
        {
            throw new FieldConflictException($"Для этих условий уже есть правило → «{rival.Item}». Измените его в справочнике правил.");
        }

        db.ClassificationRules.Add(rule);
        RuleChange(rule, userId, "created", item.Name);
        return rule.Id;
    }

    /// <summary>
    /// Кандидаты в правила: контрагенты с тремя и больше подтверждёнными операциями, разнесёнными людьми (вручную или в файле). Одна статья —
    /// можно создать правило; несколько — неоднозначно (нужны слова назначения). Есть подходящее включённое правило — отмечено.
    /// </summary>
    public async Task<List<ClassificationRuleCandidateView>> RuleCandidatesAsync(Guid userId, Guid? legalEntityId, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        RequirePlan(actor);
        var scope = Scope(actor, legalEntityId);
        var rows = await db.CashFlowOperations.AsNoTracking()
            .Where(o => scope.Contains(o.LegalEntityId) && o.DeletedAt == null && o.Status == CashFlowOperationStatus.Confirmed && o.ItemId != null
                        && (o.ClassifiedBy == CashFlowClassifiedBy.Manual || o.ClassifiedBy == CashFlowClassifiedBy.Import)
                        && (o.Counterparty != null || o.CounterpartyInn != null))
            .Select(o => new { o.LegalEntityId, o.Direction, o.Counterparty, o.CounterpartyInn, ItemId = o.ItemId!.Value }).ToListAsync(ct);
        var entities = await db.FinanceLegalEntities.AsNoTracking().Where(e => scope.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var items = await db.CashFlowItems.AsNoTracking().Where(i => i.LegalEntityId == null || scope.Contains(i.LegalEntityId.Value))
            .ToDictionaryAsync(i => i.Id, i => (i.Name, i.Kind), ct);
        var rules = await db.ClassificationRules.AsNoTracking()
            .Where(r => r.Enabled && (r.LegalEntityId == null || scope.Contains(r.LegalEntityId.Value)))
            .Select(r => new CashFlowRuleCandidate(r.Id, r.LegalEntityId, r.Direction, r.AccountId, r.CounterpartyInn, r.Counterparty, r.PurposeWords, r.ItemId, r.Item!.Name,
                r.Item.Kind, r.ProjectId, r.Priority))
            .ToListAsync(ct);
        var result = new List<ClassificationRuleCandidateView>();
        foreach (var g in rows.GroupBy(o => (o.LegalEntityId, o.Direction,
                     Key: CashFlowText.Inn(o.CounterpartyInn) is { } inn ? "inn:" + inn : "name:" + CashFlowText.CounterpartyKey(o.Counterparty))))
        {
            if (g.Key.Key == "name:" || g.Count() < 3)
            {
                continue;
            }

            var byItem = g.GroupBy(o => o.ItemId).OrderByDescending(x => x.Count()).ToList();
            var name = g.Where(o => o.Counterparty != null).GroupBy(o => o.Counterparty!).OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault() ?? "";
            var innValue = g.Select(o => CashFlowText.Inn(o.CounterpartyInn)).FirstOrDefault(i => i is not null);
            var probe = new CashFlowClassifyInput(g.Key.LegalEntityId, g.Key.Direction, null, name, innValue, null);
            var top = byItem[0].Key;
            result.Add(new ClassificationRuleCandidateView(g.Key.LegalEntityId, entities.GetValueOrDefault(g.Key.LegalEntityId) ?? "", name, innValue, Code(g.Key.Direction),
                byItem.Count == 1 ? top : null, byItem.Count == 1 && items.TryGetValue(top, out var t) ? t.Name : null, g.Count(),
                byItem.Select(x => $"{(items.TryGetValue(x.Key, out var i) ? i.Name : "?")} ({x.Count()})").ToList(), byItem.Count > 1,
                rules.Any(r => CashFlowClassifier.Matches(r, probe))));
        }

        return result.OrderBy(c => c.RuleExists).ThenByDescending(c => c.Operations).Take(200).ToList();
    }
}
