using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using OneBase.AI;
using OneBase.AI.Agents;
using OneBase.Api;
using OneBase.Api.Auth;
using OneBase.Infrastructure;
using OneBase.Infrastructure.Linko;
using OneBase.Infrastructure.Persistence;

DotEnv.Load();
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddAi(builder.Configuration);
builder.Services.AddJwtAuth(builder.Configuration);

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
// Вход службы интеграции 1С во внутренний API (/api/internal/onec): ключ службы вместо пользователя.
builder.Services.AddScoped<OneBase.Api.Controllers.OneCTokenFilter>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddDbContextCheck<OneBaseDbContext>("postgres");

// За nginx (и сервером Next.js при входе) IP клиента приходит в X-Forwarded-For. Порт API наружу не публикуется —
// до него доходят только nginx и web из сети docker, поэтому доверяем им. Лимит входа считается по настоящему IP.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));

    // Вопросы консультанту и задачи AI-сотрудникам стоят денег у провайдера — не больше 20 в минуту на пользователя.
    o.AddPolicy("ai", http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.FindFirst(OneBaseClaims.UserId)?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));

    // Webhook бота «AI-финансиста» (без входа, с секретом в заголовке): обновления Telegram — не больше 300 в минуту с одного адреса.
    o.AddPolicy("telegram-webhook", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1) }));

    // Голос консультанта: распознавание вопроса и озвучка ответа частями (длинный ответ — несколько запросов).
    o.AddPolicy("voice", http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.FindFirst(OneBaseClaims.UserId)?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

// Копия для проверки: в журнал — что выключено, чтобы по логу контейнера было видно, что копия наружу не пишет.
if (app.Services.GetRequiredService<OneBase.Application.Recovery.RecoveryIsolation>() is { Isolated: true } isolation)
{
    app.Logger.LogWarning("Режим изоляции (Recovery:Isolated): внешние HTTP-запросы и Telegram выключены, платные вызовы AI заблокированы; не запущены: {Workers}",
        string.Join("; ", isolation.DisabledWorkers.Select(w => w.Label)));
}

if (OneBase.Application.Security.AppModules.Disabled is { Count: > 0 } offModules)
{
    app.Logger.LogInformation("Выключены модули (Modules:Disabled): {Modules}", string.Join("; ", offModules.Select(m => $"{m.Key} — {m.Title}")));
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseForwardedHeaders();
// Язык интерфейса (RU/UZ) — на весь запрос: ответы AI и сообщения сервера на нём.
app.Use(async (context, next) =>
{
    OneBase.Application.Abstractions.UiLanguage.Set(context.Request.Headers.AcceptLanguage.ToString());
    await next(context);
});
app.UseExceptionHandler();
// Выключенные модули (Modules:Disabled, AppModules): их API — 404.
app.Use(async (context, next) =>
{
    if (OneBase.Application.Security.AppModules.OffByPath(context.Request.Path.Value) is { } off)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsJsonAsync(new { error = $"Модуль «{off.Title}» выключен в этой установке." });
        return;
    }

    await next(context);
});
// Подключение папок отделов к Windows (WebDAV): свой вход по логину отдела, без JWT сайта. Снаружи — nginx :82 (FILE_STORAGE_DOMAIN):
// он передаёт адрес без изменений (https://files.example.com/sales → /sales) и ставит X-Dav-Root; nginx :80 и :81 этот заголовок
// у клиента стирают. Напрямую к API (на сервере) — /dav/….
app.MapWhen(http => http.Request.Headers.ContainsKey("X-Dav-Root"), dav => dav.Run(OneBase.Api.Files.WebDavHandler.HandleAsync));
app.Map("/dav", dav => dav.Run(OneBase.Api.Files.WebDavHandler.HandleAsync));
app.UseAuthentication();
app.UseRateLimiter(); // после аутентификации — лимит AI считается по пользователю
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    await DbSeeder.SeedAsync(app.Services);
    await AiSeeder.SeedAsync(app.Services);
}

// Аварийный доступ администратора (deploy/reset-admin.sh): пароль — из stdin, не из аргументов.
if (Array.IndexOf(args, "reset-admin") is var resetAt and >= 0)
{
    return await AdminAccess.ResetAsync(app.Services, resetAt + 1 < args.Length ? args[resetAt + 1] : null, Console.In);
}

if (args.Contains("linko-check"))
{
    return await LinkoCheck.RunAsync(app.Services, full: args.Contains("--full"));
}

if (Array.IndexOf(args, "linko-audit") is var auditAt and >= 0)
{
    return await LinkoCheck.AuditAsync(app.Services, auditAt + 1 < args.Length ? args[auditAt + 1] : null);
}

if (Array.IndexOf(args, "linko-page") is var pageAt and >= 0 && pageAt + 1 < args.Length)
{
    var sizes = args.Skip(pageAt + 2).Select(a => int.TryParse(a, out var n) ? n : 0).Where(n => n is > 0 and <= 1000).ToList();
    return await LinkoCheck.PageTimingAsync(app.Services, args[pageAt + 1], sizes);
}

if (Array.IndexOf(args, "linko-fields") is var at and >= 0 && at + 1 < args.Length)
{
    return await LinkoCheck.FieldsAsync(app.Services, args[at + 1]);
}

app.Run();
return 0;
