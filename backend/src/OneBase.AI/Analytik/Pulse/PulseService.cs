using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.Analytik;
using OneBase.Application.Analytik.Query;
using OneBase.Application.Field;
using OneBase.Application.Reports;
using OneBase.Application.Telegram;
using OneBase.Application.Telegram.Outbox;
using OneBase.Application.Telegram.Routing;
using OneBase.Domain.Analytik;

namespace OneBase.AI.Analytik.Pulse;

/// <summary>Пересобрать пульс сейчас нельзя (недавно уже собирали или лимит дня исчерпан). Message — для показа.</summary>
public sealed class PulseRateLimitException(string message) : Exception(message);

/// <summary>Чат получателей автоотчётов, куда можно отправить пульс.</summary>
public sealed record PulseChat(Guid Id, string Title, string Type);

/// <summary>
/// «Пульс компании»: каждое утро (задача «Аналитика» pulse, после вчерашних продаж) — свежие события всех отделов, отобранные по новизне
/// против прошлых 7 дней, с текстами модели (числа сверены) или кода. Хранится в analytik.Reports (Kind = pulse) — новых таблиц нет;
/// за день может быть несколько версий (ручной пересбор), читается последняя. В течение дня новые критичные риски добавляются в
/// сегодняшний пульс срочными событиями (задача hourly). Читателю — только события по его правам.
/// </summary>
public sealed class PulseService(
    IAnalytikDb adb,
    IAppDbContext db,
    PulseSignals signals,
    PulseWriter writer,
    IReportPdfWriter pdf,
    TelegramOutbox outbox,
    TimeProvider clock,
    ILogger<PulseService> logger)
{
    public const string Kind = "pulse";

    /// <summary>Ручных пересборов в день (каждый — вызов модели).</summary>
    public const int MaxManualPerDay = 6;

    public static readonly TimeSpan MinRebuildInterval = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize(PulseDoc doc) => JsonSerializer.Serialize(doc, Json);

    public static PulseDoc? Deserialize(string content)
    {
        try
        {
            return JsonSerializer.Deserialize<PulseDoc>(content, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private DateOnly Today => FieldClock.LocalDate(clock.GetUtcNow());

    // ---- сборка ----

    /// <summary>Собрать пульс на сегодня: события, новизна против прошлых 7 дней, тексты модели (или кода), запись.</summary>
    public async Task<AnalytikReport> BuildAsync(string trigger, Guid? createdBy, Guid? jobRunId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = FieldClock.LocalDate(now);
        var dataDay = today.AddDays(-1);
        var past = await PastAsync(today, ct);
        var memory = past.OrderByDescending(d => d.Date).ThenByDescending(d => d.GeneratedAt).FirstOrDefault()?.Memory ?? new Dictionary<string, decimal>();
        var set = await signals.CollectAsync(today, memory, ct);
        var picked = PulseComposer.Select(set.Candidates, PulseComposer.History(past), today);
        var yesterday = past.Where(d => d.Date == today.AddDays(-1)).OrderByDescending(d => d.GeneratedAt).FirstOrDefault()?.Events.Select(e => e.Title).ToList() ?? [];
        var draft = await writer.WriteAsync(dataDay, picked, yesterday, ct);
        var label = PulseFormat.Day(today);
        var doc = new PulseDoc(today, dataDay, label, PulseFormat.Day(dataDay), now, trigger, draft.Summary, draft.AiWritten, draft.AiNote, draft.Events, draft.Plan,
            set.Memory, set.Notes);
        var row = new AnalytikReport
        {
            Kind = Kind, Title = $"Пульс компании: {label}", PeriodFrom = today, PeriodTo = today, Content = Serialize(doc), CreatedById = createdBy, JobRunId = jobRunId,
        };
        adb.Reports.Add(row);
        await adb.SaveChangesAsync(ct);
        logger.LogInformation("Пульс за {Date}: {Events} событий из {Candidates} ({Keys}), модель — {Ai}", today, draft.Events.Count, set.Candidates.Count,
            string.Join(", ", set.Candidates.Select(c => $"{c.Key}={c.Event.Level}")), draft.AiWritten);
        return row;
    }

    /// <summary>Ручной пересбор (управляющий Аналитиком): не чаще раза в 10 минут и не больше 6 раз в день.</summary>
    public async Task<AnalytikReport> RebuildAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = FieldClock.LocalDate(now);
        var rows = await adb.Reports.AsNoTracking().Where(r => r.Kind == Kind && r.PeriodFrom == today)
            .Select(r => new { r.CreatedAt, r.CreatedById }).ToListAsync(ct);
        if (rows.Count(r => r.CreatedById != null) >= MaxManualPerDay)
        {
            throw new PulseRateLimitException($"Пульс сегодня уже пересобирали {MaxManualPerDay} раз — следующий соберётся завтра утром.");
        }

        if (rows.Any(r => r.CreatedAt > now - MinRebuildInterval))
        {
            throw new PulseRateLimitException("Пульс обновлялся меньше 10 минут назад — попробуйте позже.");
        }

        return await BuildAsync("manual", userId, null, ct);
    }

    /// <summary>Последние пульсы дней перед today (по одной версии на день) — для новизны и памяти.</summary>
    private async Task<List<PulseDoc>> PastAsync(DateOnly today, CancellationToken ct)
    {
        var from = today.AddDays(-PulseComposer.HistoryDays);
        var rows = await adb.Reports.AsNoTracking().Where(r => r.Kind == Kind && r.PeriodFrom >= from && r.PeriodFrom < today)
            .OrderByDescending(r => r.CreatedAt).Select(r => new { r.PeriodFrom, r.Content }).ToListAsync(ct);
        return rows.GroupBy(r => r.PeriodFrom).Select(g => Deserialize(g.First().Content)).OfType<PulseDoc>().ToList();
    }

    /// <summary>
    /// Срочные события: новые критичные риски, найденные сегодня, которых ещё нет в сегодняшнем пульсе, — добавляются в него сразу (первыми
    /// в карусели). Пульса на сегодня ещё нет — ничего: утренняя сборка возьмёт активные риски сама.
    /// </summary>
    public async Task<int> AppendUrgentAsync(CancellationToken ct)
    {
        var today = Today;
        var row = await adb.Reports.Where(r => r.Kind == Kind && r.PeriodFrom == today).OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync(ct);
        if (row is null || Deserialize(row.Content) is not { } doc)
        {
            return 0;
        }

        var keys = doc.Events.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        var add = (await signals.UrgentAsync(FieldClock.DayStartUtc(today), ct))
            .Where(c => keys.Add(c.Key))
            .Select(c => c.Event with { Fresh = true, Score = Math.Round(PulseComposer.Weight(c.Event.Level) * 1.5, 3) })
            .ToList();
        if (add.Count == 0)
        {
            return 0;
        }

        row.Content = Serialize(doc with { Events = PulseComposer.Order(doc.Events.Concat(add)) });
        await adb.SaveChangesAsync(ct);
        logger.LogInformation("Пульс за {Date}: добавлено срочных событий — {Count}", today, add.Count);
        return add.Count;
    }

    // ---- чтение ----

    private async Task<(Guid Id, PulseDoc Doc)?> LoadAsync(DateOnly? date, Guid? id, CancellationToken ct)
    {
        var q = adb.Reports.AsNoTracking().Where(r => r.Kind == Kind);
        if (id is { } reportId)
        {
            q = q.Where(r => r.Id == reportId);
        }
        else if (date is { } d)
        {
            q = q.Where(r => r.PeriodFrom == d);
        }

        var row = await q.OrderByDescending(r => r.PeriodFrom).ThenByDescending(r => r.CreatedAt).Select(r => new { r.Id, r.Content }).FirstOrDefaultAsync(ct);
        return row is not null && Deserialize(row.Content) is { } doc ? (row.Id, doc) : null;
    }

    /// <summary>Пульс дня (null — последний) для читателя, с соседними днями для переключателя.</summary>
    public async Task<PulseView?> ViewAsync(DateOnly? date, Guid? id, AnalytikPrincipal p, CancellationToken ct)
    {
        if (await LoadAsync(date, id, ct) is not { } found)
        {
            return null;
        }

        var day = found.Doc.Date;
        var days = adb.Reports.AsNoTracking().Where(r => r.Kind == Kind);
        var prev = await days.Where(r => r.PeriodFrom < day).MaxAsync(r => (DateOnly?)r.PeriodFrom, ct);
        var next = await days.Where(r => r.PeriodFrom > day).MinAsync(r => (DateOnly?)r.PeriodFrom, ct);
        var canSend = p.Manager && (await ChatsAsync(ct)).Count > 0;
        return PulseComposer.View(found.Id, found.Doc, p, prev, next, p.Manager, canSend);
    }

    /// <summary>Лента карусели сайдбара: последний пульс, до 5 видимых событий.</summary>
    public async Task<PulseFeed?> FeedAsync(AnalytikPrincipal p, CancellationToken ct) =>
        await LoadAsync(null, null, ct) is { } found ? PulseComposer.Feed(found.Id, found.Doc, p) : null;

    // ---- Telegram и PDF ----

    /// <summary>Чаты получателей автоотчётов (аккаунт из «Настроек автоотчётов»), в которые можно писать.</summary>
    public async Task<IReadOnlyList<PulseChat>> ChatsAsync(CancellationToken ct)
    {
        var accountId = await db.TelegramReportSettings.AsNoTracking().Select(s => s.AccountId).FirstOrDefaultAsync(ct);
        if (accountId is null)
        {
            return [];
        }

        var used = db.TelegramReportSubscriptionChats.Select(c => c.ChatId);
        var chats = await db.TelegramChats.AsNoTracking().Where(c => c.AccountId == accountId && c.CanSend && used.Contains(c.Id))
            .OrderBy(c => c.Title).Select(c => new { c.Id, c.Title, c.Type }).ToListAsync(ct);
        return chats.Select(c => new PulseChat(c.Id, c.Title, c.Type.ToString().ToLowerInvariant())).ToList();
    }

    /// <summary>Отправить пульс (то, что видит отправитель) в чат получателей автоотчётов — через очередь исходящих; повтор того же пульса в тот же чат не дублируется.</summary>
    public async Task<string> SendAsync(Guid reportId, Guid chatId, AnalytikPrincipal p, CancellationToken ct)
    {
        if (await ViewAsync(null, reportId, p, ct) is not { } view)
        {
            throw new FieldValidationException("Пульс не найден.");
        }

        var accountId = await db.TelegramReportSettings.AsNoTracking().Select(s => s.AccountId).FirstOrDefaultAsync(ct);
        var chat = accountId is null ? null : await db.TelegramChats.AsNoTracking().FirstOrDefaultAsync(c => c.Id == chatId && c.AccountId == accountId && c.CanSend, ct);
        if (chat is null || !await db.TelegramReportSubscriptionChats.AnyAsync(c => c.ChatId == chatId, ct))
        {
            throw new FieldValidationException("Чат не найден среди получателей автоотчётов.");
        }

        var row = await outbox.EnqueueAsync(new OutboxRequest(chat.AccountId, chat.PeerId, null, TelegramDepartments.Sales, "pulse", TelegramText(view),
            $"pulse:{reportId:N}:{chatId:N}", "user", p.UserId, RelatedType: "analytik.pulse", RelatedId: reportId), ct);
        return row.Status.ToString().ToLowerInvariant();
    }

    /// <summary>Текст пульса для Telegram: «день в двух словах», события по важности, план. Не длиннее лимита сообщения.</summary>
    public static string TelegramText(PulseView view)
    {
        var sb = new StringBuilder();
        sb.Append("Пульс компании — ").Append(view.Label).Append(" (данные за ").Append(view.DataLabel).AppendLine(")").AppendLine();
        sb.AppendLine(view.Summary).AppendLine();
        var n = 0;
        foreach (var e in view.Events)
        {
            var line = new StringBuilder();
            line.Append(++n).Append(". [").Append(PulseLevels.Label(e.Level)).Append("] ").Append(e.DepartmentName);
            if (e.Scope is { } scope && scope != e.DepartmentName)
            {
                line.Append(" · ").Append(scope);
            }

            line.Append(" — ").Append(e.Title).Append(": ").Append(e.Metric.Value);
            if (e.Metric.Delta is { } delta)
            {
                line.Append(" (").Append(delta).Append(')');
            }

            line.AppendLine().Append("   ").AppendLine(e.Description);
            if (sb.Length + line.Length > 3600)
            {
                sb.AppendLine($"… и ещё {view.Events.Count - n + 1} — в OneBase: Аналитик → Пульс компании.");
                break;
            }

            sb.Append(line);
        }

        if (view.Plan.Count > 0)
        {
            sb.AppendLine().AppendLine("План на сегодня:");
            for (var i = 0; i < view.Plan.Count; i++)
            {
                sb.Append(i + 1).Append(". ").AppendLine(view.Plan[i].Text);
            }
        }

        var text = sb.ToString().Trim();
        return text.Length <= TelegramRules.MaxMessageLength ? text : text[..(TelegramRules.MaxMessageLength - 1)] + "…";
    }

    public byte[] Pdf(PulseView view) => pdf.Write(Content(view), view.GeneratedAt);

    /// <summary>Пульс как отчёт для общих писателей PDF: лист событий (с «Почему» и действием) и лист плана, «день в двух словах» — заметкой.</summary>
    public static AiReportContent Content(PulseView view)
    {
        JsonElement J(object? v) => JsonSerializer.SerializeToElement(v, Json);
        var events = view.Events.Select(e => (IReadOnlyList<JsonElement>)new[]
        {
            J(PulseLevels.Label(e.Level)), J(e.Scope is { } s && s != e.DepartmentName ? $"{e.DepartmentName} · {s}" : e.DepartmentName), J(e.Title),
            J(e.Metric.Value), J(e.Metric.Delta), J(e.Description), J(string.Join("; ", e.Reasons)), J(e.Action?.Label),
        }).ToList();
        var sheets = new List<AiReportSheet>
        {
            new("События",
            [
                new("Уровень", ReportFormats.Text), new("Отдел", ReportFormats.Text), new("Событие", ReportFormats.Text), new("Цифра", ReportFormats.Text),
                new("Изменение", ReportFormats.Text), new("Что случилось", ReportFormats.Text), new("Почему", ReportFormats.Text), new("Что сделать", ReportFormats.Text),
            ], events, Note: view.Summary),
        };
        if (view.Plan.Count > 0)
        {
            sheets.Add(new AiReportSheet("План на сегодня", [new("№", ReportFormats.Integer, false), new("Действие", ReportFormats.Text)],
                view.Plan.Select((p, i) => (IReadOnlyList<JsonElement>)new[] { J(i + 1), J(p.Text) }).ToList()));
        }

        return new AiReportContent($"Пульс компании — {view.Label}", sheets,
            [view.AiWritten ? "Тексты — AI (числа сверены с данными отделов)" : "Тексты — по правилам OneBase", "Данные отделов OneBase"]);
    }
}
