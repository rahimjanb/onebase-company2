using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Telegram;
using OneBase.Application.Telegram;
using OneBase.Application.Telegram.Outbox;
using OneBase.Application.Telegram.Routing;
using OneBase.Domain.Telegram;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Telegram;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// AI-рекрутер говорит только с людьми в личных сообщениях: служебный чат Telegram (коды входа, 777000), боты, группы и каналы — ни
/// кандидата, ни диалога, ни ответа; служебного чата нет в списках диалогов и чатов, даже если диалог с ним открыли раньше. Очередь исходящих
/// HR не отправит ответ AI или автосообщение никуда, кроме личного чата с человеком.
/// </summary>
public class RecruiterPeopleOnlyTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private readonly HrHarness _hr = new(fixture, 8_100_000);

    private static readonly TelegramPeerRef Service = new(TelegramRules.ServiceUserId, TelegramChatType.Private, false, 5);
    private static readonly TelegramPeerRef Bot = new(8_200_001, TelegramChatType.Private, false, 6);
    private static readonly TelegramPeerRef Group = new(8_300_001, TelegramChatType.Group, true, 7);
    private static readonly TelegramPeerRef Channel = new(8_300_002, TelegramChatType.Channel, true, 8);

    private TelegramIncoming Msg(TelegramPeerRef chat, int id, long? from, string text, bool fromBot = false) =>
        new(_hr.Account, chat, chat.Type == TelegramChatType.Private ? "Собеседник" : "Работа в Ташкенте", id, from, null, "Собеседник", text,
            fixture.Clock.GetUtcNow(), false, false, null, fromBot);

    /// <summary>Как в работе: маршрутизатор → обработчик подразделения маршрута (у служебных — подразделение номера по умолчанию, HR).</summary>
    private async Task<TelegramRoute> DeliverAsync(TelegramIncoming m)
    {
        using var scope = fixture.Services.CreateScope();
        var route = await scope.ServiceProvider.GetRequiredService<TelegramMessageRouter>().RouteAsync(m, default);
        var handler = scope.ServiceProvider.GetServices<ITelegramDepartmentHandler>().Single(h => h.Department == TelegramDepartments.Hr);
        await handler.HandleAsync(m, route, default);
        return route;
    }

    [PostgresFact]
    public async Task Recruiter_answers_only_people_in_private_chats()
    {
        var (scope, db) = await _hr.StartAsync();
        using var _ = scope;
        var calls = fixture.Gateway.Calls.Count;

        // Код входа: служебный аккаунт не помечен ботом (отправителя нет в памяти приёма) — всё равно не собеседник.
        var service = await DeliverAsync(Msg(Service, 1, TelegramRules.ServiceUserId, "Код для входа в Telegram: 12345. Никому не давайте код."));
        await DeliverAsync(Msg(Bot, 1, Bot.PeerId, "Здравствуйте! Чем могу помочь?", fromBot: true));
        // Группа и канал: человек пишет «ищу работу» в группе, которая не источник лидов, и пост канала — AI молчит.
        await DeliverAsync(Msg(Group, 1, 8_200_002, "Здравствуйте, ищу работу водителем"));
        await DeliverAsync(Msg(Channel, 1, null, "Вакансия: водитель-экспедитор"));
        await _hr.SendQueuedAsync();

        Assert.Equal("service", service.Reason);
        Assert.Null(service.ConversationId);
        Assert.Equal(calls, fixture.Gateway.Calls.Count); // модель ни разу не спрошена
        Assert.False(await db.TelegramConversations.AnyAsync(c => c.PeerId == TelegramRules.ServiceUserId || c.PeerId == Bot.PeerId));
        Assert.Empty(await db.Candidates.ToListAsync());
        Assert.Empty(await db.TelegramOutgoingMessages.ToListAsync());
        Assert.Empty(await db.TelegramConversationMessages.ToListAsync());

        // Человек в личке — как раньше: кандидат и ответ рекрутера.
        var person = _hr.NewChat();
        await _hr.HelloAsync(person);
        Assert.Single(await HrHarness.SentAsync(db, person));
        Assert.Single(await db.Candidates.ToListAsync());
        Assert.All(await db.TelegramOutgoingMessages.ToListAsync(), m => Assert.Equal(person.Peer.PeerId, m.PeerId));
    }

    [PostgresFact]
    public async Task Service_chat_opened_earlier_is_hidden_and_stays_silent()
    {
        var (scope, db) = await _hr.StartAsync();
        using var _ = scope;
        var sp = scope.ServiceProvider;
        var earlier = fixture.Clock.GetUtcNow().AddDays(-1);
        // Как было до правила: служебный чат и бот попали в чаты номера и в диалоги HR.
        db.TelegramChats.AddRange(
            new TelegramChat { AccountId = _hr.Account, PeerId = Service.PeerId, Type = TelegramChatType.Private, Title = "Telegram", CanSend = false,
                CannotSendReason = TelegramRules.ServiceChatReason, SyncedAt = earlier },
            new TelegramChat { AccountId = _hr.Account, PeerId = Bot.PeerId, Type = TelegramChatType.Private, Title = "Какой-то бот", CanSend = false,
                CannotSendReason = TelegramRules.BotChatReason, SyncedAt = earlier });
        var old = new[] { Service.PeerId, Bot.PeerId }.Select(peer => new TelegramConversation
        {
            AccountId = _hr.Account, PeerId = peer, ChatType = TelegramChatType.Private, TelegramUserId = peer, Department = TelegramDepartments.Hr,
            RouteReason = "default", LastMessageAt = earlier, LastInboundAt = earlier,
        }).ToList();
        db.TelegramConversations.AddRange(old);
        await db.SaveChangesAsync();
        db.TelegramConversationMessages.AddRange(old.Select(c => new TelegramConversationMessage
        {
            ConversationId = c.Id, AccountId = _hr.Account, PeerId = c.PeerId, MessageId = 1, Direction = TelegramMessageDirection.In, Text = "Код: 12345",
            Author = "candidate", SentAt = earlier,
        }));
        await db.SaveChangesAsync();

        var person = _hr.NewChat();
        await _hr.HelloAsync(person);
        var calls = fixture.Gateway.Calls.Count;
        var touched = (await db.TelegramConversations.AsNoTracking().SingleAsync(c => c.PeerId == Service.PeerId)).LastMessageAt;
        await DeliverAsync(Msg(Service, 2, TelegramRules.ServiceUserId, "Новый вход в аккаунт. Код: 67890."));
        await _hr.SendQueuedAsync();

        // Новое сообщение в старом служебном диалоге: не сохраняется, диалог не поднимается наверх, модель не спрошена, ответа нет.
        Assert.Equal(calls, fixture.Gateway.Calls.Count);
        Assert.Equal(1, await db.TelegramConversationMessages.CountAsync(m => m.PeerId == Service.PeerId));
        Assert.Equal(touched, (await db.TelegramConversations.AsNoTracking().SingleAsync(c => c.PeerId == Service.PeerId)).LastMessageAt);
        Assert.False(await db.TelegramOutgoingMessages.AnyAsync(m => m.PeerId == Service.PeerId));

        // В «Диалогах Telegram» и счётчике непрочитанных — только человек; в чатах номера и в диалогах номера служебного чата нет.
        var dialogs = sp.GetRequiredService<HrDialogService>();
        var rows = await dialogs.ListAsync(_hr.Hr, null, default);
        Assert.Equal([person.Peer.PeerId], await db.TelegramConversations.Where(c => rows.Select(r => r.Id).Contains(c.Id)).Select(c => c.PeerId).ToListAsync());
        Assert.Equal(1, await dialogs.UnreadDialogsAsync(_hr.Hr, default));
        Assert.Equal(1, (await dialogs.SummaryAsync(_hr.Hr, true, default)).Counts.Total);
        Assert.DoesNotContain(await sp.GetRequiredService<TelegramAccountService>().ChatsAsync(_hr.Account, null, null), c => c.PeerId == Service.PeerId);
        Assert.DoesNotContain(await sp.GetRequiredService<TelegramConversationService>().ListAsync(_hr.Account, null), c => c.PeerId == Service.PeerId || c.PeerId == Bot.PeerId);
    }

    [PostgresFact]
    public async Task Outbox_sends_ai_and_auto_messages_only_to_people_in_private()
    {
        var (scope, db) = await _hr.StartAsync();
        using var _ = scope;
        var person = _hr.NewChat();
        await _hr.HelloAsync(person); // личный чат человека — в чатах и диалогах номера
        var now = fixture.Clock.GetUtcNow();
        db.TelegramChats.AddRange(
            new TelegramChat { AccountId = _hr.Account, PeerId = Group.PeerId, Type = TelegramChatType.Group, IsChannelPeer = true, Title = "Работа", CanSend = true, SyncedAt = now },
            new TelegramChat { AccountId = _hr.Account, PeerId = Channel.PeerId, Type = TelegramChatType.Channel, IsChannelPeer = true, Title = "Канал", CanSend = true, SyncedAt = now },
            new TelegramChat { AccountId = _hr.Account, PeerId = Bot.PeerId, Type = TelegramChatType.Private, Title = "Бот", CanSend = false,
                CannotSendReason = TelegramRules.BotChatReason, SyncedAt = now });
        await db.SaveChangesAsync();

        var outbox = scope.ServiceProvider.GetRequiredService<TelegramOutbox>();
        async Task<TelegramOutgoingMessage> Queue(long peer, string author, string kind = "reply") =>
            await outbox.EnqueueAsync(new OutboxRequest(_hr.Account, peer, null, TelegramDepartments.Hr, kind, "Здравствуйте!", $"t:{peer}:{author}:{kind}", author,
                author == "user" ? fixture.AdminId : null), default);

        Assert.Equal((TelegramOutboxStatus.Cancelled, HrContactGate.GroupText), Of(await Queue(Group.PeerId, "ai")));
        Assert.Equal((TelegramOutboxStatus.Cancelled, HrContactGate.GroupText), Of(await Queue(Channel.PeerId, "system", "reminder")));
        Assert.Equal((TelegramOutboxStatus.Cancelled, HrContactGate.BotText), Of(await Queue(Bot.PeerId, "ai")));
        Assert.Equal((TelegramOutboxStatus.Cancelled, HrContactGate.BotText), Of(await Queue(TelegramRules.ServiceUserId, "ai")));
        Assert.Equal(TelegramOutboxStatus.Pending, (await Queue(person.Peer.PeerId, "ai", "followup")).Status);
        // HR сам из OneBase и публикация вакансии — как раньше.
        Assert.Equal(TelegramOutboxStatus.Pending, (await Queue(Group.PeerId, "user", "publication")).Status);

        // Проверка и перед самой отправкой: строка, поставленная мимо правила, в группу не уходит.
        var sneaked = new TelegramOutgoingMessage
        {
            AccountId = _hr.Account, PeerId = Group.PeerId, Department = TelegramDepartments.Hr, Kind = "reply", Text = "Здравствуйте!", IdempotencyKey = "t:sneaked",
            Author = "ai", NextAttemptAt = now,
        };
        db.TelegramOutgoingMessages.Add(sneaked);
        await db.SaveChangesAsync();
        await _hr.SendQueuedAsync();
        var row = await db.TelegramOutgoingMessages.AsNoTracking().SingleAsync(m => m.Id == sneaked.Id);
        Assert.Equal((TelegramOutboxStatus.Cancelled, HrContactGate.GroupText), (row.Status, row.Error));
        Assert.Equal(TelegramOutboxStatus.Sent, (await db.TelegramOutgoingMessages.AsNoTracking().SingleAsync(m => m.IdempotencyKey == $"t:{person.Peer.PeerId}:ai:followup")).Status);
    }

    private static (TelegramOutboxStatus, string?) Of(TelegramOutgoingMessage m) => (m.Status, m.Error);

    [Fact]
    public void Gateway_marks_service_support_and_bots_as_not_people()
    {
        var gateway = typeof(TelegramAccountService).Assembly.GetType("OneBase.Infrastructure.Telegram.WTelegramGateway", throwOnError: true)!;
        var notPerson = gateway.GetMethod("NotPerson", BindingFlags.NonPublic | BindingFlags.Static)!;
        bool Check(TL.User? user, long? id) => (bool)notPerson.Invoke(null, [user, id])!;

        Assert.True(Check(new TL.User { id = TelegramRules.ServiceUserId }, TelegramRules.ServiceUserId));
        Assert.True(Check(null, TelegramRules.ServiceUserId)); // отправителя нет в памяти приёма — по ID
        Assert.True(Check(new TL.User { id = 42_777, flags = TL.User.Flags.support }, 42_777));
        Assert.True(Check(new TL.User { id = 93_372_553, flags = TL.User.Flags.bot }, 93_372_553));
        Assert.False(Check(new TL.User { id = 5_000_001 }, 5_000_001));
        Assert.False(Check(null, 5_000_001));
    }
}
