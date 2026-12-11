using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Domain.Recruitment;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Recruitment;
using OneBase.Infrastructure.Telegram;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// Этап 7 «HeadHunter AI Search» — платное открытие контактов на подставном HH: только с отдельным правом и после подтверждения, один раз на
/// резюме (повтор не списывает), защита от двойного и одновременного нажатия, скрытые контакты, запрет связи и суточное число — без запроса в
/// HH, «без ответа HH» — без повтора вслепую, «Проверить» — без нового списания, отказ HH — не списано и можно снова, журнал.
/// </summary>
[Collection(HhTestCollection.Name)]
public class RecruitmentHhContactsTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly MethodInfo Parse = typeof(TelegramAccountService).Assembly.GetType("OneBase.Infrastructure.Recruitment.HhClient")!
        .GetMethod("Resume", BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>Сервис отраслевого анализа на том же контексте базы (тесты собирают сервисы вручную).</summary>
    internal static HhMatchEvaluator Evaluator(OneBaseDbContext db, HhSearchStore store, IServiceProvider sp) =>
        new(db, store, sp.GetRequiredService<IAuditLogger>(), TimeProvider.System, NullLogger<HhMatchEvaluator>.Instance);

    private static HhResumeData Found(string id, bool hidden = false) =>
        (HhResumeData)Parse.Invoke(null, [JsonSerializer.SerializeToElement(FakeHh.FoundResume(id, false, hidden)), false])!;

    private sealed record Ctx(IServiceScope Scope, OneBaseDbContext Db, RecruitmentContext Hr, RecruitmentContext Manager, HhSearchStore Store, HhContacts Contacts,
        FakeHh Fake, Guid A, Guid S1, Guid S2, Func<HhContacts> NewContacts) : IDisposable
    {
        public void Dispose() => Scope.Dispose();
    }

    private async Task<Ctx> StartAsync()
    {
        await fixture.ResetAsync();
        typeof(HhQuotaGuard).GetMethod("ClearPauses", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        foreach (var task in new Func<Task>[]
                 {
                     () => db.HhProspects.ExecuteDeleteAsync(), () => db.HhContactOpenings.ExecuteDeleteAsync(), () => db.HhSearchSettings.ExecuteDeleteAsync(),
                     () => db.HhConnections.ExecuteDeleteAsync(), () => db.HhApiCalls.ExecuteDeleteAsync(), () => db.Candidates.ExecuteDeleteAsync(),
                     () => db.Vacancies.ExecuteDeleteAsync(),
                 })
        {
            await task();
        }

        if (!await db.Departments.AnyAsync(d => d.Code == "it"))
        {
            db.Departments.Add(new OneBase.Domain.Identity.Department { Code = "it", Name = "ИТ" });
            await db.SaveChangesAsync();
        }

        var fake = new FakeHh();
        var type = typeof(TelegramAccountService).Assembly.GetType("OneBase.Infrastructure.Recruitment.HhClient")!;
        HhService Hh(OneBaseDbContext context) => new(context, (IHhApi)Activator.CreateInstance(type, new HttpClient(fake))!,
            new HhQuotaGuard(context, fixture.Clock, NullLogger<HhQuotaGuard>.Instance), sp.GetRequiredService<IDataProtectionProvider>(),
            sp.GetRequiredService<RecruitmentService>(), sp.GetRequiredService<RecruitmentExceptions>(), sp.GetRequiredService<IAuditLogger>(), fixture.Clock,
            NullLogger<HhService>.Instance);
        var hh = Hh(db);
        var hr = new RecruitmentContext(fixture.AdminId, true, true, []);
        await hh.SaveSettingsAsync(hr, new HhSettingsInput("client-1", "secret-1", "https://onebase.example.com/hr/recruitment/hh/callback", "dev@example.com", true), default);
        var url = await hh.StartConnectAsync(hr, default);
        await hh.CompleteConnectAsync(hr, "code-1", Uri.UnescapeDataString(url.Split("state=")[1].Split('&')[0]), default);

        var it = (await db.Departments.FirstAsync(d => d.Code == "it")).Id;
        var recruitment = sp.GetRequiredService<RecruitmentService>();
        var vacancy = await recruitment.CreateVacancyAsync(hr, new VacancyInput("Системный администратор", it, "Поддержка", "Windows Server", "5/2", 8_000_000, 12_000_000,
            "Ташкент", "full", 1, null), default);
        await recruitment.SetVacancyStatusAsync(hr, vacancy.Id, VacancyStatus.Open, default);
        var store = sp.GetRequiredService<HhSearchStore>();
        // Здесь проверяется механика открытия контактов: пороги вакансии допускают всех (отбор по отраслевому анализу — HhContactEligibilityTests).
        await store.SaveVacancySearchAsync(hr, vacancy.Id, new HhVacancySearchInput(Thresholds: new MatchThresholds(3, 2, 1, 0)), default);
        var s1 = await store.UpsertFoundAsync(Found("s1"), vacancy.Id, null, 1, default);
        var s2 = await store.UpsertFoundAsync(Found("s2"), vacancy.Id, null, 2, default);
        db.ChangeTracker.Clear();

        HhContacts Contacts(OneBaseDbContext context, HhService service)
        {
            var contactsStore = new HhSearchStore(context, sp.GetRequiredService<IDataProtectionProvider>(), sp.GetRequiredService<IAuditLogger>(), fixture.Clock);
            return new(context, contactsStore, Evaluator(context, contactsStore, sp), service, new HhQuotaGuard(context, fixture.Clock, NullLogger<HhQuotaGuard>.Instance),
                sp.GetRequiredService<IAuditLogger>(), fixture.Clock, NullLogger<HhContacts>.Instance);
        }
        HhContacts Fresh()
        {
            var other = fixture.Services.CreateScope().ServiceProvider.GetRequiredService<OneBaseDbContext>();
            return Contacts(other, Hh(other));
        }

        return new Ctx(scope, db, hr, hr with { CanOpenHhContacts = true }, store, Contacts(db, hh), fake, vacancy.Id, s1.ProspectId, s2.ProspectId, Fresh);
    }

    /// <summary>То же резюме, но с другой датой обновления (дней назад) и статусом поиска работы — как его прислал бы HH при следующем поиске.</summary>
    private static HhResumeData Seen(string id, int daysAgo, string? status) =>
        (HhResumeData)Parse.Invoke(null, [JsonSerializer.SerializeToElement(FakeHh.FoundResume(id, false, false,
            updatedAt: DateTimeOffset.UtcNow.AddDays(-daysAgo).ToOffset(TimeSpan.FromHours(5)).ToString("yyyy-MM-dd'T'HH:mm:sszzz").Remove(22, 1), jobStatus: status)), false])!;

    [PostgresFact]
    public async Task Contacts_are_not_opened_when_the_resume_is_stale_or_the_person_is_not_looking_for_a_job()
    {
        using var c = await StartAsync();

        // s1 на HH поставил «Не ищет работу» — окно подтверждения объясняет, открыть нельзя, в HH ничего не уходит.
        await c.Store.UpsertFoundAsync(Seen("s1", 3, "not_looking_for_job"), c.A, null, 1, default);
        c.Db.ChangeTracker.Clear();
        var quote = await c.Contacts.QuoteAsync(c.Manager, c.S1, c.A, default);
        Assert.Equal((false, "not_looking", "not_looking_for_job"), (quote.CanOpen, quote.Freshness, quote.JobSearchStatus));
        Assert.Contains("«Не ищет работу»", quote.Blocked);
        var refused = await Assert.ThrowsAsync<FieldValidationException>(() => c.Contacts.OpenAsync(c.Manager, c.S1, c.A, default));
        Assert.Contains("ничего не списано", refused.Message);

        // s2: резюме обновлялось 150 дней назад (5 месяцев) — дольше 60 дней: не открываем, в окне — дата и срок.
        await c.Store.UpsertFoundAsync(Seen("s2", 150, "active_search"), c.A, null, 2, default);
        c.Db.ChangeTracker.Clear();
        quote = await c.Contacts.QuoteAsync(c.Manager, c.S2, c.A, default);
        Assert.Equal((false, "stale", 60), (quote.CanOpen, quote.Freshness, quote.MaxResumeAgeDays));
        Assert.Contains("150 дн. назад", quote.Blocked);
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Contacts.OpenAsync(c.Manager, c.S2, c.A, default));
        Assert.Equal((0, 0), (ContactRequests(c.Fake, "s1"), ContactRequests(c.Fake, "s2")));
        Assert.False(await c.Db.HhContactOpenings.AnyAsync());

        // Список и карточка показывают то же: «не ищет» и «устарело».
        var page = await c.Scope.ServiceProvider.GetRequiredService<HhProspects>().ListAsync(c.Hr, new HhProspectQuery(), default);
        Assert.Equal(("not_looking", "stale"), (page.Items.Single(i => i.Id == c.S1).Freshness, page.Items.Single(i => i.Id == c.S2).Freshness));

        // Резюме обновили месяц назад и он снова ищет работу — можно (после подтверждения HR).
        await c.Store.UpsertFoundAsync(Seen("s1", 30, "looking_for_offers"), c.A, null, 1, default);
        c.Db.ChangeTracker.Clear();
        quote = await c.Contacts.QuoteAsync(c.Manager, c.S1, c.A, default);
        Assert.Equal((true, "fresh"), (quote.CanOpen, quote.Freshness));
        Assert.Equal("Opened", (await c.Contacts.OpenAsync(c.Manager, c.S1, c.A, default)).Status);
        Assert.Equal(1, ContactRequests(c.Fake, "s1"));
    }

    private static int ContactRequests(FakeHh fake, string id) => fake.Requests.Count(r => r.Url.Contains($"/resumes/{id}?with_contact=", StringComparison.Ordinal));

    [PostgresFact]
    public async Task Contacts_open_only_with_the_right_after_confirmation_and_never_twice()
    {
        using var c = await StartAsync();

        // «Управление» подбором без отдельного права — ни окна подтверждения, ни открытия.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => c.Contacts.QuoteAsync(c.Hr, c.S1, null, default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => c.Contacts.OpenAsync(c.Hr, c.S1, null, default));

        // Окно подтверждения: кандидат, вакансия, что будет списано, сколько осталось; в HH — ничего.
        var quote = await c.Contacts.QuoteAsync(c.Manager, c.S1, c.A, default);
        Assert.True(quote.CanOpen);
        Assert.Equal(("Системный администратор", "Ташкент", 10), (quote.Title, quote.Area, quote.ContactsLeftToday));
        Assert.Contains("1 контакт", quote.Cost);
        Assert.NotNull(quote.VacancyCode);
        Assert.Equal(0, ContactRequests(c.Fake, "s1"));

        // Открытие: один запрос по ссылке HH; ФИО и контакты — зашифрованы; журнал «открыто», кто подтвердил; ответ — заодно полное резюме.
        var opened = await c.Contacts.OpenAsync(c.Manager, c.S1, c.A, default);
        Assert.Equal("Opened", opened.Status);
        Assert.Equal(("Иванов Алексей", 2), (opened.Contacts!.FullName, opened.Contacts.Contacts.Count));
        Assert.Equal(1, ContactRequests(c.Fake, "s1"));
        c.Db.ChangeTracker.Clear();
        var person = await c.Db.HhProspects.AsNoTracking().SingleAsync(p => p.Id == c.S1);
        Assert.Equal(fixture.AdminId, person.ContactsOpenedById);
        Assert.DoesNotContain("Алексей", person.ProtectedContacts);
        var opening = await c.Db.HhContactOpenings.AsNoTracking().SingleAsync();
        Assert.Equal((HhContactOpeningStatus.Opened, fixture.AdminId, c.A, 200), (opening.Status, opening.UserId, opening.VacancyId!.Value, opening.HttpStatus!.Value));
        Assert.NotNull(opening.SentAt);
        var resume = await c.Db.HhProspectResumes.AsNoTracking().SingleAsync(r => r.ResumeId == "s1");
        Assert.True(resume.Full);
        Assert.DoesNotContain("Алексей", resume.RawJson);
        Assert.DoesNotContain("111-22-33", resume.DataJson);
        var paid = await c.Db.HhApiCalls.AsNoTracking().SingleAsync(x => x.Operation == HhOperations.Contacts);
        Assert.Equal((HhOperations.Paid, "manual", true), (paid.Cost, paid.Trigger, paid.Allowed));
        Assert.Contains(await c.Db.HhProspectEvents.AsNoTracking().Where(e => e.ProspectId == c.S1).Select(e => e.Kind).ToListAsync(), k => k == "contacts_opened");

        // Повторно — те же контакты, без запроса в HH и без списания.
        var again = await c.Contacts.OpenAsync(c.Manager, c.S1, c.A, default);
        Assert.Equal(("Opened", "Иванов Алексей"), (again.Status, again.Contacts!.FullName));
        Assert.Equal(1, ContactRequests(c.Fake, "s1"));
        var after = await c.Contacts.QuoteAsync(c.Manager, c.S1, null, default);
        Assert.Equal((false, true), (after.CanOpen, after.AlreadyOpened));

        var journal = Assert.Single(await c.Contacts.JournalAsync(c.Hr, 10, default));
        Assert.Equal(("Opened", "Администратор", "s1"), (journal.Status, journal.User, journal.ResumeId));
    }

    [PostgresFact]
    public async Task Double_and_parallel_clicks_hidden_contacts_do_not_contact_and_daily_number_send_nothing()
    {
        using var c = await StartAsync();

        // Одновременное нажатие двумя сотрудниками: в HH уходит один запрос (уникальный индекс журнала), второй — отказ.
        var first = c.NewContacts();
        var second = c.NewContacts();
        var results = await Task.WhenAll(Try(() => first.OpenAsync(c.Manager, c.S1, null, default)), Try(() => second.OpenAsync(c.Manager, c.S1, null, default)));
        Assert.Equal(1, ContactRequests(c.Fake, "s1"));
        Assert.Single(results, r => r is HhContactResult { Status: "Opened" });
        Assert.Single(results, r => r is FieldConflictException or FieldValidationException);
        Assert.Equal(1, await c.Db.HhContactOpenings.CountAsync(o => o.ResumeId == "s1" && o.Status == HhContactOpeningStatus.Opened));

        // Двойное нажатие: открытие уже идёт (запись «подтверждено» свежая) — второй запрос не уходит.
        c.Db.HhContactOpenings.Add(new HhContactOpening { ProspectId = c.S2, ResumeId = "s2", UserId = fixture.AdminId, Status = HhContactOpeningStatus.Confirmed, CreatedAt = DateTimeOffset.UtcNow });
        await c.Db.SaveChangesAsync();
        Assert.Contains("уже открываются", (await Assert.ThrowsAsync<FieldValidationException>(() => c.Contacts.OpenAsync(c.Manager, c.S2, null, default))).Message);
        Assert.Equal(0, ContactRequests(c.Fake, "s2"));

        // Сервер упал до отправки («подтверждено» давно) — ничего не списано: запись закрывается, открыть можно.
        await c.Db.HhContactOpenings.Where(o => o.ResumeId == "s2").ExecuteUpdateAsync(u => u.SetProperty(o => o.CreatedAt, DateTimeOffset.UtcNow.AddMinutes(-5)));
        c.Db.ChangeTracker.Clear();
        await c.Store.SaveSettingsAsync(c.Hr, new HhSearchSettingsInput(ContactsPerDay: 1), default);

        // Суточное число (1) уже израсходовано на s1 — запрос не уходит, «не открыто» с причиной.
        var limited = await c.Contacts.OpenAsync(c.Manager, c.S2, null, default);
        Assert.Equal("Failed", limited.Status);
        Assert.Contains("Суточное число", limited.Message);
        Assert.Equal(0, ContactRequests(c.Fake, "s2"));
        Assert.Contains(await c.Db.HhContactOpenings.AsNoTracking().Where(o => o.ResumeId == "s2").Select(o => o.Error).ToListAsync(), e => e!.Contains("Прервано до отправки"));
        Assert.False((await c.Contacts.QuoteAsync(c.Manager, c.S2, null, default)).CanOpen);

        // Соискатель скрыл телефоны и почту — не открываем (списание без данных); попытка — в журнал.
        var hidden = await c.Store.UpsertFoundAsync(Found("s3", hidden: true), c.A, null, 3, default);
        Assert.Contains("скрыл телефоны и почту", (await Assert.ThrowsAsync<FieldValidationException>(() => c.Contacts.OpenAsync(c.Manager, hidden.ProspectId, null, default))).Message);
        Assert.Equal(HhContactOpeningStatus.Hidden, (await c.Db.HhContactOpenings.AsNoTracking().SingleAsync(o => o.ResumeId == "s3")).Status);

        // Запрет связи — не открываем.
        var dnc = await c.Store.UpsertFoundAsync(Found("s4"), c.A, null, 4, default);
        await c.Db.HhProspects.Where(p => p.Id == dnc.ProspectId).ExecuteUpdateAsync(u => u.SetProperty(p => p.DoNotContact, true));
        c.Db.ChangeTracker.Clear();
        Assert.Contains("запрет связи", (await Assert.ThrowsAsync<FieldValidationException>(() => c.Contacts.OpenAsync(c.Manager, dnc.ProspectId, null, default))).Message);
        Assert.Equal(0, ContactRequests(c.Fake, "s3") + ContactRequests(c.Fake, "s4"));
    }

    [PostgresFact]
    public async Task No_answer_is_never_retried_blindly_and_check_resolves_it_without_a_new_charge()
    {
        using var c = await StartAsync();

        // HH списал контакт, но ответил 500 — «без ответа»: повторно не открываем.
        c.Fake.Contacts = "charged500";
        var uncertain = await c.Contacts.OpenAsync(c.Manager, c.S1, null, default);
        Assert.Equal("Uncertain", uncertain.Status);
        Assert.Contains("вслепую", (await Assert.ThrowsAsync<FieldValidationException>(() => c.Contacts.OpenAsync(c.Manager, c.S1, null, default))).Message);
        Assert.False((await c.Contacts.QuoteAsync(c.Manager, c.S1, null, default)).CanOpen);
        Assert.Equal(1, ContactRequests(c.Fake, "s1"));

        // «Проверить» — обычный просмотр резюме: контакты видны (компания их открыла) — сохранены, без нового списания.
        var checkedOk = await c.Contacts.CheckAsync(c.Manager, c.S1, default);
        Assert.Equal(("Opened", "Иванов Алексей"), (checkedOk.Status, checkedOk.Contacts!.FullName));
        Assert.Equal(1, ContactRequests(c.Fake, "s1"));
        Assert.Equal(HhContactOpeningStatus.Opened, (await c.Db.HhContactOpenings.AsNoTracking().SingleAsync(o => o.ResumeId == "s1")).Status);

        // 500 без списания — «без ответа»; проверка: контактов нет — «не открыто», ничего не списано; можно снова — и открывается.
        c.Fake.Contacts = "error500";
        Assert.Equal("Uncertain", (await c.Contacts.OpenAsync(c.Manager, c.S2, null, default)).Status);
        var notOpened = await c.Contacts.CheckAsync(c.Manager, c.S2, default);
        Assert.Equal("Failed", notOpened.Status);
        Assert.Contains("ничего не списано", notOpened.Message);
        c.Fake.Contacts = "ok";
        Assert.Equal("Opened", (await c.Contacts.OpenAsync(c.Manager, c.S2, null, default)).Status);
        Assert.Equal(2, ContactRequests(c.Fake, "s2"));

        // Обрыв соединения — тоже «без ответа»; отказ HH (403 нет права на контакты) — «не открыто», не списано, можно снова.
        var s5 = await c.Store.UpsertFoundAsync(Found("s5"), c.A, null, 5, default);
        c.Fake.Contacts = "network";
        Assert.Equal("Uncertain", (await c.Contacts.OpenAsync(c.Manager, s5.ProspectId, null, default)).Status);
        var s6 = await c.Store.UpsertFoundAsync(Found("s6"), c.A, null, 6, default);
        c.Fake.Contacts = "forbidden";
        var refused = await c.Contacts.OpenAsync(c.Manager, s6.ProspectId, null, default);
        Assert.Equal("Failed", refused.Status);
        Assert.Contains("нет права смотреть контакты", refused.Message);
        Assert.True((await c.Contacts.QuoteAsync(c.Manager, s6.ProspectId, null, default)).CanOpen);
        Assert.Null((await c.Db.HhConnections.AsNoTracking().SingleAsync()).GuardTrippedAt); // отклики не останавливаются

        var journal = await c.Contacts.JournalAsync(c.Hr, 50, default);
        Assert.Contains(journal, j => j.Status == "Uncertain" && j.ResumeId == "s5");
        Assert.Contains(journal, j => j.Status == "Failed" && j.ResumeId == "s6" && j.Error!.Contains("контакты"));
    }

    private static async Task<object> Try(Func<Task<HhContactResult>> call)
    {
        try
        {
            return await call();
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}
