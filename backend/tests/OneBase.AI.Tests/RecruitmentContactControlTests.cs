using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Agents;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Telegram;
using OneBase.Application.Telegram;
using OneBase.Application.Telegram.Outbox;
using OneBase.Application.Telegram.Routing;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Telegram;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Telegram;
using OneBase.Infrastructure.Persistence;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// Запрет связи (DO_NOT_CONTACT) на настоящем PostgreSQL, с подставными моделью и Telegram: «не пишите мне» — ни ответа, ни вызова модели;
/// очередь HR отменена, отклик закрыт, собеседование отменено, диалог у HR навсегда; сотрудник и автоматика не могут отправить; проверка перед
/// отправкой атомарна с запретом (параллельная отправка ждёт блокировку и видит запрет); запрет переживает удаление данных и действует при
/// повторном появлении (Telegram, HH, вручную); снимает только HR с основанием.
/// </summary>
public class RecruitmentContactControlTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly TelegramPeerRef Peer = new(7301, TelegramChatType.Private, false, 91);

    private async Task<(IServiceScope Scope, OneBaseDbContext Db, RecruitmentContext Hr, Guid Sales)> StartAsync()
    {
        await fixture.ResetAsync();
        fixture.Clock.Now = null;
        var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await db.RecruitmentExceptions.ExecuteDeleteAsync();
        await db.ContactSuppressions.ExecuteDeleteAsync();
        await db.TelegramOutgoingMessages.ExecuteDeleteAsync();
        await db.Candidates.ExecuteDeleteAsync();
        await db.Vacancies.ExecuteDeleteAsync();
        await db.CalendarEvents.ExecuteDeleteAsync();
        foreach (var (code, name) in new[] { ("sales", "Продажи"), ("hr", "HR") })
        {
            if (!await db.Departments.AnyAsync(d => d.Code == code))
            {
                db.Departments.Add(new Department { Code = code, Name = name });
            }
        }

        await db.SaveChangesAsync();
        return (scope, db, new RecruitmentContext(fixture.AdminId, true, true, []), (await db.Departments.FirstAsync(d => d.Code == "sales")).Id);
    }

    private async Task<Guid> HrAccountAsync(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<OneBaseDbContext>();
        if (await db.TelegramAccountDepartments.AsNoTracking().Where(d => d.Department == "hr").Select(d => (Guid?)d.AccountId).FirstOrDefaultAsync() is { } existing)
        {
            return existing;
        }

        fixture.Telegram.Me = new TelegramMe(777_000_444, "onebase_hr_dnc", "HR");
        var accounts = sp.GetRequiredService<TelegramAccountService>();
        await accounts.SaveCredentialsAsync(123456, "0123456789abcdef0123456789abcdef", fixture.AdminId);
        var account = await accounts.CreateAccountAsync("HR DNC", fixture.AdminId);
        await accounts.StartLoginAsync(account.Id, "+998 90 000 00 44", fixture.AdminId);
        await accounts.SubmitCodeAsync(account.Id, fixture.Telegram.Code, fixture.AdminId);
        await sp.GetRequiredService<TelegramDepartmentService>().SaveAsync(account.Id, new TelegramDepartmentsInput(["hr"], "hr"), fixture.AdminId);
        return account.Id;
    }

    private TelegramIncoming Msg(Guid account, int id, string text, TelegramPeerRef? peer = null)
    {
        var p = peer ?? Peer;
        return new(account, p, "Нодира", id, p.PeerId, $"user_{p.PeerId}", $"Кандидат {p.PeerId}", text, fixture.Clock.GetUtcNow(), false, false);
    }

    private async Task DeliverAsync(TelegramIncoming m)
    {
        using var scope = fixture.Services.CreateScope();
        var route = await scope.ServiceProvider.GetRequiredService<TelegramMessageRouter>().RouteAsync(m, default);
        await scope.ServiceProvider.GetServices<ITelegramDepartmentHandler>().Single(h => h.Department == "hr").HandleAsync(m, route, default);
    }

    private async Task<Guid> OpenVacancyAsync(IServiceProvider sp, RecruitmentContext hr, Guid department)
    {
        var service = sp.GetRequiredService<RecruitmentService>();
        var vacancy = await service.CreateVacancyAsync(hr, new VacancyInput("Кассир", department, "Работа на кассе", "Опыт от года", "2/2", 5_000_000, 6_000_000,
            "Ташкент", "full", 1, null), default);
        await service.SetVacancyStatusAsync(hr, vacancy.Id, VacancyStatus.Open, default);
        await sp.GetRequiredService<InterviewService>().SetInterviewersAsync(hr, vacancy.Id, new InterviewersInput([fixture.AdminId]), default);
        return vacancy.Id;
    }

    private int SentTo(long peer) => fixture.Telegram.Sent.Count(s => s.Peer.PeerId == peer);

    [PostgresFact]
    public async Task Stop_request_blocks_every_send_cancels_queue_and_interview_and_survives_deletion_until_hr_lifts_it_with_a_basis()
    {
        var (scope, db, hr, sales) = await StartAsync();
        using var _ = scope;
        var sp = scope.ServiceProvider;
        var account = await HrAccountAsync(sp);
        var vacancyId = await OpenVacancyAsync(sp, hr, sales);
        var number = (await db.Vacancies.AsNoTracking().SingleAsync(v => v.Id == vacancyId)).Number;
        await RecruitmentFlowTests.EnableRecruiterAsync(sp);

        // Первое сообщение — ответ модели в очереди.
        fixture.Gateway.Script.Enqueue(_ => "{\"action\":\"reply\",\"message\":\"Здравствуйте! Есть ли у вас опыт работы кассиром?\"}");
        await DeliverAsync(Msg(account, 1, $"Здравствуйте, я по вакансии #V{number}"));
        var candidateId = (await db.Candidates.AsNoTracking().SingleAsync()).Id;
        var conversation = await db.TelegramConversations.AsNoTracking().SingleAsync();
        var application = await db.CandidateApplications.AsNoTracking().SingleAsync();
        Assert.Contains(await db.TelegramOutgoingMessages.AsNoTracking().ToListAsync(), m => m.Status == TelegramOutboxStatus.Pending);

        // В очереди ещё автоматическое напоминание; кандидату предложено собеседование.
        var outbox = sp.GetRequiredService<TelegramOutbox>();
        await outbox.EnqueueAsync(new OutboxRequest(account, Peer.PeerId, conversation.Id, TelegramDepartments.Hr, "followup", "Вы не ответили…", "test:followup", "ai",
            NotBefore: DateTimeOffset.UtcNow), default);
        var (interview, slots) = await sp.GetRequiredService<InterviewService>().ProposeAsync(application.Id, null, default);
        Assert.NotEmpty(slots);

        // «Больше не пишите мне» — сразу запрет, без модели и без ответа.
        var calls = fixture.Gateway.Calls.Count;
        await DeliverAsync(Msg(account, 2, "Больше не пишите мне, пожалуйста"));
        db.ChangeTracker.Clear();
        Assert.Equal(calls, fixture.Gateway.Calls.Count);
        var candidate = await db.Candidates.AsNoTracking().SingleAsync(c => c.Id == candidateId);
        Assert.True(candidate.DoNotContact);
        Assert.Equal("candidate", candidate.DoNotContactSource);
        Assert.Contains("Больше не пишите мне", candidate.DoNotContactReason);
        var rows = await db.TelegramOutgoingMessages.AsNoTracking().ToListAsync();
        Assert.All(rows, r => Assert.Equal(TelegramOutboxStatus.Cancelled, r.Status));
        Assert.All(rows, r => Assert.NotNull(r.Error));
        var closed = await db.CandidateApplications.AsNoTracking().SingleAsync();
        Assert.Equal((ApplicationStage.Withdrawn, "DO_NOT_CONTACT"), (closed.Stage, closed.CloseReason));
        Assert.NotNull(closed.ClosedAt);
        Assert.Equal(InterviewStatus.Cancelled, (await db.Interviews.AsNoTracking().SingleAsync(i => i.Id == interview.Id)).Status);
        Assert.Equal(TelegramConversationMode.Manual, (await db.TelegramConversations.AsNoTracking().SingleAsync()).Mode);
        var journal = await db.CandidateIntentEvents.AsNoTracking().SingleAsync(e => e.Action == "block");
        Assert.Equal(("DO_NOT_CONTACT", "rules", "done", "Больше не пишите мне, пожалуйста"), (journal.Intent, journal.Detector, journal.Result, journal.Text));
        Assert.True(journal.CancelledMessages >= 2);
        Assert.Equal(1, journal.CancelledInterviews);
        Assert.Equal("ru-Cyrl", journal.Language);
        Assert.True(await db.ContactSuppressions.AnyAsync(s => s.Kind == "telegram" && s.CandidateId == candidateId && s.LiftedAt == null));

        // Сотрудник HR не может отправить — понятная ошибка; автоматическое сообщение — строка «отменено», в Telegram ничего не уходит.
        var hrSend = await Assert.ThrowsAsync<FieldValidationException>(() => outbox.EnqueueAsync(new OutboxRequest(account, Peer.PeerId, conversation.Id,
            TelegramDepartments.Hr, "manual", "Здравствуйте!", "test:manual", "user", fixture.AdminId), default));
        Assert.Contains("просил больше не писать", hrSend.Message);
        var auto = await outbox.EnqueueAsync(new OutboxRequest(account, Peer.PeerId, conversation.Id, TelegramDepartments.Hr, "reminder", "Напоминаем…", "test:reminder",
            "system"), default);
        Assert.Equal(TelegramOutboxStatus.Cancelled, auto.Status);
        await sp.GetRequiredService<TelegramOutboxRunner>().RunOnceAsync(default);
        Assert.Equal(0, SentTo(Peer.PeerId));

        // Кандидат написал снова — ответа нет, HR получает исключение; через час диалог к AI не возвращается.
        await DeliverAsync(Msg(account, 3, "Здравствуйте ещё раз"));
        Assert.Equal(calls, fixture.Gateway.Calls.Count);
        Assert.Contains(await db.RecruitmentExceptions.AsNoTracking().ToListAsync(), e => e.DedupKey!.StartsWith("dnc-wrote:", StringComparison.Ordinal));
        fixture.Clock.Now = DateTimeOffset.UtcNow.AddHours(3);
        await sp.GetRequiredService<HrWaiting>().HandBackAsync(default);
        Assert.Equal(TelegramConversationMode.Manual, (await db.TelegramConversations.AsNoTracking().SingleAsync()).Mode);
        fixture.Clock.Now = null;

        // Данные кандидата удалены (срок хранения) — запрет остаётся: строки списка без кандидата, журнал удалён вместе с ним.
        await sp.GetRequiredService<RecruitmentService>().DeleteCandidateDataAsync(candidateId, "retention", null, default);
        Assert.False(await db.Candidates.AnyAsync());
        Assert.False(await db.CandidateIntentEvents.AnyAsync(e => e.CandidateId == candidateId));
        Assert.True(await db.ContactSuppressions.AnyAsync(s => s.Kind == "telegram" && s.CandidateId == null && s.LiftedAt == null));

        // Тот же человек пишет снова — новый кандидат сразу с запретом, модель не вызывается, ответа нет, HR — исключение.
        await DeliverAsync(Msg(account, 4, "Добрый день, есть вакансии?"));
        db.ChangeTracker.Clear();
        var again = await db.Candidates.AsNoTracking().SingleAsync();
        Assert.True(again.DoNotContact);
        Assert.Equal("suppression", again.DoNotContactSource);
        Assert.Equal(calls, fixture.Gateway.Calls.Count);
        Assert.False(await db.TelegramOutgoingMessages.AnyAsync(m => m.Status == TelegramOutboxStatus.Pending));
        Assert.Contains(await db.RecruitmentExceptions.AsNoTracking().ToListAsync(), e => e.DedupKey == $"dnc-reentry:{again.Id:N}");
        Assert.Contains(await db.CandidateIntentEvents.AsNoTracking().ToListAsync(), e => e.CandidateId == again.Id && e.Action == "reentry");

        // Снять запрет — только с основанием; после этого сотрудник снова может написать.
        var blocks = sp.GetRequiredService<ContactBlocks>();
        await Assert.ThrowsAsync<FieldValidationException>(() => blocks.LiftAsync(hr, again.Id, "просил", default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => blocks.LiftAsync(new RecruitmentContext(fixture.AdminId, true, false, []), again.Id,
            "Кандидат 02.12 сам написал: прошу снова рассмотреть меня", default));
        await blocks.LiftAsync(hr, again.Id, "Кандидат 02.12 сам написал в Telegram: «прошу снова рассмотреть меня»", default);
        db.ChangeTracker.Clear();
        Assert.False((await db.Candidates.AsNoTracking().SingleAsync()).DoNotContact);
        Assert.False(await db.ContactSuppressions.AnyAsync(s => s.LiftedAt == null));
        var conversationNow = await db.TelegramConversations.AsNoTracking().SingleAsync();
        var row = await outbox.EnqueueAsync(new OutboxRequest(account, Peer.PeerId, conversationNow.Id, TelegramDepartments.Hr, "manual", "Здравствуйте!", "test:manual-2",
            "user", fixture.AdminId), default);
        Assert.Equal(TelegramOutboxStatus.Pending, row.Status);
        Assert.Contains(await db.CandidateIntentEvents.AsNoTracking().ToListAsync(), e => e.Intent == "DO_NOT_CONTACT_LIFTED" && e.Detector == "hr");
    }

    [PostgresFact]
    public async Task Check_before_sending_and_the_block_are_serialized_so_a_parallel_send_cannot_slip_through()
    {
        var (scope, db, hr, sales) = await StartAsync();
        using var _ = scope;
        var sp = scope.ServiceProvider;
        var account = await HrAccountAsync(sp);
        await DeliverAsync(Msg(account, 11, "Здравствуйте")); // чат и диалог HR (AI выключен — без ответа)
        var conversation = await db.TelegramConversations.AsNoTracking().SingleAsync();
        await sp.GetRequiredService<TelegramOutbox>().EnqueueAsync(new OutboxRequest(account, Peer.PeerId, conversation.Id, TelegramDepartments.Hr, "reminder",
            "Напоминаем о собеседовании", "test:race", "system"), default);
        var sentBefore = SentTo(Peer.PeerId);

        // Запрет ставится под блокировкой собеседника (как в ContactBlocks) и ещё не зафиксирован — отправка ждёт.
        using var blocker = fixture.Services.CreateScope();
        var bdb = blocker.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var tx = await bdb.LockedTransactionAsync([ContactKeys.LockKey(Peer.PeerId)], default);
        bdb.ContactSuppressions.Add(new ContactSuppression
        {
            Kind = ContactKeys.Telegram, ValueHash = ContactKeys.Hash(ContactKeys.Telegram, Peer.PeerId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            Reason = "DO_NOT_CONTACT", Source = "candidate", CreatedAt = DateTimeOffset.UtcNow,
        });
        await bdb.SaveChangesAsync();

        using var sender = fixture.Services.CreateScope();
        var run = sender.ServiceProvider.GetRequiredService<TelegramOutboxRunner>().RunOnceAsync(default);
        await Task.Delay(700);
        Assert.False(run.IsCompleted); // ждёт блокировку
        Assert.Equal(sentBefore, SentTo(Peer.PeerId));

        await tx.CommitAsync(default);
        await tx.DisposeAsync();
        Assert.Equal(0, await run);
        Assert.Equal(sentBefore, SentTo(Peer.PeerId));
        var row = await db.TelegramOutgoingMessages.AsNoTracking().SingleAsync(m => m.IdempotencyKey == "test:race");
        Assert.Equal(TelegramOutboxStatus.Cancelled, row.Status);
        Assert.Equal(HrContactGate.BlockedText, row.Error);
    }

    [PostgresFact]
    public async Task Hh_import_and_manual_add_of_a_person_who_asked_to_stop_inherit_the_block()
    {
        var (scope, db, hr, sales) = await StartAsync();
        using var _ = scope;
        var sp = scope.ServiceProvider;
        var recruitment = sp.GetRequiredService<RecruitmentService>();
        var blocks = sp.GetRequiredService<ContactBlocks>();
        var vacancyId = await OpenVacancyAsync(sp, hr, sales);

        // Человек из HH (резюме r77, телефон) попросил не писать — HR поставил запрет; данные удалены.
        var first = await recruitment.IntakeAsync(new CandidateIntake("Азиз Рахимов", "Ташкент", null, null,
            [new IntakeContact(CandidateContactKind.Phone, "+998 90 123 45 67", true)], "hh", "r77", null, vacancyId, null), null, default);
        Assert.False(first.DoNotContact);
        var result = await blocks.BlockAsync(first.CandidateId, "hr", "Сказал по телефону: больше не звонить и не писать", null, fixture.AdminId, default);
        Assert.Equal(1, result.ClosedApplications);
        await recruitment.DeleteCandidateDataAsync(first.CandidateId, "retention", null, default);

        // Повторный импорт HH (тот же ID резюме) — запрет сразу, исключение для HR; отклик есть, но без автоматики.
        var hh = await recruitment.IntakeAsync(new CandidateIntake("Азиз Рахимов", null, null, null, [], "hh", "r77", null, vacancyId, null), null, default);
        Assert.True(hh.DoNotContact);
        Assert.True((await db.Candidates.AsNoTracking().SingleAsync(c => c.Id == hh.CandidateId)).DoNotContact);
        Assert.Contains(await db.RecruitmentExceptions.AsNoTracking().ToListAsync(), e => e.DedupKey == $"dnc-reentry:{hh.CandidateId:N}");
        await recruitment.DeleteCandidateDataAsync(hh.CandidateId, "retention", null, default);

        // Ручное добавление с тем же телефоном — запрет переходит, сотрудник видит его в ответе (исключения нет — добавил человек).
        var exceptionsBefore = await db.RecruitmentExceptions.CountAsync();
        var manual = await recruitment.IntakeAsync(new CandidateIntake("Азиз Р.", null, null, null,
            [new IntakeContact(CandidateContactKind.Phone, "90 123-45-67", false)], "manual", null, null, null, null), fixture.AdminId, default);
        Assert.True(manual.DoNotContact);
        Assert.Equal(exceptionsBefore, await db.RecruitmentExceptions.CountAsync());
        Assert.Contains(await db.CandidateIntentEvents.AsNoTracking().ToListAsync(), e => e.CandidateId == manual.CandidateId && e.Action == "reentry");

        // Другой человек — без запрета.
        var other = await recruitment.IntakeAsync(new CandidateIntake("Другой кандидат", null, null, null,
            [new IntakeContact(CandidateContactKind.Phone, "+998 91 765 43 21", false)], "manual", null, null, null, null), fixture.AdminId, default);
        Assert.False(other.DoNotContact);
    }

    // ---------- Этап 2: намерения в разговоре с AI-рекрутером ----------

    private static TelegramPeerRef PeerOf(long id) => new(id, TelegramChatType.Private, false, id + 5);

    /// <summary>Кандидат на вакансию по коду; первый ответ модели — вопрос о вакансии. Возвращает кандидата, отклик и диалог.</summary>
    private async Task<(Guid Candidate, Guid Application, Guid Conversation)> StartDialogAsync(OneBaseDbContext db, Guid account, Guid vacancyId, TelegramPeerRef peer, int first,
        string greeting = "Здравствуйте, я по вакансии", string reply = "Здравствуйте! Вам интересна вакансия кассира?")
    {
        var number = (await db.Vacancies.AsNoTracking().SingleAsync(v => v.Id == vacancyId)).Number;
        fixture.Gateway.Script.Enqueue(_ => $"{{\"action\":\"reply\",\"message\":\"{reply}\",\"intent\":{{\"code\":\"NONE\",\"confidence\":0}}}}");
        await DeliverAsync(Msg(account, first, $"{greeting} #V{number}", peer));
        db.ChangeTracker.Clear();
        var conversation = await db.TelegramConversations.AsNoTracking().SingleAsync(c => c.PeerId == peer.PeerId);
        var candidate = conversation.RelatedId!.Value;
        var application = await db.CandidateApplications.AsNoTracking().SingleAsync(a => a.CandidateId == candidate);
        return (candidate, application.Id, conversation.Id);
    }

    private static async Task<List<string>> TextsAsync(OneBaseDbContext db, Guid conversation) =>
        await db.TelegramOutgoingMessages.AsNoTracking().Where(m => m.ConversationId == conversation).OrderBy(m => m.CreatedAt).Select(m => m.Text).ToListAsync();

    [PostgresFact]
    public async Task Explicit_refusals_close_the_application_with_a_reason_and_one_short_confirmation_in_the_candidates_language_without_the_model()
    {
        var (scope, db, hr, sales) = await StartAsync();
        using var _ = scope;
        var sp = scope.ServiceProvider;
        var account = await HrAccountAsync(sp);
        var vacancyId = await OpenVacancyAsync(sp, hr, sales);
        await RecruitmentFlowTests.EnableRecruiterAsync(sp);

        const string ru = "Здравствуйте, я по вакансии";
        const string ruReply = "Здравствуйте! Вам интересна вакансия кассира?";
        (string Greeting, string Reply, string Text, string Code, string Ack)[] cases =
        [
            (ru, ruReply, "Не интересно", "NOT_INTERESTED", "По этой вакансии больше беспокоить не будем"),
            (ru, ruReply, "Спасибо, я уже нашёл работу", "FOUND_ANOTHER_JOB", "Поздравляем с новой работой"),
            (ru, ruReply, "Мне не подходит зарплата", "SALARY_MISMATCH", "По этой вакансии больше беспокоить не будем"),
            ("Ассалому алайкум, мен ушбу вакансия бўйича ёзяпман, менга қизиқ", "Ассалому алайкум! Сизда кассир бўлиб ишлаш тажрибаси борми?",
                "Мен бошқа иш топдим", "FOUND_ANOTHER_JOB", "Янги ишингиз билан табриклаймиз"),
            ("Assalomu alaykum, men ushbu vakansiya bo'yicha yozyapman, menga qiziq", "Assalomu alaykum! Sizda kassir bo'lib ishlash tajribasi bormi?",
                "Qiziq emas, rahmat", "NOT_INTERESTED", "boshqa bezovta qilmaymiz"),
        ];
        for (var i = 0; i < cases.Length; i++)
        {
            var (greeting, reply, text, code, ack) = cases[i];
            var peer = PeerOf(8100 + i);
            var (candidate, application, conversation) = await StartDialogAsync(db, account, vacancyId, peer, 100 + i * 10, greeting, reply);
            var calls = fixture.Gateway.Calls.Count;
            var before = (await TextsAsync(db, conversation)).Count;
            await DeliverAsync(Msg(account, 101 + i * 10, text, peer));
            db.ChangeTracker.Clear();

            Assert.Equal(calls, fixture.Gateway.Calls.Count); // без модели
            var app = await db.CandidateApplications.AsNoTracking().SingleAsync(a => a.Id == application);
            Assert.Equal((ApplicationStage.Withdrawn, code), (app.Stage, app.CloseReason));
            var texts = await TextsAsync(db, conversation);
            Assert.Equal(before + 1, texts.Count); // одно подтверждение
            Assert.True(texts[^1].Contains(ack, StringComparison.Ordinal), $"«{text}» → «{texts[^1]}»");
            var e = await db.CandidateIntentEvents.AsNoTracking().SingleAsync(x => x.CandidateId == candidate && x.Action == "close_application");
            Assert.Equal((code, "rules", "done", text), (e.Intent, e.Detector, e.Result, e.Text));
            Assert.False((await db.Candidates.AsNoTracking().SingleAsync(c => c.Id == candidate)).DoNotContact); // отказ от вакансии — не запрет связи
        }
    }

    [PostgresFact]
    public async Task Pause_cancels_the_interview_stops_reminders_recontacts_once_and_ends_when_the_candidate_writes()
    {
        var (scope, db, hr, sales) = await StartAsync();
        using var _ = scope;
        var sp = scope.ServiceProvider;
        var account = await HrAccountAsync(sp);
        var vacancyId = await OpenVacancyAsync(sp, hr, sales);
        await RecruitmentFlowTests.EnableRecruiterAsync(sp);
        var peer = PeerOf(8201);
        var (candidate, application, conversation) = await StartDialogAsync(db, account, vacancyId, peer, 200);
        var (interview, _) = await sp.GetRequiredService<InterviewService>().ProposeAsync(application, null, default);

        await DeliverAsync(Msg(account, 201, "Сейчас не могу, напишите через 2 недели", peer));
        db.ChangeTracker.Clear();
        var c = await db.Candidates.AsNoTracking().SingleAsync(x => x.Id == candidate);
        var tashkentToday = DateOnly.FromDateTime((DateTimeOffset.UtcNow + TimeSpan.FromHours(5)).DateTime);
        var day = tashkentToday.AddDays(14);
        Assert.Equal(new DateTimeOffset(day.ToDateTime(new TimeOnly(5, 0)), TimeSpan.Zero), c.ContactPausedUntil); // 10:00 по Ташкенту
        Assert.Equal(InterviewStatus.Cancelled, (await db.Interviews.AsNoTracking().SingleAsync(i => i.Id == interview.Id)).Status);
        Assert.Contains(day.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture), (await TextsAsync(db, conversation))[^1]);
        Assert.Null((await db.CandidateApplications.AsNoTracking().SingleAsync(a => a.Id == application)).ClosedAt); // отклик не закрыт

        // Пока пауза — автоматическое напоминание не уходит.
        var outbox = sp.GetRequiredService<TelegramOutbox>();
        var reminder = await outbox.EnqueueAsync(new OutboxRequest(account, peer.PeerId, conversation, TelegramDepartments.Hr, "followup", "Удалось подумать?", "test:pause-followup",
            "ai"), default);
        Assert.Equal(TelegramOutboxStatus.Cancelled, reminder.Status);
        Assert.Contains("связаться позже", reminder.Error);

        // Срок прошёл — одно повторное обращение, пауза снята; повтор автоматики второго не даёт.
        fixture.Clock.Now = c.ContactPausedUntil!.Value.AddMinutes(1);
        var automation = sp.GetRequiredService<RecruitmentAutomation>();
        await automation.RunAsync(default);
        await automation.RunAsync(default);
        db.ChangeTracker.Clear();
        var recontacts = await db.TelegramOutgoingMessages.AsNoTracking().Where(m => m.ConversationId == conversation && m.Kind == "recontact").ToListAsync();
        Assert.Single(recontacts);
        Assert.Contains("Вы просили написать позже", recontacts[0].Text);
        Assert.Null((await db.Candidates.AsNoTracking().SingleAsync(x => x.Id == candidate)).ContactPausedUntil);
        Assert.Contains(await db.CandidateIntentEvents.AsNoTracking().ToListAsync(), e => e.CandidateId == candidate && e.Action == "recontact" && e.Result == "done");

        // Новая пауза без даты (по-узбекски) — через 14 дней; кандидат написал сам — пауза снята, разговор идёт.
        fixture.Clock.Now = null;
        await DeliverAsync(Msg(account, 202, "Кейинроқ ёзинг", peer));
        db.ChangeTracker.Clear();
        Assert.NotNull((await db.Candidates.AsNoTracking().SingleAsync(x => x.Id == candidate)).ContactPausedUntil);
        Assert.Contains("напишем Вам", (await TextsAsync(db, conversation))[^1]); // язык переписки закреплён русский: короткое сообщение его не меняет
        fixture.Gateway.Script.Enqueue(_ => "{\"action\":\"reply\",\"message\":\"Рады, что вернулись! Есть ли опыт работы кассиром?\"}");
        await DeliverAsync(Msg(account, 203, "Здравствуйте, я готов продолжить", peer));
        db.ChangeTracker.Clear();
        Assert.Null((await db.Candidates.AsNoTracking().SingleAsync(x => x.Id == candidate)).ContactPausedUntil);
        Assert.Contains("Рады, что вернулись", (await TextsAsync(db, conversation))[^1]);
    }

    [PostgresFact]
    public async Task Model_understands_sarcasm_asks_one_clarifying_question_then_hands_off_and_blocks_contact_only_when_sure()
    {
        var (scope, db, hr, sales) = await StartAsync();
        using var _ = scope;
        var sp = scope.ServiceProvider;
        var account = await HrAccountAsync(sp);
        var vacancyId = await OpenVacancyAsync(sp, hr, sales);
        await RecruitmentFlowTests.EnableRecruiterAsync(sp);

        // Сарказм: правила молчат, модель неуверенно видит отказ — один уточняющий вопрос, статусы не меняются.
        var peer = PeerOf(8301);
        var (candidate, application, conversation) = await StartDialogAsync(db, account, vacancyId, peer, 300);
        fixture.Gateway.Script.Enqueue(m =>
        {
            Assert.Contains("intent", m[0].Content);
            return "{\"action\":\"reply\",\"message\":\"Правильно понимаю, что вакансия Вам не интересна?\",\"intent\":{\"code\":\"NOT_INTERESTED\",\"confidence\":0.6}}";
        });
        await DeliverAsync(Msg(account, 301, "Ну конечно, всю жизнь мечтал сидеть на кассе", peer));
        db.ChangeTracker.Clear();
        Assert.Null((await db.CandidateApplications.AsNoTracking().SingleAsync(a => a.Id == application)).ClosedAt);
        Assert.Contains("Правильно понимаю", (await TextsAsync(db, conversation))[^1]);
        Assert.Equal("clarify", (await db.CandidateIntentEvents.AsNoTracking().Where(e => e.CandidateId == candidate).OrderByDescending(e => e.CreatedAt).FirstAsync()).Action);

        // Снова неоднозначно — к HR (второго уточнения нет), отклик по-прежнему открыт.
        fixture.Gateway.Script.Enqueue(_ => "{\"action\":\"reply\",\"message\":\"Уточните, пожалуйста?\",\"intent\":{\"code\":\"NOT_INTERESTED\",\"confidence\":0.55}}");
        await DeliverAsync(Msg(account, 302, "ну такое", peer));
        db.ChangeTracker.Clear();
        Assert.Contains(await db.RecruitmentExceptions.AsNoTracking().ToListAsync(), e => e.CandidateId == candidate && e.Kind == "unclear");
        Assert.DoesNotContain("Уточните, пожалуйста?", await TextsAsync(db, conversation));
        Assert.Null((await db.CandidateApplications.AsNoTracking().SingleAsync(a => a.Id == application)).ClosedAt);

        // Возможно, просит не писать, но модель не уверена — ни запрета, ни сообщения; HR решает.
        var peer2 = PeerOf(8302);
        var (candidate2, _, conversation2) = await StartDialogAsync(db, account, vacancyId, peer2, 310);
        var before2 = (await TextsAsync(db, conversation2)).Count;
        fixture.Gateway.Script.Enqueue(_ => "{\"action\":\"reply\",\"message\":\"Понял Вас\",\"intent\":{\"code\":\"DO_NOT_CONTACT\",\"confidence\":0.7}}");
        await DeliverAsync(Msg(account, 311, "Устал я от этих поисков, честно", peer2));
        db.ChangeTracker.Clear();
        Assert.False((await db.Candidates.AsNoTracking().SingleAsync(x => x.Id == candidate2)).DoNotContact);
        Assert.Equal(before2, (await TextsAsync(db, conversation2)).Count);
        Assert.Contains(await db.RecruitmentExceptions.AsNoTracking().ToListAsync(), e => e.DedupKey!.StartsWith("dnc-maybe:", StringComparison.Ordinal));

        // Модель уверена, что просит не писать (правила фразу не знают) — запрет, сообщения модели не уходят.
        var peer3 = PeerOf(8303);
        var (candidate3, _, conversation3) = await StartDialogAsync(db, account, vacancyId, peer3, 320);
        fixture.Gateway.Script.Enqueue(_ => "{\"action\":\"reply\",\"message\":\"Хорошо, больше не будем\",\"intent\":{\"code\":\"DO_NOT_CONTACT\",\"confidence\":0.95}}");
        await DeliverAsync(Msg(account, 321, "Сколько можно, оставьте меня в покое со своей работой", peer3));
        db.ChangeTracker.Clear();
        var c3 = await db.Candidates.AsNoTracking().SingleAsync(x => x.Id == candidate3);
        Assert.True(c3.DoNotContact);
        Assert.All(await db.TelegramOutgoingMessages.AsNoTracking().Where(m => m.ConversationId == conversation3).ToListAsync(),
            m => Assert.Equal(TelegramOutboxStatus.Cancelled, m.Status));
        Assert.Equal("model", (await db.CandidateIntentEvents.AsNoTracking().SingleAsync(e => e.CandidateId == candidate3 && e.Action == "block")).Detector);
    }

    [PostgresFact]
    public async Task Short_refusal_is_decided_by_the_model_with_a_hint_and_no_show_and_failed_interview_follow_hr_decisions()
    {
        var (scope, db, hr, sales) = await StartAsync();
        using var _ = scope;
        var sp = scope.ServiceProvider;
        var account = await HrAccountAsync(sp);
        var vacancyId = await OpenVacancyAsync(sp, hr, sales);
        await RecruitmentFlowTests.EnableRecruiterAsync(sp);

        // «Не нужно» — неоднозначно для правил: модель получает подсказку и решает по переписке.
        var peer = PeerOf(8401);
        var (_, application, conversation) = await StartDialogAsync(db, account, vacancyId, peer, 400);
        fixture.Gateway.Script.Enqueue(m =>
        {
            Assert.Contains("Правила распознавания намерений", string.Join("\n", m.Select(x => x.Content)));
            return "{\"action\":\"reply\",\"message\":\"Понял, спасибо за ответ!\",\"intent\":{\"code\":\"NOT_INTERESTED\",\"confidence\":0.9}}";
        });
        await DeliverAsync(Msg(account, 401, "Не нужно", peer));
        db.ChangeTracker.Clear();
        Assert.Equal("NOT_INTERESTED", (await db.CandidateApplications.AsNoTracking().SingleAsync(a => a.Id == application)).CloseReason);
        Assert.Equal("Понял, спасибо за ответ!", (await TextsAsync(db, conversation))[^1]);

        // Неявка — не провал: отклик открыт, HR решает о повторной встрече.
        var interviews = sp.GetRequiredService<InterviewService>();
        var peer2 = PeerOf(8402);
        var (candidate2, application2, _) = await StartDialogAsync(db, account, vacancyId, peer2, 410);
        var (_, slots) = await interviews.ProposeAsync(application2, null, default);
        var booked = await interviews.BookAsync(application2, slots[0].StartsAt, null, null, null, default);
        await interviews.SetStatusAsync(hr, booked.Id, InterviewStatus.NoShow, default);
        db.ChangeTracker.Clear();
        Assert.Null((await db.CandidateApplications.AsNoTracking().SingleAsync(a => a.Id == application2)).ClosedAt);
        Assert.Contains(await db.CandidateIntentEvents.AsNoTracking().ToListAsync(), e => e.CandidateId == candidate2 && e.Intent == "INTERVIEW_NO_SHOW");
        Assert.Contains(await db.RecruitmentExceptions.AsNoTracking().ToListAsync(), e => e.DedupKey == $"noshow:{booked.Id:N}");

        // Не прошёл — по решению HR: отклик закрыт с причиной, кандидату ничего автоматически не уходит; AI знает и сам не сообщает.
        var peer3 = PeerOf(8403);
        var (candidate3, application3, conversation3) = await StartDialogAsync(db, account, vacancyId, peer3, 420);
        var (_, slots3) = await interviews.ProposeAsync(application3, null, default);
        var booked3 = await interviews.BookAsync(application3, slots3[0].StartsAt, null, null, null, default);
        var sentBefore = (await TextsAsync(db, conversation3)).Count;
        await interviews.SaveFeedbackAsync(hr, booked3.Id, new FeedbackInput(InterviewResult.Rejected, 2, 3, 2, null, "Мало опыта", "Не хватает опыта с кассой", null,
            ApplicationStage.Rejected), sp.GetRequiredService<RecruitmentService>(), default);
        db.ChangeTracker.Clear();
        var app3 = await db.CandidateApplications.AsNoTracking().SingleAsync(a => a.Id == application3);
        Assert.Equal((ApplicationStage.Rejected, "INTERVIEW_FAILED"), (app3.Stage, app3.CloseReason));
        Assert.Equal(sentBefore, (await TextsAsync(db, conversation3)).Count);
        Assert.Contains(await db.CandidateIntentEvents.AsNoTracking().ToListAsync(), e => e.CandidateId == candidate3 && e.Intent == "INTERVIEW_FAILED" && e.Detector == "hr");
        fixture.Gateway.Script.Enqueue(m =>
        {
            Assert.Contains("кандидат не прошёл", string.Join("\n", m.Select(x => x.Content)));
            return "{\"action\":\"handoff\",\"handoff_kind\":\"review\",\"message\":\"Коллеги сообщат решение здесь.\"}";
        });
        await DeliverAsync(Msg(account, 421, "Ну как, я прошёл собеседование?", peer3));
    }
}
