using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Field;
using OneBase.Application.Procurement.Setup;
using OneBase.Application.Security;
using OneBase.Application.Workflow;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// «Настройки → Закупки» на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): начальные типы, процессы, условия оплаты,
/// правило согласования, виды документов и уведомления создаются один раз и проходят проверку; права по разделам настроек; типы — создание,
/// копия, архив, удаление; версии процесса — черновик, публикация только без ошибок, опубликованная версия не меняется, откат; условия
/// оплаты, клиентов и поставщиков; правка устаревшей версии — 409; журнал и восстановление; календарь; новые права ролей выдаются один раз.
/// </summary>
public class ProcurementSetupDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly string[] Owner = [Permissions.ProcurementWorkflow, Permissions.ProcurementTerms, Permissions.ProcurementSettings];

    private async Task<User> UserAsync()
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await DbSeeder.SeedProcurementAsync(db, CancellationToken.None);
        var s = Guid.NewGuid().ToString("N")[..6];
        var user = new User { Login = $"setup-{s}", FullName = $"Настройщик {s}" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<T> As<T>(User user, string[] permissions, Func<ProcurementSetupService, ProcurementSetupContext, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<ProcurementSetupService>(), ProcurementSetupService.Context(user.Id, permissions));
    }

    private Task As(User user, string[] permissions, Func<ProcurementSetupService, ProcurementSetupContext, Task> act) => As(user, permissions, async (s, c) =>
    {
        await act(s, c);
        return true;
    });

    private Task<T> Owned<T>(User user, Func<ProcurementSetupService, ProcurementSetupContext, Task<T>> act) => As(user, Owner, act);

    private Task Owned(User user, Func<ProcurementSetupService, ProcurementSetupContext, Task> act) => As(user, Owner, act);

    private async Task<T> Db<T>(Func<OneBaseDbContext, Task<T>> read)
    {
        using var scope = fixture.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>());
    }

    private static string Unique() => Guid.NewGuid().ToString("N")[..6];

    private static readonly string[] DefaultCodes =
    [
        ProcurementSetupDefaults.Equipment, ProcurementSetupDefaults.Parts, ProcurementSetupDefaults.Clips, ProcurementSetupDefaults.Regular,
        ProcurementSetupDefaults.Components,
    ];

    private Task<int[]> CountsAsync() => Db(async db => new[]
    {
        await db.ProcurementTypes.CountAsync(), await db.ProcurementPaymentTerms.CountAsync(), await db.ProcurementApprovalRules.CountAsync(),
        await db.ProcurementDocumentTypes.CountAsync(), await db.WorkflowNotificationRules.CountAsync(), await db.WorkflowDefinitions.CountAsync(),
    });

    [PostgresFact]
    public async Task Defaults_are_created_once_and_pass_the_check()
    {
        var user = await UserAsync();
        var before = await CountsAsync();
        await Db(async db =>
        {
            await DbSeeder.SeedProcurementAsync(db, CancellationToken.None); // второй раз — ничего не добавляет
            return true;
        });
        Assert.Equal(before, await CountsAsync());

        var types = (await Owned(user, (s, c) => s.TypesAsync(c, true, CancellationToken.None))).Where(t => DefaultCodes.Contains(t.Code)).ToList();
        Assert.Equal(["Оборудование", "Запчасти", "Клипсы", "Обычная закупка", "Комплектующие"], types.OrderBy(t => t.SortOrder).Select(t => t.Name));
        Assert.All(types, t => Assert.Equal((1, false), (t.PublishedNumber!.Value, t.HasDraft)));
        Assert.Equal(nameof(ProcurementRequestKind.Equipment), types.Single(t => t.Code == ProcurementSetupDefaults.Equipment).BaseKind);
        Assert.True(types.Single(t => t.Code == ProcurementSetupDefaults.Parts).WarrantyAllowed);
        Assert.True(types.Single(t => t.Code == ProcurementSetupDefaults.Equipment).StockRules.SerialNumbers);
        Assert.Null(types.Single(t => t.Code == ProcurementSetupDefaults.Regular).SupplierTermId);

        var terms = await Owned(user, (s, c) => s.TermsAsync(c, true, CancellationToken.None));
        var clips = terms.Single(t => t.Id == types.Single(x => x.Code == ProcurementSetupDefaults.Clips).SupplierTermId);
        Assert.Equal("Supplier", clips.Party);
        Assert.Equal([(50m, "SupplierShipment", 20), (50m, "SupplierShipment", 30)], clips.Parts.Select(p => (p.Percent!.Value, p.Base, p.OffsetDays)));
        Assert.Equal(1, clips.Uses);
        Assert.True(terms.Single(t => t.Id == types.Single(x => x.Code == ProcurementSetupDefaults.Equipment).ClientTermId).Individual);
        var partsPrepay = terms.Single(t => t.Id == types.Single(x => x.Code == ProcurementSetupDefaults.Parts).SupplierTermId);
        Assert.Equal(100m, Assert.Single(partsPrepay.Parts).Percent);

        Assert.Equal(10, await Db(db => db.ProcurementDocumentTypes.CountAsync(d => d.System)));
        var notifications = await Owned(user, (s, c) => s.NotificationsAsync(c, CancellationToken.None));
        Assert.Equal(3, notifications.Single(n => n.Name == "Скоро платёж").OffsetDays);
        Assert.Contains(notifications, n => n.Name == "Просрочка оплаты" && n.Event == "payment.overdue");

        // Опубликованные схемы читаются и проходят проверку с настоящими справочниками.
        var check = await Owned(user, (s, _) => s.CheckContextAsync(CancellationToken.None));
        foreach (var type in types)
        {
            var view = await Owned(user, (s, c) => s.WorkflowAsync(c, type.Id, CancellationToken.None));
            var (graph, error) = WorkflowGraph.Parse(view.Published!.Value.GetRawText());
            Assert.Null(error);
            Assert.Empty(WorkflowGraphCheck.Check(graph!, check));
            Assert.Equal(ProcurementSetupService.DefinitionCode(type.Id), view.Code);
        }

        var rule = (await Owned(user, (s, c) => s.ApprovalRulesAsync(c, CancellationToken.None))).Single(r => r.Name == "Все закупки — директор");
        Assert.Equal("director", Assert.Single(Assert.Single(rule.Levels).Approvers).Slot);
    }

    [PostgresFact]
    public async Task Each_setting_area_needs_its_right()
    {
        var user = await UserAsync();
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(user, [Permissions.ProcurementRead], (s, c) => s.TypesAsync(c, false, CancellationToken.None)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(user, [Permissions.ProcurementManage], (s, c) => s.CatalogAsync(c, CancellationToken.None)));

        // Условия оплаты видят и правят по procurement.terms; тип с ними не создать.
        string[] terms = [Permissions.ProcurementTerms];
        Assert.NotEmpty(await As(user, terms, (s, c) => s.TypesAsync(c, false, CancellationToken.None)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(user, terms, (s, c) =>
            s.CreateTypeAsync(c, new ProcurementTypeInput($"t-{Unique()}", $"Тип {Unique()}", null, "Regular", 5, null, null, null, null, false, null),
                CancellationToken.None)));
        var term = await As(user, terms, (s, c) => s.CreateTermAsync(c, ClipsTerm(), CancellationToken.None));
        Assert.NotEqual(Guid.Empty, term);

        // Процессы — procurement.workflow: условия оплаты только смотрит, виды документов не правит.
        string[] workflow = [Permissions.ProcurementWorkflow];
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(user, workflow, (s, c) => s.ArchiveTermAsync(c, term, true, CancellationToken.None)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(user, workflow, (s, c) =>
            s.CreateDocumentTypeAsync(c, new ProcurementDocumentTypeInput($"d-{Unique()}", $"Документ {Unique()}", "pdf", true, 100), CancellationToken.None)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(user, workflow, (s, c) =>
            s.SaveHolidayAsync(c, new DateOnly(2027, 1, 1), new WorkflowHolidayInput("Новый год"), CancellationToken.None)));

        // Каталог показывает, что можно этому пользователю.
        var catalog = await As(user, workflow, (s, c) => s.CatalogAsync(c, CancellationToken.None));
        Assert.True(catalog.CanWorkflow);
        Assert.False(catalog.CanTerms);
        Assert.Contains(catalog.DocumentTypes, d => d.Value == "offer");
        Assert.Contains(catalog.Workflow.Slots, s => s.Code == "director");
    }

    private static ProcurementTermInput ClipsTerm(string? name = null) => new(name ?? $"Поставщику 50/50 {Unique()}", "Supplier", "USD", "Calendar", false, null,
        [new ProcurementTermPartInput(50, null, "SupplierShipment", 20), new ProcurementTermPartInput(50, null, "SupplierShipment", 30)]);

    [PostgresFact]
    public async Task Types_are_created_copied_archived_and_deleted()
    {
        var user = await UserAsync();
        var s1 = Unique();
        var input = new ProcurementTypeInput($"kit-{s1}", $"Наборы {s1}", "Описание", "Components", 500, ["client", "desired_date"], null, null, null, false,
            new ProcurementStockRules(Reserve: false));
        var id = await Owned(user, (s, c) => s.CreateTypeAsync(c, input, CancellationToken.None));
        var type = await Owned(user, (s, c) => s.TypeAsync(c, id, CancellationToken.None));
        Assert.Equal(1, type.PublishedNumber);
        Assert.Equal(["client", "desired_date"], type.RequiredFields);
        Assert.False(type.StockRules.Reserve);

        // Повтор кода и названия — понятная ошибка; правка устаревшей версии — 409.
        Assert.Contains("кодом", (await Assert.ThrowsAsync<FieldValidationException>(() =>
            Owned(user, (s, c) => s.CreateTypeAsync(c, input with { Name = $"Другое {s1}" }, CancellationToken.None)))).Message);
        Assert.Contains("названием", (await Assert.ThrowsAsync<FieldValidationException>(() =>
            Owned(user, (s, c) => s.CreateTypeAsync(c, input with { Code = $"kit2-{s1}", Name = input.Name.ToUpper() }, CancellationToken.None)))).Message);
        await Owned(user, (s, c) => s.UpdateTypeAsync(c, id, input with { Name = $"Наборы и комплекты {s1}", Version = type.Version }, CancellationToken.None));
        await Assert.ThrowsAsync<FieldConflictException>(() =>
            Owned(user, (s, c) => s.UpdateTypeAsync(c, id, input with { Version = type.Version }, CancellationToken.None)));
        await Assert.ThrowsAsync<FieldValidationException>(() => Owned(user, (s, c) => s.UpdateTypeAsync(c, id, input, CancellationToken.None)));

        // Условия: клиентские в поле поставщика не подходят.
        var clientTerm = (await Owned(user, (s, c) => s.TermsAsync(c, false, CancellationToken.None))).First(t => t.Party == "Client");
        var fresh = await Owned(user, (s, c) => s.TypeAsync(c, id, CancellationToken.None));
        Assert.Contains("для клиента", (await Assert.ThrowsAsync<FieldValidationException>(() => Owned(user, (s, c) =>
            s.UpdateTypeAsync(c, id, input with { SupplierTermId = clientTerm.Id, Version = fresh.Version }, CancellationToken.None)))).Message);

        // Копия: новый процесс с той же схемой, правила типа копируются.
        await Owned(user, (s, c) => s.CreateRuleAsync(c, new WorkflowRuleInput("Сразу резерв", id, "request.created", null, [new WorkflowAction("reserve_stock")], 1, true),
            CancellationToken.None));
        var copyId = await Owned(user, (s, c) => s.CopyTypeAsync(c, id, new ProcurementTypeCopyInput($"kit-copy-{s1}", $"Наборы копия {s1}"), CancellationToken.None));
        var source = await Owned(user, (s, c) => s.WorkflowAsync(c, id, CancellationToken.None));
        var copy = await Owned(user, (s, c) => s.WorkflowAsync(c, copyId, CancellationToken.None));
        Assert.NotEqual(source.Id, copy.Id);
        Assert.Equal(source.Versions.Single(v => v.Number == 1).Checksum, copy.Versions.Single().Checksum);
        Assert.Equal(2, (await Owned(user, (s, c) => s.RulesAsync(c, CancellationToken.None))).Count(r => r.Name == "Сразу резерв"));

        // Архив скрывает тип из списка; возврат из архива — обратно.
        await Owned(user, (s, c) => s.ArchiveTypeAsync(c, copyId, true, CancellationToken.None));
        Assert.DoesNotContain(await Owned(user, (s, c) => s.TypesAsync(c, false, CancellationToken.None)), t => t.Id == copyId);
        Assert.False((await Owned(user, (s, c) => s.TypeAsync(c, copyId, CancellationToken.None))).IsActive);
        await Owned(user, (s, c) => s.ArchiveTypeAsync(c, copyId, false, CancellationToken.None));
        Assert.Contains(await Owned(user, (s, c) => s.TypesAsync(c, false, CancellationToken.None)), t => t.Id == copyId);

        // Удаление: тип в правиле согласования — нельзя; без ссылок — удаляется вместе с процессом и его правилами.
        var ruleId = await Owned(user, (s, c) => s.CreateApprovalRuleAsync(c, new ProcurementApprovalRuleInput($"Наборы {s1}", true, 5, copyId, null, null, null, null,
            [new WorkflowApprovalLevel([new WorkflowAssignee(WorkflowAssigneeKinds.Slot, Slot: "finance")])]), CancellationToken.None));
        Assert.Contains("правилах согласования", (await Assert.ThrowsAsync<FieldValidationException>(() =>
            Owned(user, (s, c) => s.DeleteTypeAsync(c, copyId, CancellationToken.None)))).Message);
        await Owned(user, (s, c) => s.DeleteApprovalRuleAsync(c, ruleId, CancellationToken.None));
        await Owned(user, (s, c) => s.DeleteTypeAsync(c, copyId, CancellationToken.None));
        Assert.False(await Db(db => db.WorkflowDefinitions.AnyAsync(d => d.Id == copy.Id)));
        Assert.Equal(1, (await Owned(user, (s, c) => s.RulesAsync(c, CancellationToken.None))).Count(r => r.Name == "Сразу резерв"));

        // Тип с заявкой не удаляется.
        await Db(async db =>
        {
            var initiator = await db.Users.FirstAsync(u => u.Id == user.Id);
            var dept = new Department { Code = $"st-{s1}", Name = $"Отдел {s1}" };
            db.ProcurementRequests.Add(new ProcurementRequest { Number = $"PR-T{s1}", Title = "Тест", InitiatorId = initiator.Id, Department = dept, TypeId = id });
            await db.SaveChangesAsync();
            return true;
        });
        Assert.Contains("уже есть заявки", (await Assert.ThrowsAsync<FieldValidationException>(() =>
            Owned(user, (s, c) => s.DeleteTypeAsync(c, id, CancellationToken.None)))).Message);
        Assert.Equal(1, (await Owned(user, (s, c) => s.TypeAsync(c, id, CancellationToken.None))).Requests);
    }

    [PostgresFact]
    public async Task Workflow_versions_publish_only_valid_schemes_and_never_change()
    {
        var user = await UserAsync();
        var s1 = Unique();
        var id = await Owned(user, (s, c) => s.CreateTypeAsync(c,
            new ProcurementTypeInput($"wf-{s1}", $"Процесс {s1}", null, "Regular", 600, null, null, null, null, false, null), CancellationToken.None));
        var v1 = await Owned(user, (s, c) => s.WorkflowAsync(c, id, CancellationToken.None));
        var v1Graph = v1.Published!.Value.GetRawText();

        // Черновик с ошибкой сохраняется (с перечнем ошибок), но не публикуется.
        var broken = new WorkflowGraph([new WorkflowNode { Key = "start", Kind = WorkflowNodeKinds.Start }], []);
        var draft = await Owned(user, (s, c) => s.SaveDraftAsync(c, id, new WorkflowDraftInput(JsonSerializer.SerializeToElement(broken, WorkflowGraph.Json)),
            CancellationToken.None));
        Assert.Contains(draft.Problems, p => p.Message == "Нет завершения процесса.");
        await Assert.ThrowsAsync<FieldConflictException>(() => Owned(user, (s, c) =>
            s.SaveDraftAsync(c, id, new WorkflowDraftInput(JsonSerializer.SerializeToElement(broken, WorkflowGraph.Json)), CancellationToken.None)));
        var refused = await Owned(user, (s, c) => s.PublishAsync(c, id, new WorkflowPublishInput("сломано", draft.Version), CancellationToken.None));
        Assert.False(refused.Published);
        Assert.NotEmpty(refused.Problems);
        Assert.Equal(1, (await Owned(user, (s, c) => s.TypeAsync(c, id, CancellationToken.None))).PublishedNumber);

        // Исправленный черновик публикуется версией 2; версия 1 остаётся как была (запущенные закупки идут по ней).
        var fixedGraph = ProcurementSetupDefaults.CurrentGraph(1_000_000m);
        draft = await Owned(user, (s, c) => s.SaveDraftAsync(c, id,
            new WorkflowDraftInput(JsonSerializer.SerializeToElement(fixedGraph, WorkflowGraph.Json), draft.Version), CancellationToken.None));
        Assert.Empty(draft.Problems);
        await Assert.ThrowsAsync<FieldConflictException>(() =>
            Owned(user, (s, c) => s.PublishAsync(c, id, new WorkflowPublishInput(null, draft.Version + 1), CancellationToken.None)));
        var published = await Owned(user, (s, c) => s.PublishAsync(c, id, new WorkflowPublishInput("Как сейчас", draft.Version), CancellationToken.None));
        Assert.True(published.Published);
        Assert.Equal(2, published.Number);
        var view = await Owned(user, (s, c) => s.WorkflowAsync(c, id, CancellationToken.None));
        Assert.Null(view.Draft);
        Assert.Equal(published.VersionId, view.PublishedVersionId);
        Assert.Equal(["Published", "Archived"], view.Versions.Select(v => v.Status));
        Assert.Equal(v1Graph, (await Owned(user, (s, c) => s.WorkflowVersionAsync(c, id, view.Versions[1].Id, CancellationToken.None))).GetRawText());
        Assert.Equal(WorkflowDefinitionService.Checksum(WorkflowGraph.Parse(v1Graph).Graph!), view.Versions[1].Checksum);
        Assert.Equal(user.FullName, view.Versions[0].PublishedBy);

        // Откат к версии 1 — новая версия 3 с той же схемой.
        var rolled = await Owned(user, (s, c) => s.RollbackAsync(c, id, view.Versions[1].Id, "вернули", CancellationToken.None));
        Assert.True(rolled.Published);
        Assert.Equal(3, rolled.Number);
        view = await Owned(user, (s, c) => s.WorkflowAsync(c, id, CancellationToken.None));
        Assert.Equal(v1Graph, view.Published!.Value.GetRawText());
        Assert.Equal("Откат к версии 1: вернули", view.Versions[0].Comment);
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            Owned(user, (s, c) => s.RollbackAsync(c, id, rolled.VersionId!.Value, null, CancellationToken.None)));

        // Черновик можно выбросить; журнал помнит публикации и откат.
        var d2 = await Owned(user, (s, c) => s.SaveDraftAsync(c, id, new WorkflowDraftInput(JsonSerializer.SerializeToElement(fixedGraph, WorkflowGraph.Json)),
            CancellationToken.None));
        await Assert.ThrowsAsync<FieldConflictException>(() => Owned(user, (s, c) => s.DiscardDraftAsync(c, id, d2.Version + 5, CancellationToken.None)));
        await Owned(user, (s, c) => s.DiscardDraftAsync(c, id, d2.Version, CancellationToken.None));
        var def = view.Id;
        var journal = await Owned(user, (s, c) => s.JournalAsync(c, WorkflowDefinitionService.Entity, def, 1, 50, CancellationToken.None));
        Assert.Equal(["draft_discarded", "rolled_back", "published"], journal.Items.Select(j => j.Action));
        Assert.All(journal.Items, j => Assert.False(j.CanRestore));

        // Неразборчивая схема — 400; проверка без сохранения отвечает списком проблем.
        await Assert.ThrowsAsync<FieldValidationException>(() => Owned(user, (s, c) =>
            s.SaveDraftAsync(c, id, new WorkflowDraftInput(JsonSerializer.SerializeToElement("строка")), CancellationToken.None)));
        var problems = await Owned(user, (s, c) => s.ValidateAsync(c, JsonSerializer.SerializeToElement(broken, WorkflowGraph.Json), CancellationToken.None));
        Assert.NotEmpty(problems);
    }

    [PostgresFact]
    public async Task Payment_terms_client_and_supplier_terms()
    {
        var user = await UserAsync();
        var s1 = Unique();
        var termId = await Owned(user, (s, c) => s.CreateTermAsync(c, ClipsTerm($"Клипсы {s1}"), CancellationToken.None));
        var term = (await Owned(user, (s, c) => s.TermsAsync(c, false, CancellationToken.None))).Single(t => t.Id == termId);
        Assert.Equal("50 % через 20 дн. после события «отгрузка поставщиком»; 50 % через 30 дн. после события «отгрузка поставщиком»", term.Summary);
        Assert.Contains("должна быть 100", (await Assert.ThrowsAsync<FieldValidationException>(() => Owned(user, (s, c) => s.UpdateTermAsync(c, termId,
            ClipsTerm($"Клипсы {s1}") with { Parts = [new ProcurementTermPartInput(50, null, "OrderDate", 0)], Version = term.Version }, CancellationToken.None)))).Message);

        // Правка частей: старые заменяются новыми.
        await Owned(user, (s, c) => s.UpdateTermAsync(c, termId, ClipsTerm($"Клипсы {s1}") with
        {
            Parts = [new ProcurementTermPartInput(30, null, "OrderDate", 0), new ProcurementTermPartInput(70, null, "Receipt", 10)],
            Version = term.Version,
        }, CancellationToken.None));
        term = (await Owned(user, (s, c) => s.TermsAsync(c, false, CancellationToken.None))).Single(t => t.Id == termId);
        Assert.Equal([30m, 70m], term.Parts.Select(p => p.Percent!.Value));
        Assert.Equal(2, await Db(db => db.ProcurementPaymentTermParts.CountAsync(p => p.TermId == termId)));

        // Поставщик: условия поставщика выбираются, клиентские — нет; устаревшая карточка — 409.
        var supplierId = await Db(async db =>
        {
            var supplier = new ProcurementSupplier { Name = $"Поставщик {s1}", PaymentTerms = "Старое примечание" };
            db.ProcurementSuppliers.Add(supplier);
            await db.SaveChangesAsync();
            return supplier.Id;
        });
        var card = await Owned(user, (s, c) => s.SupplierTermsAsync(c, supplierId, CancellationToken.None));
        Assert.Equal("Старое примечание", card.PaymentTermsNote);
        var clientTerm = (await Owned(user, (s, c) => s.TermsAsync(c, false, CancellationToken.None))).First(t => t.Party == "Client");
        await Assert.ThrowsAsync<FieldValidationException>(() => Owned(user, (s, c) =>
            s.SaveSupplierTermsAsync(c, supplierId, new ProcurementSupplierTermsInput(clientTerm.Id, null, null, null, null, null, card.UpdatedAt), CancellationToken.None)));
        await Owned(user, (s, c) => s.SaveSupplierTermsAsync(c, supplierId,
            new ProcurementSupplierTermsInput(termId, "usd", 1000, "Самовывоз", user.Id, "Скидка 3 % от 10 000", card.UpdatedAt), CancellationToken.None));
        card = await Owned(user, (s, c) => s.SupplierTermsAsync(c, supplierId, CancellationToken.None));
        Assert.Equal(("USD", termId, user.Id), (card.Terms.Currency, card.Terms.PaymentTermId, card.Terms.ManagerId));
        await Assert.ThrowsAsync<FieldConflictException>(() => Owned(user, (s, c) =>
            s.SaveSupplierTermsAsync(c, supplierId, card.Terms with { Seen = card.UpdatedAt!.Value.AddMinutes(-1) }, CancellationToken.None)));

        // Выбранные условия не удаляются и не меняют сторону; в архив — можно.
        Assert.Contains("архив", (await Assert.ThrowsAsync<FieldValidationException>(() =>
            Owned(user, (s, c) => s.DeleteTermAsync(c, termId, CancellationToken.None)))).Message);
        term = (await Owned(user, (s, c) => s.TermsAsync(c, false, CancellationToken.None))).Single(t => t.Id == termId);
        Assert.Contains("сторону", (await Assert.ThrowsAsync<FieldValidationException>(() => Owned(user, (s, c) => s.UpdateTermAsync(c, termId,
            ClipsTerm($"Клипсы {s1}") with { Party = "Client", Parts = [new ProcurementTermPartInput(100, null, "Approval", 0)], Version = term.Version },
            CancellationToken.None)))).Message);
        await Owned(user, (s, c) => s.ArchiveTermAsync(c, termId, true, CancellationToken.None));
        Assert.DoesNotContain(await Owned(user, (s, c) => s.TermsAsync(c, false, CancellationToken.None)), t => t.Id == termId);
        // У поставщика архивный шаблон остаётся, пока его не заменят.
        await Owned(user, (s, c) => s.SaveSupplierTermsAsync(c, supplierId, card.Terms with { DeliveryTerms = "Доставка", Seen = card.UpdatedAt },
            CancellationToken.None));

        // Клиент: свои условия создаются, правятся с проверкой версии, удаляются и возвращаются из журнала.
        var clientId = await Db(async db =>
        {
            var client = new CrmClient { Name = $"Клиент {s1}", PaymentTermDays = 15 };
            db.CrmClients.Add(client);
            await db.SaveChangesAsync();
            return client.Id;
        });
        var none = await Owned(user, (s, c) => s.ClientTermsAsync(c, clientId, CancellationToken.None));
        Assert.False(none.Exists);
        Assert.Equal(15, none.PaymentTermDays);
        var terms = new ProcurementClientTermsInput(true, 50, false, true, null, 100_000_000, true, null, "Только по предоплате");
        await Owned(user, (s, c) => s.SaveClientTermsAsync(c, clientId, terms, CancellationToken.None));
        await Assert.ThrowsAsync<FieldConflictException>(() => Owned(user, (s, c) => s.SaveClientTermsAsync(c, clientId, terms, CancellationToken.None)));
        var saved = await Owned(user, (s, c) => s.ClientTermsAsync(c, clientId, CancellationToken.None));
        Assert.True(saved.Exists);
        Assert.Equal(50m, saved.Terms.PrepaymentPercent);
        Assert.Contains(await Owned(user, (s, c) => s.ClientTermsListAsync(c, CancellationToken.None)), x => x.ClientId == clientId);
        await Owned(user, (s, c) => s.DeleteClientTermsAsync(c, clientId, saved.Version, CancellationToken.None));
        var deleted = (await Owned(user, (s, c) => s.JournalAsync(c, ProcurementSetupService.ClientEntity, clientId, 1, 10, CancellationToken.None))).Items[0];
        Assert.Equal("deleted", deleted.Action);
        Assert.True(deleted.CanRestore);
        await Owned(user, (s, c) => s.RestoreAsync(c, deleted.Id, CancellationToken.None));
        Assert.Equal("Только по предоплате", (await Owned(user, (s, c) => s.ClientTermsAsync(c, clientId, CancellationToken.None))).Terms.Note);

        // Клиента с заявками на закупку не удалить из CRM (только в архив) — проверка в CrmService; здесь — внешний ключ на месте.
        Assert.True(await Db(db => db.ProcurementClientTerms.AnyAsync(t => t.ClientId == clientId)));
    }

    [PostgresFact]
    public async Task Journal_restores_previous_state()
    {
        var user = await UserAsync();
        var s1 = Unique();
        var id = await Owned(user, (s, c) => s.CreateTypeAsync(c,
            new ProcurementTypeInput($"jr-{s1}", $"Журнал {s1}", null, "Regular", 700, null, null, null, null, false, null), CancellationToken.None));
        var type = await Owned(user, (s, c) => s.TypeAsync(c, id, CancellationToken.None));
        await Owned(user, (s, c) => s.UpdateTypeAsync(c, id,
            new ProcurementTypeInput($"jr-{s1}", $"Журнал новое {s1}", "Описание", "Parts", 700, null, null, null, null, false, null, type.Version), CancellationToken.None));
        var changes = (await Owned(user, (s, c) => s.JournalAsync(c, ProcurementSetupService.TypeEntity, id, 1, 10, CancellationToken.None))).Items;
        Assert.Equal(["updated", "created"], changes.Select(x => x.Action));
        Assert.Equal(user.FullName, changes[0].Actor);
        Assert.True(changes[0].CanRestore);
        Assert.False(changes[1].CanRestore);

        await Owned(user, (s, c) => s.RestoreAsync(c, changes[0].Id, CancellationToken.None));
        type = await Owned(user, (s, c) => s.TypeAsync(c, id, CancellationToken.None));
        Assert.Equal(($"Журнал {s1}", "Regular", (string?)null), (type.Name, type.BaseKind, type.Description));
        Assert.Equal($"Журнал {s1}", (await Owned(user, (s, c) => s.WorkflowAsync(c, id, CancellationToken.None))).Name);
        Assert.Equal("restored", (await Owned(user, (s, c) => s.JournalAsync(c, ProcurementSetupService.TypeEntity, id, 1, 1, CancellationToken.None))).Items[0].Action);
        await Assert.ThrowsAsync<FieldValidationException>(() => Owned(user, (s, c) => s.RestoreAsync(c, changes[1].Id, CancellationToken.None)));

        // Восстановление проверяет права своей области.
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            As(user, [Permissions.ProcurementTerms], (s, c) => s.RestoreAsync(c, changes[0].Id, CancellationToken.None)));

        // Удалённое правило уведомления возвращается.
        var notifyId = await Owned(user, (s, c) => s.CreateNotificationAsync(c, new WorkflowNotificationRuleInput($"Просрочка {s1}", id, "payment.overdue",
            [new WorkflowAssignee(WorkflowAssigneeKinds.Initiator)], 1, "Просрочена оплата", null, true), CancellationToken.None));
        await Owned(user, (s, c) => s.DeleteNotificationAsync(c, notifyId, CancellationToken.None));
        var gone = (await Owned(user, (s, c) => s.JournalAsync(c, ProcurementSetupService.NotificationEntity, notifyId, 1, 1, CancellationToken.None))).Items[0];
        await Owned(user, (s, c) => s.RestoreAsync(c, gone.Id, CancellationToken.None));
        var back = Assert.Single(await Owned(user, (s, c) => s.NotificationsAsync(c, CancellationToken.None)), n => n.Name == $"Просрочка {s1}");
        Assert.Equal((id, 1, "payment.overdue"), (back.TypeId!.Value, back.OffsetDays!.Value, back.Event));

        // Календарь: день добавляется, меняется, удаляется и возвращается.
        var day = new DateOnly(2031, 3, 21);
        await Owned(user, (s, c) => s.SaveHolidayAsync(c, day, new WorkflowHolidayInput("Навруз"), CancellationToken.None));
        await Owned(user, (s, c) => s.SaveHolidayAsync(c, day, new WorkflowHolidayInput("Навруз (перенос)"), CancellationToken.None));
        Assert.Equal("Навруз (перенос)", Assert.Single(await Owned(user, (s, c) => s.HolidaysAsync(c, 2031, CancellationToken.None))).Name);
        await Owned(user, (s, c) => s.DeleteHolidayAsync(c, day, CancellationToken.None));
        Assert.Empty(await Owned(user, (s, c) => s.HolidaysAsync(c, 2031, CancellationToken.None)));
        var removed = (await Owned(user, (s, c) => s.JournalAsync(c, ProcurementSetupService.HolidayEntity, null, 1, 1, CancellationToken.None))).Items[0];
        await Owned(user, (s, c) => s.RestoreAsync(c, removed.Id, CancellationToken.None));
        Assert.Equal("Навруз (перенос)", Assert.Single(await Owned(user, (s, c) => s.HolidaysAsync(c, 2031, CancellationToken.None))).Name);

        // Системный вид документа: код не меняется, название — можно.
        var offer = (await Owned(user, (s, c) => s.DocumentTypesAsync(c, CancellationToken.None))).Single(d => d.Code == "offer");
        Assert.Contains("системного", (await Assert.ThrowsAsync<FieldValidationException>(() => Owned(user, (s, c) => s.UpdateDocumentTypeAsync(c, offer.Id,
            new ProcurementDocumentTypeInput("kp", offer.Name, offer.Formats, true, offer.SortOrder, offer.UpdatedAt), CancellationToken.None)))).Message);
        await Owned(user, (s, c) => s.UpdateDocumentTypeAsync(c, offer.Id,
            new ProcurementDocumentTypeInput("offer", "КП поставщика", offer.Formats, true, offer.SortOrder, offer.UpdatedAt), CancellationToken.None));
        await Assert.ThrowsAsync<FieldConflictException>(() => Owned(user, (s, c) => s.UpdateDocumentTypeAsync(c, offer.Id,
            new ProcurementDocumentTypeInput("offer", "КП", offer.Formats, true, offer.SortOrder, offer.UpdatedAt), CancellationToken.None)));
        var renamed = (await Owned(user, (s, c) => s.JournalAsync(c, ProcurementSetupService.DocumentEntity, offer.Id, 1, 1, CancellationToken.None))).Items[0];
        await Owned(user, (s, c) => s.RestoreAsync(c, renamed.Id, CancellationToken.None));
        Assert.Equal(offer.Name, (await Owned(user, (s, c) => s.DocumentTypesAsync(c, CancellationToken.None))).Single(d => d.Code == "offer").Name);
    }

    [PostgresFact]
    public async Task New_role_rights_are_granted_once()
    {
        // В тестовой базе системных ролей нет: «Директор» создаётся здесь со старым набором прав.
        var roleId = await Db(async db =>
        {
            var role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Name == SystemRoles.Director);
            if (role is null)
            {
                role = new Role { Name = SystemRoles.Director };
                role.Permissions.Add(new RolePermission { Code = Permissions.ProcurementRead });
                db.Roles.Add(role);
                await db.SaveChangesAsync();
            }

            return role.Id;
        });

        await Db(async db =>
        {
            await DbSeeder.ApplyRoleUpgradesAsync(db, CancellationToken.None);
            await db.SaveChangesAsync();
            return true;
        });
        var codes = await Db(db => db.Roles.Where(r => r.Id == roleId).SelectMany(r => r.Permissions.Select(p => p.Code)).ToListAsync());
        Assert.Contains(Permissions.ProcurementWorkflow, codes);
        Assert.Contains(Permissions.ProcurementTerms, codes);
        Assert.True(await Db(db => db.RoleUpgrades.AnyAsync(u => u.RoleId == roleId && u.Permission == Permissions.ProcurementWorkflow)));

        // Администратор снял право в редакторе ролей — при следующем запуске оно не возвращается.
        await Db(async db =>
        {
            var role = await db.Roles.Include(r => r.Permissions).FirstAsync(r => r.Id == roleId);
            foreach (var p in role.Permissions.Where(p => p.Code == Permissions.ProcurementWorkflow).ToList())
            {
                role.Permissions.Remove(p);
            }

            await db.SaveChangesAsync();
            await DbSeeder.ApplyRoleUpgradesAsync(db, CancellationToken.None);
            await db.SaveChangesAsync();
            return true;
        });
        codes = await Db(db => db.Roles.Where(r => r.Id == roleId).SelectMany(r => r.Permissions.Select(p => p.Code)).ToListAsync());
        Assert.DoesNotContain(Permissions.ProcurementWorkflow, codes);
        Assert.Contains(Permissions.ProcurementTerms, codes);
    }

    [PostgresFact]
    public async Task Lookups_and_names_need_setup_rights_and_include_archived_ids()
    {
        var user = await UserAsync();
        var s = Unique();
        var (clientId, archivedId, supplierId) = await Db(async db =>
        {
            var client = new CrmClient { Name = $"Поиск клиента {s}" };
            var archived = new CrmClient { Name = $"Архивный клиент {s}", ArchivedAt = DateTimeOffset.UtcNow };
            var supplier = new ProcurementSupplier { Name = $"Поиск поставщика {s}" };
            db.CrmClients.AddRange(client, archived);
            db.ProcurementSuppliers.Add(supplier);
            await db.SaveChangesAsync();
            return (client.Id, archived.Id, supplier.Id);
        });

        // Условия оплаты настраивает и тот, у кого нет права «Заявки»: поиск — по праву настроек.
        string[] terms = [Permissions.ProcurementTerms];
        var clients = await As(user, terms, (x, c) => x.ClientLookupAsync(c, s, CancellationToken.None));
        Assert.Equal([clientId], clients.Select(c => c.Id));
        var suppliers = await As(user, terms, (x, c) => x.SupplierLookupAsync(c, $"поставщика {s}", CancellationToken.None));
        Assert.Equal([supplierId], suppliers.Select(c => c.Id));

        // Имена по id — и у архивного клиента (его id могли сохранить в правиле раньше); неизвестный id просто не возвращается.
        var names = await As(user, terms, (x, c) => x.NamesAsync(c, new ProcurementSetupNamesInput([clientId, archivedId, Guid.NewGuid()], [supplierId]),
            CancellationToken.None));
        Assert.Equal($"Поиск клиента {s}", names.Clients[clientId]);
        Assert.Equal($"Архивный клиент {s}", names.Clients[archivedId]);
        Assert.Equal(2, names.Clients.Count);
        Assert.Equal($"Поиск поставщика {s}", names.Suppliers[supplierId]);

        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(user, [Permissions.ProcurementRead], (x, c) => x.ClientLookupAsync(c, null, CancellationToken.None)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(user, [Permissions.ProcurementManage], (x, c) =>
            x.NamesAsync(c, new ProcurementSetupNamesInput([clientId], null), CancellationToken.None)));
    }
}
