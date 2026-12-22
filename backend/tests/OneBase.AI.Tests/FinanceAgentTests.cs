using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.FinanceAgent;
using OneBase.Application.Security;
using OneBase.Domain.FinanceAgent;
using OneBase.Domain.Identity;
using OneBase.Infrastructure;
using OneBase.Infrastructure.FinanceAgent;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Подставной Bot API: ответы бота и правки — в списки, файлы — из словаря, без сети.</summary>
public sealed class FakeBotApi : ITelegramBotApi
{
    public const long BotId = 777_000_001;
    public const string Username = "test_finance_bot";

    public List<(long ChatId, string Text, long? ReplyTo, IReadOnlyList<IReadOnlyList<TgButton>>? Buttons)> Sent { get; } = [];
    public List<(long ChatId, long MessageId, string Text)> Edited { get; } = [];
    public List<(string Id, string? Text)> Answers { get; } = [];
    public Dictionary<string, byte[]> Files { get; } = [];
    public (string Url, string Secret)? Webhook { get; private set; }
    public int WebhookDeletes { get; private set; }
    public string? LastToken { get; private set; }
    private long _message = 5000;

    public Task<TgBotInfo> GetMeAsync(string token, CancellationToken ct)
    {
        LastToken = token;
        return Task.FromResult(new TgBotInfo { Id = BotId, IsBot = true, FirstName = "Финансист", Username = Username });
    }

    public Task SetWebhookAsync(string token, string url, string secret, CancellationToken ct)
    {
        Webhook = (url, secret);
        return Task.CompletedTask;
    }

    public Task DeleteWebhookAsync(string token, CancellationToken ct)
    {
        WebhookDeletes++;
        Webhook = null;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<TgRawUpdate>> GetUpdatesAsync(string token, long? offset, int timeoutSeconds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<TgRawUpdate>>([]);

    public Task<long> SendMessageAsync(string token, long chatId, string text, long? replyTo, IReadOnlyList<IReadOnlyList<TgButton>>? buttons, CancellationToken ct)
    {
        Sent.Add((chatId, text, replyTo, buttons));
        return Task.FromResult(++_message);
    }

    public Task EditMessageAsync(string token, long chatId, long messageId, string text, IReadOnlyList<IReadOnlyList<TgButton>>? buttons, CancellationToken ct)
    {
        Edited.Add((chatId, messageId, text));
        return Task.CompletedTask;
    }

    public Task AnswerCallbackAsync(string token, string callbackId, string? text, CancellationToken ct)
    {
        Answers.Add((callbackId, text));
        return Task.CompletedTask;
    }

    public Task<TgFile> GetFileAsync(string token, string fileId, CancellationToken ct) =>
        Task.FromResult(new TgFile { FileId = fileId, FileSize = Files[fileId].Length, FilePath = $"documents/{fileId}" });

    public Task<byte[]> DownloadFileAsync(string token, string filePath, long maxBytes, CancellationToken ct)
    {
        var data = Files[filePath["documents/".Length..]];
        return data.Length > maxBytes ? throw new TelegramBotFileTooLargeException(maxBytes) : Task.FromResult(data);
    }

    public string LastTo(long chatId) => Sent.Last(s => s.ChatId == chatId).Text;
}

/// <summary>Своя временная база для «AI-финансиста»: миграции, подставные Bot API, хранилище и часы.</summary>
public sealed class FinanceAgentDb : IAsyncLifetime
{
    private string? _admin;
    private string? _database;

    public ServiceProvider Services { get; private set; } = null!;
    public FakeBotApi Api { get; } = new();
    public MemoryStorage Storage { get; } = new();
    public TestClock Clock { get; } = new();

    /// <summary>Администратор раздела (finagent.manage): от его имени меняются настройки — UpdatedById ссылается на настоящего пользователя.</summary>
    public Guid ManagerId { get; private set; }

    public async Task InitializeAsync()
    {
        _admin = Environment.GetEnvironmentVariable(DataManagerDb.Variable);
        if (string.IsNullOrWhiteSpace(_admin))
        {
            return;
        }

        _database = $"onebase_fa_test_{Guid.NewGuid():N}"[..28];
        await using (var connection = new NpgsqlConnection(_admin))
        {
            await connection.OpenAsync();
            await new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", connection).ExecuteNonQueryAsync();
        }

        var builder = new NpgsqlConnectionStringBuilder(_admin) { Database = _database };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = builder.ConnectionString,
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<TimeProvider>(Clock);
        services.AddInfrastructure(config);
        services.AddSingleton<IFileStorage>(Storage);
        services.AddSingleton<ITelegramBotApi>(Api);
        Services = services.BuildServiceProvider();

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await db.Database.MigrateAsync();
        var role = new Role { Name = "Администратор AI-финансиста" };
        role.Permissions.Add(new RolePermission { Code = Permissions.FinAgentUse });
        role.Permissions.Add(new RolePermission { Code = Permissions.FinAgentManage });
        var manager = new User { Login = "fa-manager", FullName = "Администратор раздела" };
        manager.Roles.Add(new UserRole { Role = role });
        db.Users.Add(manager);
        await db.SaveChangesAsync();
        ManagerId = manager.Id;
    }

    public async Task DisposeAsync()
    {
        if (_database is null || _admin is null)
        {
            return;
        }

        await Services.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(_admin);
        await connection.OpenAsync();
        await new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection).ExecuteNonQueryAsync();
    }
}

/// <summary>Проверка файлов по содержимому: без базы.</summary>
public class FinanceAgentFilesTests
{
    public static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF");

