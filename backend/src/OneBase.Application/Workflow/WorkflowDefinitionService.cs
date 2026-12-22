using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Workflow;

/// <summary>
/// Журнал настроек (workflow.SettingChanges): кто, когда и что изменил, до и после. Пишется в той же транзакции, что и само изменение.
/// </summary>
public static class WorkflowJournal
{
    public static readonly JsonSerializerOptions Json = WorkflowGraph.Json;

    public static string? Snapshot(object? value) => value is null ? null : JsonSerializer.Serialize(value, Json);

    public static void Add(IAppDbContext db, string module, string entity, Guid? entityId, string action, string? title, object? before, object? after,
        Guid? actor, string? comment = null) =>
        db.WorkflowSettingChanges.Add(new WorkflowSettingChange
        {
            Module = module,
            Entity = entity,
            EntityId = entityId,
            Action = action,
            Title = title is { Length: > 300 } ? title[..300] : title,
            Before = before as string ?? Snapshot(before),
            After = after as string ?? Snapshot(after),
            ActorId = actor,
            Comment = comment,
        });
}

/// <summary>
/// Версии процесса: черновик (один на процесс, правится сколько угодно), публикация (проверка схемы, новый номер, контрольная сумма;
/// опубликованная версия больше не меняется), откат (новая версия с графом старой), отказ от черновика. Запущенные экземпляры процесса
/// закреплены за своей версией, поэтому публикация их не меняет. Права проверяет модуль (закупки — ProcurementSetupService).
/// </summary>
public sealed class WorkflowDefinitionService(IAppDbContext db)
{
    /// <summary>Предел размера схемы в JSON — защита от случайно огромного запроса.</summary>
    public const int MaxGraphBytes = 1024 * 1024;

    public const string Entity = "workflow";

