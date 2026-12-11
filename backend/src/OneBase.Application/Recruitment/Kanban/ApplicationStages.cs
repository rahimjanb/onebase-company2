using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Work;

namespace OneBase.Application.Recruitment.Kanban;

/// <summary>Кто сменил этап заявки (ApplicationEvent.Source).</summary>
public static class StageSources
{
    public const string Hr = "hr";
    public const string Ai = "ai";
    public const string System = "system";
    public const string Candidate = "candidate";
}

/// <summary>
/// Единая смена этапа заявки: событие истории (откуда, куда, кто, источник, комментарий), время этапа, закрытие и причина отказа. Её зовут HR
/// (RecruitmentService, доска), правила доски (KanbanAutomation) и собеседования — история одинакова для всех.
/// </summary>
public static class ApplicationStages
{
    public static void Move(IAppDbContext db, CandidateApplication application, ApplicationStage to, string? comment, string? rejectReason, Guid? actorId,
        string source, DateTimeOffset now, string? closeReason = null)
    {
        db.ApplicationEvents.Add(new ApplicationEvent
        {
            ApplicationId = application.Id,
            FromStage = application.Stage,
            ToStage = to,
            Comment = Clip(comment, 1000),
            ActorId = actorId,
            At = now,
            Source = source,
        });
        var reopened = RecruitmentRules.IsClosed(application.Stage) && !RecruitmentRules.IsClosed(to);
        application.Stage = to;
        application.StageChangedAt = now;
        application.UpdatedAt = now;
        application.Mark = ApplicationMark.None; // отметка скрининга (подходит, рекомендован, резерв) — до смены этапа
        application.ClosedAt = RecruitmentRules.IsClosed(to) ? now : null;
        application.RejectReason = to == ApplicationStage.Rejected ? Clip(rejectReason, 1000) : null;
        if (closeReason is not null)
        {
            application.CloseReason = Clip(closeReason, 32);
        }
        else if (reopened)
        {
            application.CloseReason = null; // заявку вернули в работу — прежняя причина закрытия больше не действует
        }
    }

    private static string? Clip(string? value, int max)
    {
        var v = value?.Trim();
        return string.IsNullOrEmpty(v) ? null : v.Length <= max ? v : v[..max];
    }
}

/// <summary>
/// Автопереходы доски по событиям: оценка AI, приглашение на собеседование, итог собеседования. Переход делается, только если включены
/// автопереходы (настройки подбора) и не выключены у заявки, а заявка стоит на одном из ожидаемых этапов: повтор события ничего не меняет,
/// заявку, которую HR уже передвинул дальше, правило не трогает (ручные действия важнее).
/// </summary>
public static class KanbanAutomation
{
    public static async Task<bool> EnabledAsync(IAppDbContext db, CancellationToken ct) =>
        await db.RecruitmentSettings.AsNoTracking().Select(s => (bool?)s.KanbanAutomation).FirstOrDefaultAsync(ct) ?? true;

    /// <summary>Переход заявки (отслеживаемой контекстом) без сохранения; true — этап сменился.</summary>
    public static async Task<bool> TryMoveAsync(IAppDbContext db, CandidateApplication application, ApplicationStage to, ApplicationStage[] from, string comment,
        string source, DateTimeOffset now, CancellationToken ct)
    {
        if (application.AutoMovesOff || application.Stage == to || !from.Contains(application.Stage) || !await EnabledAsync(db, ct))
        {
            return false;
        }

        ApplicationStages.Move(db, application, to, comment, null, null, source, now);
        return true;
    }

    /// <summary>Ответственный заявки: назначенный HR, иначе рекрутер вакансии.</summary>
    public static async Task<Guid?> OwnerAsync(IAppDbContext db, Guid applicationId, CancellationToken ct) =>
        await db.CandidateApplications.AsNoTracking().Where(a => a.Id == applicationId)
            .Select(a => a.AssignedToId ?? a.Vacancy!.RecruiterId).FirstOrDefaultAsync(ct);

    /// <summary>Уведомление ответственному о событии заявки (колокольчик); одно на событие — без повторов по одной ссылке и заголовку за час.</summary>
    public static async Task NotifyOwnerAsync(IAppDbContext db, Guid applicationId, string title, string? body, DateTimeOffset now, CancellationToken ct)
    {
        if (await OwnerAsync(db, applicationId, ct) is not { } owner)
        {
            return;
        }

        var link = $"/hr/recruitment/kanban?card={applicationId:N}";
        var since = now.AddHours(-1);
        if (await db.UserNotifications.AnyAsync(n => n.RecipientId == owner && n.Link == link && n.Title == title && n.CreatedAt > since, ct))
        {
            return;
        }

        new Work.UserNotifier(db).Notify(owner, UserNotificationKind.RecruitmentAlert, title, body, link, now);
    }
}