    public static byte[] Docx(bool macro = false, string body = "Счёт на оплату № 15")
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            void Add(string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }

            Add("[Content_Types].xml", macro
                ? "<Types><Override ContentType=\"application/vnd.ms-word.document.macroEnabled.main+xml\"/></Types>"
                : "<Types><Override ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
            Add("word/document.xml", $"<w:document><w:body><w:p><w:r><w:t>{body}</w:t></w:r></w:p></w:body></w:document>");
            if (macro)
            {
                Add("word/vbaProject.bin", "Attribute VB_Name");
            }
        }

        return buffer.ToArray();
    }

    public static byte[] Ole(params string[] streams) =>
        [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. new byte[504], .. streams.SelectMany(s => Encoding.Unicode.GetBytes(s + "\0"))];

    [Fact]
    public void Kind_comes_from_content_not_from_name()
    {
        Assert.Equal(FinanceAgentFileKind.Pdf, FinanceAgentFiles.Check(Pdf, "счёт.pdf").Kind);
        Assert.True(FinanceAgentFiles.Check(Pdf, null).Ok);
        Assert.Equal(FinanceAgentFileKind.Docx, FinanceAgentFiles.Check(Docx(), "акт.docx").Kind);
        Assert.Equal(FinanceAgentFileKind.Doc, FinanceAgentFiles.Check(Ole("Root Entry", "WordDocument"), "письмо.doc").Kind);
        Assert.Equal(FinanceAgentFileKind.Xls, FinanceAgentFiles.Check(Ole("Root Entry", "Workbook"), "реестр.xls").Kind);
        Assert.Equal(FinanceAgentFileKind.Image, FinanceAgentFiles.Check([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3], null).Kind);
        Assert.Equal(FinanceAgentFileKind.Voice, FinanceAgentFiles.Check("OggS\0\u0002"u8.ToArray(), null).Kind);
        Assert.Equal(FinanceAgentFileKind.Text, FinanceAgentFiles.Check("Оплата 5 000 000 сум"u8.ToArray(), "заметка.txt").Kind);

        // Расширение другого вида — отказ: PDF под именем таблицы, программа под именем PDF.
        Assert.Contains("не совпадает", FinanceAgentFiles.Check(Pdf, "реестр.xlsx").Error);
        Assert.Contains("Программы", FinanceAgentFiles.Check("MZ\u0090\0\u0003"u8.ToArray(), "счёт.pdf").Error);
    }

    [Fact]
    public void Macros_active_pdf_archives_and_heic_are_rejected()
    {
        Assert.Contains("макрос", FinanceAgentFiles.Check(Docx(macro: true), "акт.docx").Error);
        Assert.Contains("макрос", FinanceAgentFiles.Check(Ole("Root Entry", "WordDocument", "_VBA_PROJECT"), "письмо.doc").Error);
        Assert.Contains("паролем", FinanceAgentFiles.Check(Ole("Root Entry", "EncryptionInfo", "EncryptedPackage"), "акт.docx").Error);
        Assert.Contains("JavaScript", FinanceAgentFiles.Check(Encoding.ASCII.GetBytes("%PDF-1.4\n<< /OpenAction << /S /JavaScript /JS (app.alert(1)) >> >>"), "a.pdf").Error);

        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
        {
            using var w = new StreamWriter(archive.CreateEntry("readme.txt").Open());
            w.Write("hello");
        }

        Assert.Contains("Архивы", FinanceAgentFiles.Check(zip.ToArray(), "docs.zip").Error);
        Assert.Contains("HEIC", FinanceAgentFiles.Check([0, 0, 0, 24, .. "ftypheic"u8.ToArray(), 0, 0, 0, 0], "IMG_1.heic").Error);
        Assert.Contains("пустой", FinanceAgentFiles.Check([], "a.pdf").Error);
        Assert.False(FinanceAgentFiles.Check([0x00, 0x01, 0x02, 0x03, 0x04], "data.bin").Ok);
    }

    [Fact]
    public void Kinds_setting_round_trips()
    {
        Assert.Equal(FinanceAgentFiles.AllKinds.Count, FinanceAgentFiles.ParseKinds(null).Count);
        Assert.Equal([FinanceAgentFileKind.Pdf, FinanceAgentFileKind.Image], FinanceAgentFiles.ParseKinds("pdf, image, unknown").OrderBy(k => k));
        Assert.Equal("pdf,image", FinanceAgentFiles.FormatKinds([FinanceAgentFileKind.Image, FinanceAgentFileKind.Pdf]));
        Assert.Null(FinanceAgentFiles.FormatKinds(FinanceAgentFiles.AllKinds));
    }