    /// <summary>
    /// Контрольная сумма схемы — от её записи в виде сервера (а не от текста из базы: jsonb переставляет ключи и пробелы), поэтому одна и та
    /// же схема всегда даёт одну сумму.
    /// </summary>
    public static string Checksum(WorkflowGraph graph) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(graph.Serialize())));

    /// <summary>Что известно для проверки схемы: каталог модуля, активные сотрудники, роли, коды прав, активные виды документов.</summary>
    public async Task<WorkflowCheckContext> CheckContextAsync(WorkflowCatalog catalog, IReadOnlySet<string> documentTypes, CancellationToken ct)
    {
        var users = (await db.Users.Where(u => u.IsActive).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
        var roles = (await db.Roles.Select(r => r.Id).ToListAsync(ct)).ToHashSet();
        return new WorkflowCheckContext(catalog, users, roles, Security.Permissions.All.ToHashSet(), documentTypes);
    }

    /// <summary>Разбирает схему из запроса и приводит к виду сервера (неизвестные поля отбрасываются). Неразборчивая схема — ошибка 400.</summary>
    public static WorkflowGraph ParseInput(JsonElement graph)
    {
        var raw = graph.ValueKind == JsonValueKind.Object ? graph.GetRawText() : null;
        if (raw is { Length: > MaxGraphBytes })
        {
            throw new FieldValidationException("Схема процесса слишком большая.");
        }

        var (parsed, error) = WorkflowGraph.Parse(raw);
        return parsed ?? throw new FieldValidationException(error ?? "Схема процесса не читается.");
    }

    public static List<WorkflowProblem> Validate(JsonElement graph, WorkflowCheckContext ctx) => WorkflowGraphCheck.Check(ParseInput(graph), ctx);

    public async Task<WorkflowDefinitionView> ViewAsync(Guid id, CancellationToken ct)
    {
        var def = await db.WorkflowDefinitions.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new FieldNotFoundException("Процесс не найден.");
        var versions = await db.WorkflowVersions.AsNoTracking().Where(v => v.DefinitionId == id)
            .OrderBy(v => v.Status == WorkflowVersionStatus.Draft ? 0 : 1).ThenByDescending(v => v.Number).ToListAsync(ct);
        var people = versions.SelectMany(v => new[] { v.CreatedById, v.PublishedById }).OfType<Guid>().Distinct().ToList();
        var names = await db.Users.Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var draft = versions.FirstOrDefault(v => v.Status == WorkflowVersionStatus.Draft);
        var published = versions.FirstOrDefault(v => v.Id == def.PublishedVersionId);
        return new WorkflowDefinitionView(def.Id, def.Code, def.Name, def.Description, def.PublishedVersionId, published?.Number,
            published is null ? null : Element(published.Graph), draft is null ? null : Element(draft.Graph), draft?.Version, draft?.UpdatedAt ?? draft?.CreatedAt,
            versions.Select(v => new WorkflowVersionRow(v.Id, v.Number, v.Status.ToString(), v.Comment, v.Checksum, v.CreatedAt,
                v.CreatedById is { } c ? names.GetValueOrDefault(c) : null, v.PublishedAt, v.PublishedById is { } p ? names.GetValueOrDefault(p) : null)).ToList());
    }

    public async Task<JsonElement> GraphAsync(Guid id, Guid versionId, CancellationToken ct)
    {
        var graph = await db.WorkflowVersions.Where(v => v.Id == versionId && v.DefinitionId == id).Select(v => v.Graph).FirstOrDefaultAsync(ct)
            ?? throw new FieldNotFoundException("Версия процесса не найдена.");
        return Element(graph);
    }

    /// <summary>Сохраняет черновик (создаёт, если его нет). Ошибки схемы не мешают сохранить — они возвращаются списком.</summary>
    public async Task<WorkflowDraftResult> SaveDraftAsync(Guid id, WorkflowDraftInput input, Guid actor, WorkflowCheckContext ctx, CancellationToken ct)
    {
        var graph = ParseInput(input.Graph);
        var def = await db.WorkflowDefinitions.FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new FieldNotFoundException("Процесс не найден.");
        var draft = await db.WorkflowVersions.FirstOrDefaultAsync(v => v.DefinitionId == id && v.Status == WorkflowVersionStatus.Draft, ct);
        var now = DateTimeOffset.UtcNow;
        if (draft is null)
        {
            if (input.Version is not null)
            {
                throw new FieldConflictException("Черновик уже опубликовали или удалили — обновите страницу.");
            }

            draft = new WorkflowVersion { DefinitionId = def.Id, Number = 0, Status = WorkflowVersionStatus.Draft, Graph = graph.Serialize(), CreatedById = actor };
            db.WorkflowVersions.Add(draft);
        }
        else
        {
            if (input.Version != draft.Version)
            {
                throw new FieldConflictException("Черновик уже изменили одновременно с вами — обновите страницу.");
            }

            draft.Graph = graph.Serialize();
            draft.UpdatedAt = now;
            draft.UpdatedById = actor;
        }

        await db.SaveChangesAsync(ct);
        return new WorkflowDraftResult(draft.Id, draft.Version, WorkflowGraphCheck.Check(graph, ctx));
    }

    /// <summary>Публикует черновик: схема без ошибок получает следующий номер, прежняя опубликованная уходит в архив.</summary>
    public async Task<WorkflowPublishResult> PublishAsync(Guid id, WorkflowPublishInput input, Guid actor, WorkflowCheckContext ctx, CancellationToken ct)
    {
        if ((input.Comment?.Length ?? 0) > 1000)
        {
            throw new FieldValidationException("Комментарий к версии — до 1000 символов.");
        }

        var def = await db.WorkflowDefinitions.FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new FieldNotFoundException("Процесс не найден.");
        var draft = await db.WorkflowVersions.FirstOrDefaultAsync(v => v.DefinitionId == id && v.Status == WorkflowVersionStatus.Draft, ct)
            ?? throw new FieldValidationException("Нет черновика — сначала измените схему.");
        if (input.Version != draft.Version)
        {
            throw new FieldConflictException("Черновик уже изменили одновременно с вами — обновите страницу.");
        }

        var (graph, error) = WorkflowGraph.Parse(draft.Graph);
        if (graph is null)
        {
            return new WorkflowPublishResult(false, null, null, [new WorkflowProblem(null, null, error ?? "Схема не читается.")]);
        }

        var problems = WorkflowGraphCheck.Check(graph, ctx);
        if (problems.Count > 0)
        {
            return new WorkflowPublishResult(false, null, null, problems);
        }

        var number = await NextNumberAsync(id, ct);
        await ArchivePublishedAsync(def, ct);
        var now = DateTimeOffset.UtcNow;
        draft.Status = WorkflowVersionStatus.Published;
        draft.Number = number;
        draft.Comment = Trim(input.Comment);
        draft.Checksum = Checksum(graph);
        draft.PublishedAt = now;
        draft.PublishedById = actor;
        def.PublishedVersionId = draft.Id;
        def.UpdatedAt = now;
        def.UpdatedById = actor;
        WorkflowJournal.Add(db, def.Module, Entity, def.Id, "published", $"{def.Name}: версия {number}", null,
            new { number, checksum = draft.Checksum }, actor, draft.Comment);
        await db.SaveChangesAsync(ct);
        return new WorkflowPublishResult(true, draft.Id, number, []);
    }

    /// <summary>Откат: схема выбранной версии публикуется как новая версия (если и сейчас проходит проверку). Черновик не трогается.</summary>
    public async Task<WorkflowPublishResult> RollbackAsync(Guid id, Guid versionId, string? comment, Guid actor, WorkflowCheckContext ctx, CancellationToken ct)
    {
        if ((comment?.Length ?? 0) > 1000)
        {
            throw new FieldValidationException("Комментарий к версии — до 1000 символов.");
        }

        var def = await db.WorkflowDefinitions.FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new FieldNotFoundException("Процесс не найден.");
        var source = await db.WorkflowVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId && v.DefinitionId == id, ct)
            ?? throw new FieldNotFoundException("Версия процесса не найдена.");
        if (source.Status == WorkflowVersionStatus.Draft)
        {
            throw new FieldValidationException("Черновик не публикуется откатом — опубликуйте его.");
        }

        if (source.Id == def.PublishedVersionId)
        {
            throw new FieldValidationException("Эта версия и так действует.");
        }

        var (graph, error) = WorkflowGraph.Parse(source.Graph);
        var problems = graph is null ? [new WorkflowProblem(null, null, error ?? "Схема не читается.")] : WorkflowGraphCheck.Check(graph, ctx);
        if (problems.Count > 0)
        {
            return new WorkflowPublishResult(false, null, null, problems);
        }

        var number = await NextNumberAsync(id, ct);
        await ArchivePublishedAsync(def, ct);
        var now = DateTimeOffset.UtcNow;
        var text = Trim(comment);
        var version = new WorkflowVersion
        {
            DefinitionId = def.Id,
            Number = number,
            Status = WorkflowVersionStatus.Published,
            Graph = source.Graph,
            Comment = text is null ? $"Откат к версии {source.Number}" : $"Откат к версии {source.Number}: {text}",
            Checksum = Checksum(graph!),
            CreatedById = actor,
            PublishedAt = now,
            PublishedById = actor,
        };
        db.WorkflowVersions.Add(version);
        def.PublishedVersionId = version.Id;
        def.UpdatedAt = now;
        def.UpdatedById = actor;
        WorkflowJournal.Add(db, def.Module, Entity, def.Id, "rolled_back", $"{def.Name}: версия {number} = версия {source.Number}",
            new { number = source.Number }, new { number, checksum = version.Checksum }, actor, text);
        await db.SaveChangesAsync(ct);
        return new WorkflowPublishResult(true, version.Id, number, []);
    }

    public async Task DiscardDraftAsync(Guid id, uint? version, Guid actor, CancellationToken ct)
    {
        var def = await db.WorkflowDefinitions.FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new FieldNotFoundException("Процесс не найден.");
        var draft = await db.WorkflowVersions.FirstOrDefaultAsync(v => v.DefinitionId == id && v.Status == WorkflowVersionStatus.Draft, ct)
            ?? throw new FieldNotFoundException("Черновика нет.");
        if (version != draft.Version)
        {
            throw new FieldConflictException("Черновик уже изменили одновременно с вами — обновите страницу.");
        }

        db.WorkflowVersions.Remove(draft);
        WorkflowJournal.Add(db, def.Module, Entity, def.Id, "draft_discarded", $"{def.Name}: черновик удалён", draft.Graph, null, actor);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Новый процесс с первой опубликованной версией (без проверки — схемы по умолчанию проверяются тестами).</summary>
    public WorkflowDefinition Create(string module, string code, string name, string? description, WorkflowGraph graph, Guid? actor, string? comment)
    {
        var json = graph.Serialize();
        var def = new WorkflowDefinition { Module = module, Code = code, Name = name, Description = description, CreatedById = actor };
        var checksum = Checksum(graph);
        var version = new WorkflowVersion
        {
            DefinitionId = def.Id,
            Number = 1,
            Status = WorkflowVersionStatus.Published,
            Graph = json,
            Comment = comment,
            Checksum = checksum,
            CreatedById = actor,
            PublishedAt = DateTimeOffset.UtcNow,
            PublishedById = actor,
        };
        def.PublishedVersionId = version.Id;
        db.WorkflowDefinitions.Add(def);
        db.WorkflowVersions.Add(version);
        return def;
    }

    /// <summary>Копия процесса: действующая схема (или черновик, если опубликованной нет) — первая версия нового процесса.</summary>
    public async Task<WorkflowDefinition> CopyAsync(Guid id, string code, string name, Guid actor, CancellationToken ct)
    {
        var source = await db.WorkflowDefinitions.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new FieldNotFoundException("Процесс не найден.");
        var graph = await db.WorkflowVersions.Where(v => v.DefinitionId == id)
            .OrderBy(v => v.Id == source.PublishedVersionId ? 0 : v.Status == WorkflowVersionStatus.Draft ? 1 : 2).ThenByDescending(v => v.Number)
            .Select(v => v.Graph).FirstOrDefaultAsync(ct) ?? throw new FieldValidationException("У процесса нет схемы.");
        var (parsed, error) = WorkflowGraph.Parse(graph);
        return Create(source.Module, code, name, source.Description, parsed ?? throw new FieldValidationException(error ?? "Схема не читается."), actor,
            $"Копия процесса «{source.Name}»");
    }

    private async Task<int> NextNumberAsync(Guid id, CancellationToken ct) =>
        (await db.WorkflowVersions.Where(v => v.DefinitionId == id).MaxAsync(v => (int?)v.Number, ct) ?? 0) + 1;

    private async Task ArchivePublishedAsync(WorkflowDefinition def, CancellationToken ct)
    {
        foreach (var old in await db.WorkflowVersions.Where(v => v.DefinitionId == def.Id && v.Status == WorkflowVersionStatus.Published).ToListAsync(ct))
        {
            old.Status = WorkflowVersionStatus.Archived;
        }
    }

    private static string? Trim(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static JsonElement Element(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
