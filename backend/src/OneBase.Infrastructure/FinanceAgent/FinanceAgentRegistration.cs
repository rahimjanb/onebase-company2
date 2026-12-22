using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OneBase.Application.FinanceAgent;
using OneBase.Application.Recovery;
using OneBase.Application.Security;

namespace OneBase.Infrastructure.FinanceAgent;

/// <summary>«AI-финансист»: Bot API, хранилище бота, приём и обработка обновлений, управление, ДДС.</summary>
public static class FinanceAgentRegistration
{
    public static void AddFinanceAgent(IServiceCollection services, RecoveryIsolation isolation)
    {
        // В адресе запросов Bot API — токен: журнал HttpClient (адреса запросов) для этого клиента выключен.
        services.AddHttpClient(nameof(TelegramBotApiClient), http => http.Timeout = TimeSpan.FromSeconds(FinanceAgentPollingWorker.PollSeconds + 35))
            .RemoveAllLoggers()
            .AddTypedClient<ITelegramBotApi>(http => new TelegramBotApiClient(http));
        services.TryAddSingleton<FinanceAgentSignal>();
        services.AddScoped<FinanceAgentBotStore>();
        services.AddScoped<FinanceAgentInbox>();
        services.AddScoped<FinanceAgentProcessor>();
        services.AddScoped<FinanceAgentAdminService>();
        services.AddScoped<CashFlowService>();

        // Модуль выключен (Modules:Disabled=finagent) — службы не запускаются; копия для проверки (изоляция) — не пишет в Telegram.
        if (!AppModules.IsEnabled(AppModules.FinanceAgent))
        {
            return;
        }

        if (isolation.AllowOutbound<FinanceAgentUpdateWorker>("AI-финансист: обработка сообщений Telegram"))
        {
            services.AddHostedService<FinanceAgentUpdateWorker>();
        }

        if (isolation.AllowOutbound<FinanceAgentPollingWorker>("AI-финансист: опрос Telegram"))
        {
            services.AddHostedService<FinanceAgentPollingWorker>();
        }
    }
}