    [Fact]
    public void Webhook_secret_and_url_rules()
    {
        var secret = FinanceAgentBotStore.NewWebhookSecret();
        Assert.Matches("^[A-Za-z0-9_-]{43}$", secret);
        var bot = new FinanceAgentBot { Mode = FinanceAgentBotMode.Webhook, WebhookSecretHash = FinanceAgentBotStore.HashSecret(secret) };
        Assert.True(FinanceAgentBotStore.WebhookSecretMatches(bot, secret));
        Assert.False(FinanceAgentBotStore.WebhookSecretMatches(bot, secret + "x"));
        Assert.False(FinanceAgentBotStore.WebhookSecretMatches(bot, null));
        Assert.False(FinanceAgentBotStore.WebhookSecretMatches(new FinanceAgentBot { Mode = FinanceAgentBotMode.Polling, WebhookSecretHash = bot.WebhookSecretHash }, secret));
        Assert.False(FinanceAgentBotStore.WebhookSecretMatches(null, secret));

        Assert.Equal("https://one.example.uz/api/finance-agent/telegram/webhook", FinanceAgentAdminService.WebhookUrl("https://one.example.uz/finance-agent?x=1"));
        Assert.Throws<FieldValidationException>(() => FinanceAgentAdminService.WebhookUrl("http://one.example.uz"));
        Assert.Throws<FieldValidationException>(() => FinanceAgentAdminService.WebhookUrl("https://localhost:3000"));
        Assert.Throws<FieldValidationException>(() => FinanceAgentAdminService.WebhookUrl("https://user:pass@one.example.uz"));

        Assert.True(FinanceAgentBotStore.LooksLikeToken("123456789:AAHdqTcvCH1vGWJxfSeofSAs0K5PALDsaw1"));
        Assert.False(FinanceAgentBotStore.LooksLikeToken("not a token"));
        Assert.False(FinanceAgentBotStore.LooksLikeToken("abc:AAHdqTcvCH1vGWJxfSeofSAs0K5PALDsaw1xxxxxx"));
    }

    [Fact]
    public void Callback_token_round_trips_and_fits_telegram_limit()
    {
        var id = Guid.CreateVersion7();
        var token = FinanceAgentProcessor.GuidToken(id);
        Assert.Equal(22, token.Length);
        Assert.Equal(id, FinanceAgentProcessor.ParseGuidToken(token));
        Assert.Null(FinanceAgentProcessor.ParseGuidToken("short"));
        Assert.True(Encoding.UTF8.GetByteCount($"le:{long.MaxValue}:{token}") <= 64);
    }

    [Fact]
    public void Storage_key_has_no_names_only_ids_and_dates()
    {
        var entity = Guid.CreateVersion7();
        var doc = Guid.CreateVersion7();
        var key = FinanceAgentProcessor.StorageKey(entity, new DateTimeOffset(2026, 3, 9, 23, 0, 0, TimeSpan.Zero), doc, ".pdf");
        Assert.Equal($"finance-documents/{entity:N}/2026/03/{doc:N}/original.pdf", key);
        Assert.StartsWith("finance-documents/unassigned/", FinanceAgentProcessor.StorageKey(null, DateTimeOffset.UtcNow, doc, ".jpg"));
    }

    /// <summary>
    /// Ответы API сериализуются как в ASP.NET (camelCase, имена без учёта регистра): два свойства, отличающиеся только регистром
    /// (Username и UserName), роняют любой запрос с ошибкой 500.
    /// </summary>
    [Fact]
    public void Api_contracts_have_distinct_json_names()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var types = typeof(FinAgentOverview).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(FinAgentOverview).Namespace && t.IsPublic && !t.IsAbstract && !t.IsInterface
                        && (t.Name.StartsWith("FinAgent", StringComparison.Ordinal) || t.Name.StartsWith("FinLegal", StringComparison.Ordinal)))
            .ToList();
        Assert.Contains(typeof(FinAgentLinkedUserView), types);
        foreach (var type in types)
        {
            JsonSerializer.Serialize(RuntimeHelpers.GetUninitializedObject(type), type, options);
        }
    }
}

/// <summary>«AI-финансист» на PostgreSQL: привязка, группы, приём, повторы, доступ к юрлицам, секреты.</summary>
public class FinanceAgentTests(FinanceAgentDb fixture) : IClassFixture<FinanceAgentDb>
{
    private const string Token = "123456789:AAHdqTcvCH1vGWJxfSeofSAs0K5PALDsaw1";
    private static readonly JsonSerializerOptions Snake = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private static long _ids = Random.Shared.NextInt64(1_000_000, 9_000_000) * 1000;

    private FakeBotApi Api => fixture.Api;

    private Guid Manager => fixture.ManagerId;

    private static long NextId() => Interlocked.Increment(ref _ids);

    // ---------- Подготовка ----------

    private async Task<Guid> UserAsync(params string[] permissions)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var role = new Role { Name = $"Роль {tag}" };
        foreach (var code in permissions)
        {
            role.Permissions.Add(new RolePermission { Code = code });
        }

        var user = new User { Login = $"fa-{tag}", FullName = $"Сотрудник {tag}" };
        user.Roles.Add(new UserRole { Role = role });
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private async Task<Guid> EntityAsync(string? inn = null)
    {
        using var scope = fixture.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>()
            .SaveLegalEntityAsync(Manager, null, new FinLegalEntityInput($"Юрлицо {Guid.NewGuid():N}"[..20], inn), CancellationToken.None);
    }

    private async Task GrantAsync(Guid entity, Guid user, string level)
    {
        using var scope = fixture.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>()
            .SetAccessAsync(Manager, entity, new FinLegalEntityAccessInput(user, level), CancellationToken.None);
    }

    private async Task BotAsync()
    {
        using var scope = fixture.Services.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>();
        await admin.SetTokenAsync(Manager, new FinAgentTokenInput(Token), CancellationToken.None);
        await admin.SetModeAsync(Manager, new FinAgentModeInput("polling", null), CancellationToken.None);
    }

    /// <summary>Привязать Telegram-аккаунт сотрудника кодом через личку; вернуть Telegram id.</summary>
    private async Task<long> LinkAsync(Guid user)
    {
        var telegramId = NextId();
        string code;
        using (var scope = fixture.Services.CreateScope())
        {
            code = (await scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>().CreateLinkCodeAsync(user, CancellationToken.None)).Code;
        }

        await DeliverAsync(Private(telegramId, text: $"/start {code}"));
        Assert.StartsWith("Готово", Api.LastTo(telegramId));
        return telegramId;
    }

