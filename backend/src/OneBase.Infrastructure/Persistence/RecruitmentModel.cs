using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Identity;
using OneBase.Domain.Recruitment;

namespace OneBase.Infrastructure.Persistence;

/// <summary>
/// Схема recruitment — подбор персонала: заявки на сотрудников, вакансии, единая база кандидатов (контакты, источники, резюме, согласия,
/// подозрения на дубли), отклики с историей этапов, настройки и тексты согласия.
/// </summary>
internal static class RecruitmentModel
{
    public const string Schema = "recruitment";

    public static void Configure(ModelBuilder b)
    {
        b.Entity<HiringRequest>(e =>
        {
            e.ToTable("HiringRequests", Schema);
            e.Property(x => x.Number).UseIdentityByDefaultColumn();
            e.HasIndex(x => x.Number).IsUnique();
            e.Property(x => x.Position).HasMaxLength(200);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.Requirements).HasMaxLength(4000);
            e.Property(x => x.SalaryFrom).HasPrecision(18, 2);
            e.Property(x => x.SalaryTo).HasPrecision(18, 2);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.DecisionComment).HasMaxLength(1000);
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16).HasDefaultValue(HiringRequestKind.New).HasSentinel(HiringRequestKind.New);
            e.Property(x => x.ReplacedName).HasMaxLength(300);
            e.Property(x => x.Source).HasMaxLength(16);
            e.HasIndex(x => new { x.Kind, x.Status });
            e.HasIndex(x => x.ReplacedLinkoUserId).HasFilter("\"ReplacedLinkoUserId\" IS NOT NULL");
            e.HasOne<OneBase.Domain.Hr.HrOrgNode>().WithMany().HasForeignKey(x => x.OrgNodeId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            e.HasIndex(x => x.CreatedById);
        });

        b.Entity<Vacancy>(e =>
        {
            e.ToTable("Vacancies", Schema);
            e.Ignore(x => x.Code);
            e.Property(x => x.Number).UseIdentityByDefaultColumn();
            e.HasIndex(x => x.Number).IsUnique();
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(8000);
            e.Property(x => x.Requirements).HasMaxLength(4000);
            e.Property(x => x.Conditions).HasMaxLength(4000);
            e.Property(x => x.SalaryFrom).HasPrecision(18, 2);
            e.Property(x => x.SalaryTo).HasPrecision(18, 2);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.EmploymentType).HasMaxLength(16);
            e.Property(x => x.HhVacancyId).HasMaxLength(50);
            e.Property(x => x.Criteria).HasMaxLength(2000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.HhEmployerId).HasMaxLength(50);
            e.Property(x => x.HhState).HasMaxLength(16);
            e.Property(x => x.HhSyncError).HasMaxLength(500);
            e.Property(x => x.HhDataHash).HasMaxLength(64);
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<HiringRequest>().WithMany().HasForeignKey(x => x.HiringRequestId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            // Защита от дублей: одна вакансия HH работодателя — одна вакансия OneBase (повторный импорт обновляет, а не создаёт).
            e.HasIndex(x => new { x.HhEmployerId, x.HhVacancyId }).IsUnique().HasFilter("\"HhVacancyId\" IS NOT NULL");
        });

        b.Entity<VacancyHhEvent>(e =>
        {
            e.ToTable("VacancyHhEvents", Schema);
            e.Property(x => x.HhVacancyId).HasMaxLength(50);
            e.Property(x => x.Kind).HasMaxLength(24);
            e.Property(x => x.Message).HasMaxLength(1000);
            e.HasIndex(x => new { x.VacancyId, x.At });
            e.HasIndex(x => x.At);
        });

        b.Entity<Candidate>(e =>
        {
            e.ToTable("Candidates", Schema);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.Language).HasMaxLength(8);
            e.Property(x => x.PreferredScript).HasMaxLength(4);
            e.Property(x => x.LastDetectedLanguage).HasMaxLength(8);
            e.Property(x => x.LanguageConfidence).HasPrecision(3, 2);
            e.Property(x => x.LanguageSource).HasMaxLength(12);
            e.Property(x => x.Notes).HasMaxLength(4000);
            e.Property(x => x.DesiredPosition).HasMaxLength(200);
            e.Property(x => x.LastJob).HasMaxLength(300);
            e.Property(x => x.SalaryExpectation).HasMaxLength(100);
            e.Property(x => x.Education).HasMaxLength(300);
            e.Property(x => x.DoNotContactReason).HasMaxLength(1000);
            e.Property(x => x.DoNotContactSource).HasMaxLength(16);
            e.Property(x => x.ContactPauseReason).HasMaxLength(1000);
            e.HasIndex(x => x.LastActivityAt);
            e.HasIndex(x => x.RetentionFrom);
        });

        b.Entity<CandidateSkill>(e =>
        {
            e.ToTable("CandidateSkills", Schema);
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Normalized).HasMaxLength(100);
            e.HasOne<Candidate>().WithMany(c => c.Skills).HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.CandidateId, x.Normalized }).IsUnique();
            e.HasIndex(x => x.Normalized);
        });

        b.Entity<CandidateContact>(e =>
        {
            e.ToTable("CandidateContacts", Schema);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Value).HasMaxLength(200);
            e.Property(x => x.Source).HasMaxLength(16);
            e.HasOne<Candidate>().WithMany(c => c.Contacts).HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.Kind, x.Value });
            // Подтверждённый контакт принадлежит одному кандидату: второй кандидат с ним — тот же человек (объединение при приёме).
            e.HasIndex(x => new { x.Kind, x.Value }).IsUnique().HasFilter("\"Verified\"").HasDatabaseName("IX_CandidateContacts_Verified");
            e.HasIndex(x => new { x.CandidateId, x.Kind, x.Value }).IsUnique();
        });

        b.Entity<CandidateSource>(e =>
        {
            e.ToTable("CandidateSources", Schema);
            e.Property(x => x.Source).HasMaxLength(16);
            e.Property(x => x.ExternalId).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasOne<Candidate>().WithMany(c => c.Sources).HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.Source, x.ExternalId }).IsUnique().HasFilter("\"ExternalId\" IS NOT NULL");
            e.HasIndex(x => x.CandidateId);
        });

        b.Entity<CandidateResume>(e =>
        {
            e.ToTable("CandidateResumes", Schema);
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(200);
            e.Property(x => x.ObjectKey).HasMaxLength(300);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.TextError).HasMaxLength(500);
            e.Property(x => x.Source).HasMaxLength(16);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.OcrStatus).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.AnalysisStatus).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.DetectedType).HasMaxLength(8);
            e.Property(x => x.ProcessingError).HasMaxLength(500);
            e.Property(x => x.Profile).HasColumnType("jsonb");
            e.Property(x => x.Summary).HasMaxLength(2000);
            e.HasOne<Candidate>().WithMany(c => c.Resumes).HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Cascade);
            // Тот же файл у кандидата — один документ; файл, ещё не скачанный из Telegram (Sha256 = null), уникальности не мешает.
            e.HasIndex(x => new { x.CandidateId, x.Sha256 }).IsUnique();
        });

        b.Entity<DialogRead>(e =>
        {
            e.ToTable("DialogReads", Schema);
            e.HasKey(x => new { x.ConversationId, x.UserId });
            e.HasOne<OneBase.Domain.Telegram.TelegramConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RecruitmentJob>(e =>
        {
            e.ToTable("Jobs", Schema);
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.Queue).HasMaxLength(40);
            e.Property(x => x.Key).HasMaxLength(120);
            e.Property(x => x.Payload).HasMaxLength(2000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasIndex(x => new { x.Queue, x.Status, x.RunAfter });
            e.HasIndex(x => x.RelatedId);
            // Одно и то же задание не ставится дважды, пока не выполнено.
            e.HasIndex(x => new { x.Queue, x.Key }).IsUnique().HasFilter("\"Status\" IN ('Pending', 'Running')");
        });

        b.Entity<CandidateApplication>(e =>
        {
            e.ToTable("Applications", Schema);
            e.Property(x => x.Stage).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Mark).HasConversion<string>().HasMaxLength(16).HasDefaultValue(ApplicationMark.None).HasSentinel(ApplicationMark.None);
            e.Property(x => x.Source).HasMaxLength(16);
            e.Property(x => x.RejectReason).HasMaxLength(1000);
            e.Property(x => x.CloseReason).HasMaxLength(32);
            e.HasOne(x => x.Candidate).WithMany(c => c.Applications).HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.Stage, x.StageChangedAt }); // доска: колонка по этапу, свежие сверху
            e.HasIndex(x => x.AssignedToId);
            e.HasOne(x => x.Vacancy).WithMany().HasForeignKey(x => x.VacancyId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CandidateId, x.VacancyId }).IsUnique();
            e.HasIndex(x => new { x.VacancyId, x.Stage });
        });

        b.Entity<ApplicationEvent>(e =>
        {
            e.ToTable("ApplicationEvents", Schema);
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.FromStage).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ToStage).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Mark).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Comment).HasMaxLength(1000);
            e.Property(x => x.Source).HasMaxLength(16);
            e.HasOne<CandidateApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ApplicationId, x.At });
        });

        b.Entity<ApplicationComment>(e =>
        {
            e.ToTable("ApplicationComments", Schema);
            e.Property(x => x.Text).HasMaxLength(4000);
            e.Property(x => x.Edits).HasColumnType("jsonb");
            e.HasOne<CandidateApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ApplicationId, x.CreatedAt });
        });

        b.Entity<CandidateOffer>(e =>
        {
            e.ToTable("Offers", Schema);
            e.Property(x => x.Position).HasMaxLength(300);
            e.Property(x => x.Salary).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(8);
            e.Property(x => x.Conditions).HasMaxLength(4000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ResponseNote).HasMaxLength(1000);
            e.HasOne<CandidateApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ApplicationId, x.SentAt });
        });

        b.Entity<CandidateInternship>(e =>
        {
            e.ToTable("Internships", Schema);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Result).HasMaxLength(2000);
            e.Property(x => x.SupervisorComment).HasMaxLength(2000);
            e.HasOne<CandidateApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.ApplicationId);
        });

        b.Entity<CandidateConsent>(e =>
        {
            e.ToTable("CandidateConsents", Schema);
            e.Property(x => x.Purpose).HasMaxLength(32);
            e.Property(x => x.Channel).HasMaxLength(16);
            e.HasOne<Candidate>().WithMany(c => c.Consents).HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.CandidateId);
        });

        b.Entity<CandidateDuplicate>(e =>
        {
            e.ToTable("CandidateDuplicates", Schema);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Value).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.HasOne<Candidate>().WithMany().HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Candidate>().WithMany().HasForeignKey(x => x.OtherCandidateId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.CandidateId, x.OtherCandidateId, x.Kind, x.Value }).IsUnique();
            e.HasIndex(x => x.Status);
        });

        b.Entity<VacancyPublication>(e =>
        {
            e.ToTable("Publications", Schema);
            e.Property(x => x.ChatTitle).HasMaxLength(200);
            e.Property(x => x.ChatUsername).HasMaxLength(64);
            e.Property(x => x.Text).HasMaxLength(4096);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Link).HasMaxLength(300);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.HasOne<Vacancy>().WithMany().HasForeignKey(x => x.VacancyId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.VacancyId, x.CreatedAt });
            e.HasIndex(x => new { x.AccountId, x.PeerId, x.MessageId });
            e.HasIndex(x => new { x.Status, x.ScheduledAt });
        });

        b.Entity<RecruitmentSource>(e =>
        {
            e.ToTable("Sources", Schema);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Category).HasMaxLength(16);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => new { x.AccountId, x.PeerId }).IsUnique();
        });

        b.Entity<TelegramLead>(e =>
        {
            e.ToTable("Leads", Schema);
            e.Property(x => x.ChatTitle).HasMaxLength(200);
            e.Property(x => x.FromUsername).HasMaxLength(64);
            e.Property(x => x.FromName).HasMaxLength(200);
            e.Property(x => x.Excerpt).HasMaxLength(500);
            e.Property(x => x.Keywords).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.AccountId, x.ChatPeerId, x.MessageId }).IsUnique();
            e.HasIndex(x => new { x.Status, x.CreatedAt });
        });

        b.Entity<HhConnection>(e =>
        {
            e.ToTable("HhConnection", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ClientId).HasMaxLength(200);
            e.Property(x => x.RedirectUri).HasMaxLength(500);
            e.Property(x => x.ContactEmail).HasMaxLength(200);
            e.Property(x => x.StateHash).HasMaxLength(64);
            e.Property(x => x.EmployerId).HasMaxLength(50);
            e.Property(x => x.EmployerName).HasMaxLength(200);
            e.Property(x => x.LastSyncMessage).HasMaxLength(1000);
            e.Property(x => x.GuardReason).HasMaxLength(500);
        });

        b.Entity<HhApiCall>(e =>
        {
            e.ToTable("HhApiCalls", Schema);
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.Operation).HasMaxLength(40);
            e.Property(x => x.Method).HasMaxLength(8);
            e.Property(x => x.Path).HasMaxLength(300);
            e.Property(x => x.Cost).HasMaxLength(8);
            e.Property(x => x.Trigger).HasMaxLength(8);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.ErrorType).HasMaxLength(80);
            e.HasIndex(x => x.At);
            e.HasIndex(x => new { x.Allowed, x.At });
        });

        b.Entity<HhNegotiation>(e =>
        {
            e.ToTable("HhNegotiations", Schema);
            e.Property(x => x.NegotiationId).HasMaxLength(50);
            e.Property(x => x.HhVacancyId).HasMaxLength(50);
            e.Property(x => x.ResumeId).HasMaxLength(100);
            e.Property(x => x.ResumeUrl).HasMaxLength(500);
            e.Property(x => x.State).HasMaxLength(50);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasIndex(x => x.NegotiationId).IsUnique();
            e.HasIndex(x => x.ApplicationId);
            e.HasIndex(x => x.CandidateId);
        });

        b.Entity<CandidateScore>(e =>
        {
            e.ToTable("CandidateScores", Schema);
            e.Property(x => x.Summary).HasMaxLength(2000);
            e.Property(x => x.Risks).HasMaxLength(2000);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.Version).HasDefaultValue(1).HasSentinel(0);
            e.Property(x => x.DetailsJson).HasColumnType("jsonb");
            e.Property(x => x.Confidence).HasPrecision(3, 2);
            e.HasOne<CandidateApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ApplicationId, x.CreatedAt });
        });

        b.Entity<CandidateComparison>(e =>
        {
            e.ToTable("CandidateComparisons", Schema);
            e.Property(x => x.ApplicationIds).HasMaxLength(400);
            e.Property(x => x.ResultJson).HasColumnType("jsonb");
            e.Property(x => x.Model).HasMaxLength(100);
            e.HasOne<Vacancy>().WithMany().HasForeignKey(x => x.VacancyId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.VacancyId, x.CreatedAt });
        });

        b.Entity<VacancyInterviewer>(e =>
        {
            e.ToTable("VacancyInterviewers", Schema);
            e.HasKey(x => new { x.VacancyId, x.UserId });
            e.HasOne<Vacancy>().WithMany().HasForeignKey(x => x.VacancyId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Interview>(e =>
        {
            e.ToTable("Interviews", Schema);
            e.Property(x => x.Format).HasMaxLength(16);
            e.Property(x => x.Location).HasMaxLength(300);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ProposedSlotsJson).HasMaxLength(2000);
            e.Property(x => x.Participants).HasMaxLength(2000);
            e.Property(x => x.TimeZone).HasMaxLength(40).HasDefaultValue("Asia/Tashkent");
            e.Property(x => x.MeetingUrl).HasMaxLength(500);
            e.Property(x => x.CandidateConfirmation).HasConversion<string>().HasMaxLength(16).HasDefaultValue(CandidateConfirmation.Pending);
            e.Property(x => x.CancelledBy).HasMaxLength(16);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<CandidateApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.Status, x.StartsAt });
            e.HasIndex(x => x.CandidateId);
            // Одно событие календаря — одно собеседование: повтор подтверждения не создаёт второго события.
            e.HasIndex(x => x.CalendarEventId).IsUnique().HasFilter("\"CalendarEventId\" IS NOT NULL");
        });

        b.Entity<VacancyInterviewSettings>(e =>
        {
            e.ToTable("InterviewSettings", Schema);
            e.HasKey(x => x.VacancyId);
            e.HasOne<Vacancy>().WithOne().HasForeignKey<VacancyInterviewSettings>(x => x.VacancyId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Days).HasMaxLength(20);
            e.Property(x => x.Breaks).HasMaxLength(200);
            e.Property(x => x.Format).HasMaxLength(16);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.MeetingUrl).HasMaxLength(500);
            e.Property(x => x.TimeZone).HasMaxLength(40);
            e.Property(x => x.Instructions).HasMaxLength(1000);
        });

        b.Entity<InterviewFeedback>(e =>
        {
            e.ToTable("InterviewFeedback", Schema);
            e.Property(x => x.Result).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.NextStage).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Strengths).HasMaxLength(2000);
            e.Property(x => x.Weaknesses).HasMaxLength(2000);
            e.Property(x => x.Comments).HasMaxLength(4000);
            e.Property(x => x.Recommendation).HasMaxLength(2000);
            e.HasOne<Interview>().WithMany().HasForeignKey(x => x.InterviewId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.InterviewId, x.AuthorId }).IsUnique();
        });

        // «HeadHunter AI Search»: настройки, поиск по вакансиям, запуски, найденные люди и их резюме, соответствия вакансиям и история оценок,
        // журнал платных открытий контактов, история действий.
        b.Entity<HhSearchSettings>(e =>
        {
            e.ToTable("HhSearchSettings", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.AccessJson).HasColumnType("jsonb");
            e.Property(x => x.CompanyProfileJson).HasColumnType("jsonb");
            e.Property(x => x.JobSearchStatuses).HasMaxLength(200);
        });

        b.Entity<HhVacancySearch>(e =>
        {
            e.ToTable("HhVacancySearches", Schema);
            e.HasKey(x => x.VacancyId);
            e.Property(x => x.QueryJson).HasColumnType("jsonb");
            e.Property(x => x.QueryOrigin).HasMaxLength(8);
            e.Property(x => x.QuerySourceHash).HasMaxLength(64);
            e.Property(x => x.WeightsJson).HasMaxLength(300);
            e.Property(x => x.ProfileJson).HasColumnType("jsonb");
            e.Property(x => x.ProfileOrigin).HasMaxLength(8);
            e.Property(x => x.ProfileSourceHash).HasMaxLength(64);
            e.Property(x => x.ThresholdsJson).HasMaxLength(300);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasOne<Vacancy>().WithMany().HasForeignKey(x => x.VacancyId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<HhSearchRun>(e =>
        {
            e.ToTable("HhSearchRuns", Schema);
            e.Property(x => x.Trigger).HasMaxLength(8);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Message).HasMaxLength(1000);
            e.Property(x => x.DetailsJson).HasColumnType("jsonb");
            e.HasIndex(x => x.StartedAt);
            // Одновременно — не больше одного запуска: защита от параллельных задач на уровне базы.
            e.HasIndex(x => x.Status).IsUnique().HasFilter("\"Status\" = 'Running'").HasDatabaseName("IX_HhSearchRuns_Running");
        });

        b.Entity<HhProspect>(e =>
        {
            e.ToTable("HhProspects", Schema);
            e.Property(x => x.PersonKey).HasMaxLength(120);
            e.Property(x => x.JobSearchStatus).HasMaxLength(32);
            e.Property(x => x.OwnerId).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Area).HasMaxLength(200);
            e.Property(x => x.SalaryCurrency).HasMaxLength(8);
            e.Property(x => x.EducationLevel).HasMaxLength(100);
            e.HasIndex(x => x.PersonKey).IsUnique();
            e.HasIndex(x => x.CandidateId);
            e.HasIndex(x => x.LastSeenAt);
            e.HasIndex(x => new { x.Status, x.FirstFoundAt });
            e.HasOne<Candidate>().WithMany().HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Resumes).WithOne().HasForeignKey(r => r.ProspectId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Matches).WithOne().HasForeignKey(m => m.ProspectId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<HhProspectResume>(e =>
        {
            e.ToTable("HhProspectResumes", Schema);
            e.Property(x => x.ResumeId).HasMaxLength(100);
            e.Property(x => x.JobSearchStatus).HasMaxLength(32);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Area).HasMaxLength(200);
            e.Property(x => x.SalaryCurrency).HasMaxLength(8);
            e.Property(x => x.EducationLevel).HasMaxLength(100);
            e.Property(x => x.SiteUrl).HasMaxLength(500);
            e.Property(x => x.ApiUrl).HasMaxLength(500);
            e.Property(x => x.PdfUrl).HasMaxLength(1000);
            e.Property(x => x.ContactUrl).HasMaxLength(1000);
            e.Property(x => x.DataJson).HasColumnType("jsonb");
            e.Property(x => x.RawJson).HasColumnType("jsonb");
            e.Property(x => x.DataHash).HasMaxLength(64);
            e.HasIndex(x => x.ResumeId).IsUnique();
            e.HasIndex(x => x.ProspectId);
        });

        b.Entity<HhMatch>(e =>
        {
            e.ToTable("HhMatches", Schema);
            e.Property(x => x.AnalysisStatus).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.AnalysisNote).HasMaxLength(1000);
            e.Property(x => x.Basis).HasMaxLength(8);
            e.Property(x => x.Category).HasMaxLength(24);
            e.Property(x => x.Summary).HasMaxLength(4000);
            e.Property(x => x.Recommendation).HasMaxLength(2000);
            e.Property(x => x.DetailsJson).HasColumnType("jsonb");
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.AnalyzedHash).HasMaxLength(64);
            e.Property(x => x.Review).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.ReviewNote).HasMaxLength(1000);
            e.Property(x => x.ReviewReason).HasMaxLength(24);
            e.Property(x => x.MatchGroup).HasMaxLength(1);
            e.Property(x => x.Eligibility).HasMaxLength(24);
            e.Property(x => x.EligibilityReason).HasMaxLength(1000);
            e.Property(x => x.BreakdownJson).HasColumnType("jsonb");
            e.Property(x => x.EvaluatedHash).HasMaxLength(64);
            e.Property(x => x.EligibilityDecision).HasMaxLength(8);
            e.Property(x => x.EligibilityDecisionNote).HasMaxLength(1000);
            e.HasOne<HhProspectResume>().WithMany().HasForeignKey(x => x.ResumeRowId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Vacancy>().WithMany().HasForeignKey(x => x.VacancyId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<CandidateApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.ProspectId, x.VacancyId }).IsUnique();
            e.HasIndex(x => new { x.VacancyId, x.Score });
            e.HasIndex(x => new { x.AnalysisStatus, x.VacancyId });
            e.HasIndex(x => new { x.VacancyId, x.MatchGroup });
            e.HasIndex(x => x.EngineVersion);
        });

        b.Entity<HhMatchScore>(e =>
        {
            e.ToTable("HhMatchScores", Schema);
            e.Property(x => x.Basis).HasMaxLength(8);
            e.Property(x => x.Category).HasMaxLength(24);
            e.Property(x => x.Summary).HasMaxLength(4000);
            e.Property(x => x.DetailsJson).HasColumnType("jsonb");
            e.Property(x => x.WeightsJson).HasMaxLength(300);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.ResumeHash).HasMaxLength(64);
            e.Property(x => x.MatchGroup).HasMaxLength(1);
            e.Property(x => x.Eligibility).HasMaxLength(24);
            e.Property(x => x.EligibilityReason).HasMaxLength(1000);
            e.Property(x => x.BreakdownJson).HasColumnType("jsonb");
            e.HasOne<HhMatch>().WithMany().HasForeignKey(x => x.MatchId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.MatchId, x.Version }).IsUnique();
        });

        // Журнал платных открытий: без каскада к найденному человеку — расходы помнятся и после удаления его данных.
        b.Entity<HhContactOpening>(e =>
        {
            e.ToTable("HhContactOpenings", Schema);
            e.Property(x => x.ResumeId).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Reason).HasMaxLength(2000);
            e.Property(x => x.CostNote).HasMaxLength(300);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.Property(x => x.ExternalRef).HasMaxLength(200);
            e.HasOne<HhProspect>().WithMany().HasForeignKey(x => x.ProspectId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.ResumeId).IsUnique().HasFilter("\"Status\" IN ('Confirmed', 'Sending', 'Opened', 'Uncertain')")
                .HasDatabaseName("IX_HhContactOpenings_ResumeId_Active");
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.ProspectId);
        });

        b.Entity<HhProspectEvent>(e =>
        {
            e.ToTable("HhProspectEvents", Schema);
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.Kind).HasMaxLength(24);
            e.Property(x => x.Text).HasMaxLength(2000);
            e.Property(x => x.DataJson).HasColumnType("jsonb");
            e.HasOne<HhProspect>().WithMany().HasForeignKey(x => x.ProspectId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ProspectId, x.At });
        });

        // AI-вопросы вакансии: настройки, версии наборов, вопросы; AI-интервью по откликам и отчёты.
        b.Entity<VacancyQuestionSettings>(e =>
        {
            e.ToTable("VacancyQuestionSettings", Schema);
            e.HasKey(x => x.VacancyId);
            e.Property(x => x.Level).HasMaxLength(12);
            e.Property(x => x.Difficulty).HasMaxLength(12);
            e.Property(x => x.CountsJson).HasMaxLength(500);
            e.Property(x => x.CategoriesJson).HasMaxLength(500);
            e.HasOne<Vacancy>().WithMany().HasForeignKey(x => x.VacancyId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<VacancyQuestionSet>(e =>
        {
            e.ToTable("VacancyQuestionSets", Schema);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Origin).HasMaxLength(8);
            e.Property(x => x.SourceHash).HasMaxLength(64);
            e.Property(x => x.SettingsJson).HasMaxLength(1000);
            e.Property(x => x.ProfileJson).HasMaxLength(8000);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasOne<Vacancy>().WithMany().HasForeignKey(x => x.VacancyId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Questions).WithOne().HasForeignKey(q => q.SetId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.VacancyId, x.Version }).IsUnique();
            e.HasIndex(x => x.VacancyId).IsUnique().HasFilter("\"Status\" = 'Active'").HasDatabaseName("IX_VacancyQuestionSets_VacancyId_Active");
        });

        b.Entity<VacancyQuestion>(e =>
        {
            e.ToTable("VacancyQuestions", Schema);
            e.Property(x => x.Code).HasMaxLength(8);
            e.Property(x => x.Category).HasMaxLength(16);
            e.Property(x => x.Competency).HasMaxLength(200);
            e.Property(x => x.Text).HasMaxLength(1000);
            e.Property(x => x.Difficulty).HasMaxLength(12);
            e.Property(x => x.Expected).HasMaxLength(1000);
            e.Property(x => x.Origin).HasMaxLength(8);
            e.HasIndex(x => new { x.SetId, x.Order });
        });

        b.Entity<AiInterviewItem>(e =>
        {
            e.ToTable("AiInterviewItems", Schema);
            e.Property(x => x.QuestionCode).HasMaxLength(8);
            e.Property(x => x.Category).HasMaxLength(16);
            e.Property(x => x.Competency).HasMaxLength(200);
            e.Property(x => x.QuestionText).HasMaxLength(1000);
            e.Property(x => x.Status).HasMaxLength(12);
            e.Property(x => x.AnswerText).HasMaxLength(2000);
            e.Property(x => x.Rationale).HasMaxLength(1000);
            e.Property(x => x.ConfirmedJson).HasMaxLength(2000);
            e.Property(x => x.GapsJson).HasMaxLength(2000);
            e.Property(x => x.Language).HasMaxLength(8);
            e.HasOne<CandidateApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ApplicationId, x.AskedAt });
        });

        b.Entity<AiInterviewReport>(e =>
        {
            e.ToTable("AiInterviewReports", Schema);
            e.Property(x => x.Trigger).HasMaxLength(8);
            e.Property(x => x.AverageScore).HasPrecision(4, 2);
            e.Property(x => x.CategoryScoresJson).HasMaxLength(2000);
            e.Property(x => x.StrongJson).HasMaxLength(2000);
            e.Property(x => x.GapsJson).HasMaxLength(2000);
            e.Property(x => x.ToVerifyJson).HasMaxLength(4000);
            e.Property(x => x.SummaryJson).HasMaxLength(8000);
            e.Property(x => x.Recommendation).HasMaxLength(24);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.HasOne<CandidateApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ApplicationId, x.CreatedAt });
        });

        // Список запретов связи: не связан внешним ключом с кандидатом — переживает удаление его данных (CandidateId обнуляет служба хранения).
        b.Entity<ContactSuppression>(e =>
        {
            e.ToTable("ContactSuppressions", Schema);
            e.Property(x => x.Kind).HasMaxLength(40);
            e.Property(x => x.ValueHash).HasMaxLength(64);
            e.Property(x => x.Reason).HasMaxLength(32);
            e.Property(x => x.Source).HasMaxLength(16);
            e.Property(x => x.LiftBasis).HasMaxLength(1000);
            e.HasIndex(x => new { x.Kind, x.ValueHash }).IsUnique().HasFilter("\"LiftedAt\" IS NULL");
            e.HasIndex(x => x.CandidateId);
        });

        b.Entity<CandidateIntentEvent>(e =>
        {
            e.ToTable("IntentEvents", Schema);
            e.Property(x => x.Text).HasMaxLength(2000);
            e.Property(x => x.Intent).HasMaxLength(32);
            e.Property(x => x.Language).HasMaxLength(8);
            e.Property(x => x.Confidence).HasPrecision(3, 2);
            e.Property(x => x.Detector).HasMaxLength(8);
            e.Property(x => x.Action).HasMaxLength(24);
            e.Property(x => x.StatusBefore).HasMaxLength(64);
            e.Property(x => x.StatusAfter).HasMaxLength(64);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.Result).HasMaxLength(16);
            e.HasOne<Candidate>().WithMany().HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.CandidateId, x.CreatedAt });
        });

        b.Entity<RecruitmentException>(e =>
        {
            e.ToTable("Exceptions", Schema);
            e.Property(x => x.Kind).HasMaxLength(24);
            e.Property(x => x.Message).HasMaxLength(2000);
            e.Property(x => x.DedupKey).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Resolution).HasMaxLength(1000);
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            e.HasIndex(x => x.DedupKey).IsUnique().HasFilter("\"Status\" = 'Open' AND \"DedupKey\" IS NOT NULL");
            e.HasIndex(x => x.CandidateId);
        });

        b.Entity<RecruitmentSettings>(e =>
        {
            e.ToTable("Settings", Schema);
            // Имя ключа — как в базе: EF выбирал его среди одноимённых таблиц Settings, без таблицы Sales Base оно иначе сдвинулось бы.
            e.HasKey(x => x.Id).HasName("PK_Settings2");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.AssistantName).HasMaxLength(200);
            e.Property(x => x.InterviewDays).HasMaxLength(20);
            e.Property(x => x.InterviewSlotMinutes).HasDefaultValue(45);
            e.Property(x => x.InterviewDays).HasDefaultValue("1,2,3,4,5,6");
            e.Property(x => x.InterviewDayStart).HasDefaultValue(new TimeOnly(10, 0));
            e.Property(x => x.InterviewDayEnd).HasDefaultValue(new TimeOnly(18, 0));
            // Включены по умолчанию и в уже созданной строке настроек: false сохраняется как значение, true — по умолчанию базы.
            e.Property(x => x.KanbanAutomation).HasDefaultValue(true).HasSentinel(true);
            e.Property(x => x.InternshipAfterOffer).HasDefaultValue(true).HasSentinel(true);
        });

        b.Entity<RecruitmentConsentText>(e =>
        {
            e.ToTable("ConsentTexts", Schema);
            e.HasKey(x => x.Version);
            e.Property(x => x.Version).ValueGeneratedNever();
            e.Property(x => x.Text).HasMaxLength(8000);
        });
    }
}