    private static object From(long id) => new { Id = id, IsBot = false, FirstName = "Тест", Username = $"u{id}" };

    private static object Private(long from, string? text = null, object? document = null, object[]? photo = null, string? caption = null) =>
        Message(new { Id = from, Type = "private" }, from, text, document, photo, caption);

    private static object Group(long chat, long from, string? text = null, object? document = null, string? caption = null) =>
        Message(new { Id = chat, Type = "supergroup", Title = "Финансы" }, from, text, document, null, caption);

    private static object Message(object chat, long from, string? text, object? document, object[]? photo, string? caption) => new
    {
        UpdateId = NextId(),
        Message = new { MessageId = NextId(), From = From(from), Chat = chat, Date = 1_766_000_000, Text = text, Document = document, Photo = photo, Caption = caption },
    };

    private object Document(byte[] data, string name, string? uniqueId = null)
    {
        var fileId = $"f{NextId()}";
        Api.Files[fileId] = data;
        return new { FileId = fileId, FileUniqueId = uniqueId ?? $"u{NextId()}", FileSize = data.Length, FileName = name };
    }

    private async Task DeliverAsync(object update)
    {
        var json = JsonSerializer.Serialize(update, Snake);
        using (var scope = fixture.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<FinanceAgentInbox>().StoreAsync(json, CancellationToken.None);
        }

        await FinanceAgentUpdateWorker.RunOnceAsync(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture.Clock, NullLogger.Instance,
            CancellationToken.None);
    }

    private async Task<List<FinanceAgentDocument>> DocumentsAsync(Func<IQueryable<FinanceAgentDocument>, IQueryable<FinanceAgentDocument>> filter)
    {
        using var scope = fixture.Services.CreateScope();
        return await filter(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().FinanceAgentDocuments.AsNoTracking()).ToListAsync();
    }

    // ---------- Тесты ----------

    [PostgresFact]
    public async Task Token_is_encrypted_and_never_returned()
    {
        using var scope = fixture.Services.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>();
        var view = await admin.SetTokenAsync(Manager, new FinAgentTokenInput(Token), CancellationToken.None);
        Assert.True(view.Configured);
        Assert.Equal("…saw1", view.TokenHint);
        Assert.Equal(FakeBotApi.Username, view.Username);
        Assert.DoesNotContain(Token, JsonSerializer.Serialize(view));
        Assert.DoesNotContain(Token, JsonSerializer.Serialize(await admin.OverviewAsync(CancellationToken.None)));

        var stored = await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().FinanceAgentBots.AsNoTracking().SingleAsync();
        Assert.NotNull(stored.TokenProtected);
        Assert.DoesNotContain("AAHdqTcv", stored.TokenProtected);
        Assert.Equal(Token, scope.ServiceProvider.GetRequiredService<FinanceAgentBotStore>().Token(stored));

        await Assert.ThrowsAsync<FieldValidationException>(() => admin.SetTokenAsync(Manager, new FinAgentTokenInput("bad"), CancellationToken.None));
    }

    [PostgresFact]
    public async Task Webhook_mode_stores_only_secret_hash_and_accepts_only_that_secret()
    {
        await BotAsync();
        using (var scope = fixture.Services.CreateScope())
        {
            var admin = scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>();
            await Assert.ThrowsAsync<FieldValidationException>(() =>
                admin.SetModeAsync(Manager, new FinAgentModeInput("webhook", "http://insecure.example.uz"), CancellationToken.None));
            var view = await admin.SetModeAsync(Manager, new FinAgentModeInput("webhook", "https://one.example.uz"), CancellationToken.None);
            Assert.Equal("webhook", view.Mode);
            Assert.Equal("https://one.example.uz/api/finance-agent/telegram/webhook", Api.Webhook!.Value.Url);

            var bot = await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().FinanceAgentBots.AsNoTracking().SingleAsync();
            Assert.NotEqual(Api.Webhook.Value.Secret, bot.WebhookSecretHash);
            Assert.True(FinanceAgentBotStore.WebhookSecretMatches(bot, Api.Webhook.Value.Secret));
            Assert.False(FinanceAgentBotStore.WebhookSecretMatches(bot, FinanceAgentBotStore.NewWebhookSecret()));
        }

        // Опрос: webhook снят у Telegram, секрет больше не подходит.
        await BotAsync();
        Assert.Null(Api.Webhook);
        using (var scope = fixture.Services.CreateScope())
        {
            var bot = await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().FinanceAgentBots.AsNoTracking().SingleAsync();
            Assert.Null(bot.WebhookSecretHash);
            Assert.Equal(FinanceAgentBotMode.Polling, bot.Mode);
        }
    }

    [PostgresFact]
    public async Task Same_update_is_stored_and_processed_once()
    {
        await BotAsync();
        var update = JsonSerializer.Serialize(Private(NextId(), text: "/help"), Snake);
        using var scope = fixture.Services.CreateScope();
        var inbox = scope.ServiceProvider.GetRequiredService<FinanceAgentInbox>();
        Assert.True(await inbox.StoreAsync(update, CancellationToken.None));
        Assert.False(await inbox.StoreAsync(update, CancellationToken.None));
        Assert.False(await inbox.StoreAsync("{\"not\":\"telegram\"}", CancellationToken.None));
        var id = JsonDocument.Parse(update).RootElement.GetProperty("update_id").GetInt64();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().FinanceAgentUpdates.CountAsync(u => u.UpdateId == id));
    }

    [PostgresFact]
    public async Task Unlinked_user_cannot_store_anything()
    {
        await BotAsync();
        var stranger = NextId();
        await DeliverAsync(Private(stranger, document: Document(FinanceAgentFilesTests.Pdf, "счёт.pdf")));
        Assert.Contains("привяжите Telegram", Api.LastTo(stranger));
        Assert.Empty(await DocumentsAsync(q => q.Where(d => d.TelegramUserId == stranger)));
    }

    [PostgresFact]
    public async Task Link_code_is_single_use_needs_access_and_cannot_be_shared_in_a_group()
    {
        await BotAsync();
        var user = await UserAsync(Permissions.FinAgentUse);
        var telegramId = await LinkAsync(user);
        using (var scope = fixture.Services.CreateScope())
        {
            var link = await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().FinanceAgentUsers.AsNoTracking().SingleAsync(u => u.TelegramUserId == telegramId);
            Assert.Equal(user, link.UserId);
        }

        // Тот же код второй раз — не подходит.
        string code;
        using (var scope = fixture.Services.CreateScope())
        {
            code = (await scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>().CreateLinkCodeAsync(user, CancellationToken.None)).Code;
        }

        var other = NextId();
        await DeliverAsync(Private(other, text: code));
        Assert.StartsWith("Готово", Api.LastTo(other));
        var third = NextId();
        await DeliverAsync(Private(third, text: $"/start {code}"));
        Assert.Contains("не подходит", Api.LastTo(third));

        // Без права finagent.use код не привязывает и не гаснет.
        var outsider = await UserAsync(Permissions.CrmUse);
        using (var scope = fixture.Services.CreateScope())
        {
            code = (await scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>().CreateLinkCodeAsync(outsider, CancellationToken.None)).Code;
        }

        await DeliverAsync(Private(third, text: $"/start {code}"));
        Assert.Contains("нет доступа", Api.LastTo(third));

        // Истёкший код.
        fixture.Clock.Now = DateTimeOffset.UtcNow.AddMinutes(16);
        try
        {
            await DeliverAsync(Private(third, text: code));
            Assert.Contains("истёк", Api.LastTo(third));
        }
        finally
        {
            fixture.Clock.Now = null;
        }

        // Код в группе — погашен: им уже не привязаться.
        using (var scope = fixture.Services.CreateScope())
        {
            code = (await scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>().CreateLinkCodeAsync(user, CancellationToken.None)).Code;
        }

        var chat = -NextId();
        await DeliverAsync(Group(chat, NextId(), text: $"мой код {code}"));
        Assert.Contains("погашен", Api.LastTo(chat));
        // Погашенный код истекает (как и в модуле Telegram-аккаунтов): привязки нет.
        var late = NextId();
        await DeliverAsync(Private(late, text: code));
        Assert.Contains("истёк", Api.LastTo(late));
        using (var scope = fixture.Services.CreateScope())
        {
            Assert.False(await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().FinanceAgentUsers.AnyAsync(u => u.TelegramUserId == late));
        }
    }

    [PostgresFact]
    public async Task Private_document_goes_to_the_only_legal_entity_with_original_in_storage()
    {
        await BotAsync();
        var entity = await EntityAsync();
        var user = await UserAsync(Permissions.FinAgentUse);
        await GrantAsync(entity, user, "submit");
        var telegramId = await LinkAsync(user);

        var pdf = Encoding.ASCII.GetBytes($"%PDF-1.4\nСчёт {NextId()}\n%%EOF");
        await DeliverAsync(Private(telegramId, document: Document(pdf, "счёт 15.pdf"), caption: "оплатить до пятницы"));

        var doc = Assert.Single(await DocumentsAsync(q => q.Where(d => d.SenderId == user)));
        Assert.Equal(entity, doc.LegalEntityId);
        Assert.Equal(FinanceAgentDocumentStatus.Received, doc.Status);
        Assert.Equal(FinanceAgentFileKind.Pdf, doc.Kind);
        Assert.Equal("счёт 15.pdf", doc.FileName);
        Assert.Equal("оплатить до пятницы", doc.Caption);
        Assert.True(doc.Number > 0);
        Assert.StartsWith($"finance-documents/{entity:N}/", doc.StorageKey);
        Assert.EndsWith($"/{doc.Id:N}/original.pdf", doc.StorageKey);
        using (var buffer = new MemoryStream())
        {
            await fixture.Storage.DownloadAsync(doc.StorageKey!, buffer);
            Assert.Equal(pdf, buffer.ToArray());
        }

        Assert.Contains($"№{doc.Number} принят", Api.LastTo(telegramId));
        Assert.NotNull(doc.ReplyMessageId);

        // Обзор и список привязок — те же запросы, что у страниц раздела (граница «сегодня» уходит в базу в UTC).
        using var scope = fixture.Services.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>();
        var overview = await admin.OverviewAsync(CancellationToken.None);
        Assert.True(overview.DocumentsToday >= 1);
        Assert.True(overview.DocumentsTotal >= overview.DocumentsToday);
        var linked = Assert.Single(await admin.LinkedUsersAsync(CancellationToken.None), l => l.UserId == user);
        Assert.Equal(telegramId, linked.TelegramUserId);
        Assert.StartsWith("Сотрудник ", linked.EmployeeName);
    }

    [PostgresFact]
    public async Task Several_legal_entities_are_chosen_with_buttons_by_the_sender_only()
    {
        await BotAsync();
        var first = await EntityAsync();
        var second = await EntityAsync();
        var user = await UserAsync(Permissions.FinAgentUse);
        await GrantAsync(first, user, "submit");
        await GrantAsync(second, user, "submit");
        var telegramId = await LinkAsync(user);

        await DeliverAsync(Private(telegramId, document: Document(FinanceAgentFilesTests.Docx(body: $"Акт {NextId()}"), "акт.docx")));
        var doc = Assert.Single(await DocumentsAsync(q => q.Where(d => d.SenderId == user)));
        Assert.Null(doc.LegalEntityId);
        Assert.Equal(FinanceAgentDocumentStatus.NeedsLegalEntity, doc.Status);
        Assert.StartsWith("finance-documents/unassigned/", doc.StorageKey);
        var ask = Api.Sent.Last(s => s.ChatId == telegramId);
        Assert.Equal(2, ask.Buttons!.Count);
        var button = ask.Buttons.SelectMany(r => r).Single(b => b.CallbackData.EndsWith(FinanceAgentProcessor.GuidToken(second)));

        // Чужой сотрудник нажать не может.
        var stranger = await UserAsync(Permissions.FinAgentUse);
        await GrantAsync(second, stranger, "submit");
        var strangerTelegram = await LinkAsync(stranger);
        await DeliverAsync(Callback(strangerTelegram, telegramId, ask, button.CallbackData));
        Assert.Equal("Нет доступа.", Api.Answers.Last().Text);
        Assert.Null((await DocumentsAsync(q => q.Where(d => d.Id == doc.Id))).Single().LegalEntityId);

        await DeliverAsync(Callback(telegramId, telegramId, ask, button.CallbackData));
        var chosen = (await DocumentsAsync(q => q.Where(d => d.Id == doc.Id))).Single();
        Assert.Equal(second, chosen.LegalEntityId);
        Assert.Equal(FinanceAgentDocumentStatus.Received, chosen.Status);
        Assert.StartsWith($"finance-documents/{second:N}/", chosen.StorageKey);
        var keys = await fixture.Storage.ListKeysAsync().ToListAsync();
        Assert.Contains(chosen.StorageKey, keys);
        Assert.DoesNotContain(doc.StorageKey, keys);
        Assert.Contains("Юрлицо", Api.Edited.Last().Text);

        // Второй раз — «уже выбрано».
        await DeliverAsync(Callback(telegramId, telegramId, ask, button.CallbackData));
        Assert.Equal("Юрлицо уже выбрано.", Api.Answers.Last().Text);
    }

    private static object Callback(long from, long chat, (long ChatId, string Text, long? ReplyTo, IReadOnlyList<IReadOnlyList<TgButton>>? Buttons) shown, string data) => new
    {
        UpdateId = NextId(),
        CallbackQuery = new
        {
            Id = $"cb{NextId()}",
            From = From(from),
            Data = data,
            Message = new { MessageId = NextId(), Chat = new { Id = chat, Type = "private" }, Date = 1_766_000_000, Text = shown.Text },
        },
    };

    [PostgresFact]
    public async Task Same_file_is_not_stored_twice_and_others_do_not_learn_details()
    {
        await BotAsync();
        var entity = await EntityAsync();
        var user = await UserAsync(Permissions.FinAgentUse);
        await GrantAsync(entity, user, "submit");
        var telegramId = await LinkAsync(user);
        var pdf = Encoding.ASCII.GetBytes($"%PDF-1.4\nПлатёжка {NextId()}\n%%EOF");

        await DeliverAsync(Private(telegramId, document: Document(pdf, "платёжка.pdf")));
        var first = Assert.Single(await DocumentsAsync(q => q.Where(d => d.SenderId == user)));
        // Тот же файл — другим сообщением и под другим именем.
        await DeliverAsync(Private(telegramId, document: Document(pdf, "копия.pdf")));
        Assert.Contains($"уже загружен: документ №{first.Number}", Api.LastTo(telegramId));
        Assert.Single(await DocumentsAsync(q => q.Where(d => d.Sha256 == first.Sha256)));

        // Сотрудник другого юрлица узнаёт только, что файл уже есть.
        var otherEntity = await EntityAsync();
        var other = await UserAsync(Permissions.FinAgentUse);
        await GrantAsync(otherEntity, other, "submit");
        var otherTelegram = await LinkAsync(other);
        await DeliverAsync(Private(otherTelegram, document: Document(pdf, "платёжка.pdf")));
        Assert.Equal(FinanceAgentProcessor.Texts.DuplicateHidden, Api.LastTo(otherTelegram));
        Assert.Single(await DocumentsAsync(q => q.Where(d => d.Sha256 == first.Sha256)));
    }

    [PostgresFact]
    public async Task Rejected_files_and_oversize_are_not_stored()
    {
        await BotAsync();
        var entity = await EntityAsync();
        var user = await UserAsync(Permissions.FinAgentUse);
        await GrantAsync(entity, user, "submit");
        var telegramId = await LinkAsync(user);

        await DeliverAsync(Private(telegramId, document: Document(FinanceAgentFilesTests.Docx(macro: true), "акт.docx")));
        Assert.Contains("макрос", Api.LastTo(telegramId));
        await DeliverAsync(Private(telegramId, document: Document("MZ\u0090\0"u8.ToArray(), "счёт.pdf")));
        Assert.Contains("Программы", Api.LastTo(telegramId));

        using (var scope = fixture.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>()
                .SetLimitsAsync(Manager, new FinAgentLimitsInput(1, ["pdf", "image"]), CancellationToken.None);
        }

        try
        {
            var big = new byte[1024 * 1024 + 10];
            "%PDF-1.4\n"u8.CopyTo(big);
            await DeliverAsync(Private(telegramId, document: Document(big, "большой.pdf")));
            Assert.Contains("больше 1 МБ", Api.LastTo(telegramId));
            await DeliverAsync(Private(telegramId, document: Document(FinanceAgentFilesTests.Docx(body: $"Договор {NextId()}"), "договор.docx")));
            Assert.Contains("не принимаются: Word (DOCX)", Api.LastTo(telegramId));
        }
        finally
        {
            using var scope = fixture.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>()
                .SetLimitsAsync(Manager, new FinAgentLimitsInput(20, null), CancellationToken.None);
        }

        Assert.Empty(await DocumentsAsync(q => q.Where(d => d.SenderId == user)));
    }

    [PostgresFact]
    public async Task Short_text_is_not_a_document_but_a_payment_note_is()
    {
        await BotAsync();
        var entity = await EntityAsync();
        var user = await UserAsync(Permissions.FinAgentUse);
        await GrantAsync(entity, user, "submit");
        var telegramId = await LinkAsync(user);

        await DeliverAsync(Private(telegramId, text: "спасибо"));
        Assert.Contains("Пришлите документ", Api.LastTo(telegramId));
        await DeliverAsync(Private(telegramId, text: "Оплатили поставщику 12 500 000 сум по счёту 15"));
        var doc = Assert.Single(await DocumentsAsync(q => q.Where(d => d.SenderId == user)));
        Assert.Equal(FinanceAgentFileKind.Text, doc.Kind);
        using var buffer = new MemoryStream();
        await fixture.Storage.DownloadAsync(doc.StorageKey!, buffer);
        Assert.Equal("Оплатили поставщику 12 500 000 сум по счёту 15", Encoding.UTF8.GetString(buffer.ToArray()));
    }

    [PostgresFact]
    public async Task Group_waits_for_admin_and_then_writes_only_to_its_legal_entity()
    {
        await BotAsync();
        var groupEntity = await EntityAsync();
        var otherEntity = await EntityAsync();
        var member = await UserAsync(Permissions.FinAgentUse);
        var outsider = await UserAsync(Permissions.FinAgentUse);
        await GrantAsync(groupEntity, member, "submit");
        await GrantAsync(otherEntity, outsider, "submit");
        var memberTelegram = await LinkAsync(member);
        var outsiderTelegram = await LinkAsync(outsider);
        var chat = -NextId();

        // Бота добавили — группа ждёт администратора; документы в ней не принимаются.
        await DeliverAsync(new
        {
            UpdateId = NextId(),
            MyChatMember = new
            {
                Chat = new { Id = chat, Type = "supergroup", Title = "Оплаты" },
                From = From(memberTelegram),
                OldChatMember = new { Status = "left" },
                NewChatMember = new { Status = "member" },
            },
        });
        Assert.Contains("администратор OneBase", Api.LastTo(chat));
        Guid groupId;
        using (var scope = fixture.Services.CreateScope())
        {
            var group = await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().FinanceAgentGroups.AsNoTracking().SingleAsync(g => g.ChatId == chat);
            Assert.Equal(FinanceAgentGroupStatus.Pending, group.Status);
            groupId = group.Id;
        }

        await DeliverAsync(Group(chat, memberTelegram, document: Document(Encoding.ASCII.GetBytes($"%PDF-1.4\n{NextId()}"), "до-включения.pdf")));
        Assert.Empty(await DocumentsAsync(q => q.Where(d => d.ChatId == chat)));

        using (var scope = fixture.Services.CreateScope())
        {
            var admin = scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>();
            await Assert.ThrowsAsync<FieldValidationException>(() =>
                admin.SaveGroupAsync(Manager, groupId, new FinAgentGroupInput("active", null), CancellationToken.None));
            await admin.SaveGroupAsync(Manager, groupId, new FinAgentGroupInput("active", groupEntity), CancellationToken.None);
        }

        Assert.Contains("Группа подключена", Api.LastTo(chat));

        await DeliverAsync(Group(chat, memberTelegram, document: Document(Encoding.ASCII.GetBytes($"%PDF-1.4\n{NextId()}"), "счёт.pdf")));
        var doc = Assert.Single(await DocumentsAsync(q => q.Where(d => d.ChatId == chat)));
        Assert.Equal(groupEntity, doc.LegalEntityId);
        Assert.Equal(groupId, doc.GroupId);
        Assert.Equal(member, doc.SenderId);
        Assert.NotNull(Api.Sent.Last(s => s.ChatId == chat).ReplyTo);

        // Сотрудник без доступа к юрлицу группы и непривязанный — отказ, ничего не записано.
        await DeliverAsync(Group(chat, outsiderTelegram, document: Document(Encoding.ASCII.GetBytes($"%PDF-1.4\n{NextId()}"), "чужой.pdf")));
        Assert.Contains("нет доступа к юрлицу", Api.LastTo(chat));
        await DeliverAsync(Group(chat, NextId(), document: Document(Encoding.ASCII.GetBytes($"%PDF-1.4\n{NextId()}"), "аноним.pdf")));
        Assert.Contains("не привязан", Api.LastTo(chat));
        Assert.Single(await DocumentsAsync(q => q.Where(d => d.ChatId == chat)));

        // Только список группы: сотрудник с доступом к юрлицу, но не в списке, — отказ.
        using (var scope = fixture.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>().SaveGroupAsync(Manager, groupId,
                new FinAgentGroupInput("active", groupEntity, OnlyListedUsers: true, Users: [new FinAgentGroupUserInput(outsider)]), CancellationToken.None);
        }

        await DeliverAsync(Group(chat, memberTelegram, document: Document(Encoding.ASCII.GetBytes($"%PDF-1.4\n{NextId()}"), "второй.pdf")));
        Assert.Contains("только сотрудники из списка", Api.LastTo(chat));

        // Бота удалили — группа «удалён»; включить её нельзя, пока не вернут.
        await DeliverAsync(new
        {
            UpdateId = NextId(),
            MyChatMember = new
            {
                Chat = new { Id = chat, Type = "supergroup", Title = "Оплаты" },
                From = From(memberTelegram),
                OldChatMember = new { Status = "member" },
                NewChatMember = new { Status = "kicked" },
            },
        });
        using (var scope = fixture.Services.CreateScope())
        {
            var admin = scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>();
            Assert.Equal("left", (await admin.GroupsAsync(CancellationToken.None)).Single(g => g.Id == groupId).Status);
            await Assert.ThrowsAsync<FieldValidationException>(() =>
                admin.SaveGroupAsync(Manager, groupId, new FinAgentGroupInput("active", groupEntity), CancellationToken.None));
        }
    }

    [PostgresFact]
    public async Task Group_migration_keeps_settings()
    {
        await BotAsync();
        var chat = -NextId();
        await DeliverAsync(Group(chat, NextId(), text: "привет"));
        var newChat = -NextId();
        await DeliverAsync(new
        {
            UpdateId = NextId(),
            Message = new { MessageId = NextId(), From = From(NextId()), Chat = new { Id = chat, Type = "group", Title = "Финансы" }, Date = 1, MigrateToChatId = newChat },
        });
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        Assert.True(await db.FinanceAgentGroups.AnyAsync(g => g.ChatId == newChat));
        Assert.False(await db.FinanceAgentGroups.AnyAsync(g => g.ChatId == chat));
    }

    [PostgresFact]
    public async Task Documents_are_visible_by_legal_entity_access_and_download_is_audited()
    {
        await BotAsync();
        var first = await EntityAsync();
        var second = await EntityAsync();
        var senderA = await UserAsync(Permissions.FinAgentUse);
        var senderB = await UserAsync(Permissions.FinAgentUse);
        var viewerA = await UserAsync(Permissions.FinAgentUse);
        var manager = await UserAsync(Permissions.FinAgentUse, Permissions.FinAgentManage);
        await GrantAsync(first, senderA, "submit");
        await GrantAsync(second, senderB, "submit");
        await GrantAsync(first, viewerA, "view");
        var telegramA = await LinkAsync(senderA);
        var telegramB = await LinkAsync(senderB);
        await DeliverAsync(Private(telegramA, document: Document(Encoding.ASCII.GetBytes($"%PDF-1.4\nA{NextId()}"), "a.pdf")));
        await DeliverAsync(Private(telegramB, document: Document(Encoding.ASCII.GetBytes($"%PDF-1.4\nB{NextId()}"), "b.pdf")));
        var docA = (await DocumentsAsync(q => q.Where(d => d.SenderId == senderA))).Single();
        var docB = (await DocumentsAsync(q => q.Where(d => d.SenderId == senderB))).Single();

        using var scope = fixture.Services.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>();
        var seenByViewer = (await admin.DocumentsAsync(viewerA, null, null, null, 0, 200, CancellationToken.None)).Items.Select(d => d.Id).ToList();
        Assert.Contains(docA.Id, seenByViewer);
        Assert.DoesNotContain(docB.Id, seenByViewer);
        var seenByManager = (await admin.DocumentsAsync(manager, null, null, null, 0, 200, CancellationToken.None)).Items.Select(d => d.Id).ToList();
        Assert.Contains(docA.Id, seenByManager);
        Assert.Contains(docB.Id, seenByManager);
        Assert.Equal(docA.Number, Assert.Single((await admin.DocumentsAsync(viewerA, null, "received", $"№{docA.Number}", 0, 50, CancellationToken.None)).Items).Number);

        await Assert.ThrowsAsync<FieldNotFoundException>(() => admin.DownloadAsync(viewerA, docB.Id, CancellationToken.None));
        var (name, _, content) = await admin.DownloadAsync(viewerA, docA.Id, CancellationToken.None);
        Assert.Equal("a.pdf", name);
        Assert.True(content.Length > 0);
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "finagent.document.downloaded" && a.EntityId == docA.Id.ToString() && a.ActorId == viewerA.ToString()));
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "finagent.document.received" && a.EntityId == docA.Id.ToString()));
    }

    [PostgresFact]
    public async Task Without_access_to_any_legal_entity_nothing_is_stored_and_disabled_user_loses_access()
    {
        await BotAsync();
        var user = await UserAsync(Permissions.FinAgentUse);
        var telegramId = await LinkAsync(user);
        await DeliverAsync(Private(telegramId, document: Document(Encoding.ASCII.GetBytes($"%PDF-1.4\n{NextId()}"), "x.pdf")));
        Assert.Contains("нет доступа ни к одному юрлицу", Api.LastTo(telegramId));

        var entity = await EntityAsync();
        await GrantAsync(entity, user, "submit");
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            await db.Users.Where(u => u.Id == user).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false));
        }

        await DeliverAsync(Private(telegramId, document: Document(Encoding.ASCII.GetBytes($"%PDF-1.4\n{NextId()}"), "y.pdf")));
        Assert.Contains("нет доступа к AI-финансисту", Api.LastTo(telegramId));
        Assert.Empty(await DocumentsAsync(q => q.Where(d => d.SenderId == user)));
    }
}
