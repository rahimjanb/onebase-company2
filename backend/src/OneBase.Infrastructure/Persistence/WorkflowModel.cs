using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Workflow;

namespace OneBase.Infrastructure.Persistence;

/// <summary>
/// Универсальные процессы (схема workflow): определения и их версии (граф — jsonb), правила автоматизации, правила уведомлений,
/// производственный календарь и журнал изменений настроек. Имена ключей, индексов и ограничений — явные, с префиксом Workflow.
/// </summary>
internal static class WorkflowModel
{
    public const string Schema = "workflow";

    public static void Configure(ModelBuilder b)
    {
        b.Entity<WorkflowDefinition>(e =>
        {
            e.ToTable("Definitions", Schema);
            e.HasKey(x => x.Id).HasName("PK_WorkflowDefinitions");
            e.Property(x => x.Module).HasMaxLength(32);
            e.Property(x => x.Code).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Version).IsRowVersion();
            // Опубликованная версия — простая ссылка без внешнего ключа: иначе определение и его версии зависят друг от друга по кругу.
            e.HasIndex(x => new { x.Module, x.Code }).IsUnique().HasDatabaseName("UX_WorkflowDefinitions_Module_Code");
            e.HasMany(x => x.Versions).WithOne(x => x.Definition).HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowVersions_Definitions_DefinitionId");
        });

        b.Entity<WorkflowVersion>(e =>
        {
            e.ToTable("Versions", Schema, t =>
            {
                t.HasCheckConstraint("CK_WorkflowVersions_Number", "\"Number\" >= 0");
                t.HasCheckConstraint("CK_WorkflowVersions_DraftNumber", "(\"Status\" = 'Draft') = (\"Number\" = 0)");
            });
            e.HasKey(x => x.Id).HasName("PK_WorkflowVersions");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Graph).HasColumnType("jsonb");
            e.Property(x => x.Comment).HasMaxLength(1000);
            e.Property(x => x.Checksum).HasMaxLength(64);
            e.Property(x => x.Version).IsRowVersion();
            // Номер опубликованной версии уникален в процессе; черновик (номер 0) — не больше одного на процесс.
            e.HasIndex(x => new { x.DefinitionId, x.Number }).IsUnique().HasDatabaseName("UX_WorkflowVersions_DefinitionId_Number");
        });

        b.Entity<WorkflowRule>(e =>
        {
            e.ToTable("Rules", Schema);
            e.HasKey(x => x.Id).HasName("PK_WorkflowRules");
            e.Property(x => x.Module).HasMaxLength(32);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Trigger).HasMaxLength(64);
            e.Property(x => x.Condition).HasColumnType("jsonb");
            e.Property(x => x.Actions).HasColumnType("jsonb");
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.Module, x.Trigger, x.IsActive }).HasDatabaseName("IX_WorkflowRules_Module_Trigger_IsActive");
            e.HasIndex(x => x.DefinitionId).HasDatabaseName("IX_WorkflowRules_DefinitionId");
            e.HasOne<WorkflowDefinition>().WithMany().HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowRules_Definitions_DefinitionId");
        });

        b.Entity<WorkflowNotificationRule>(e =>
        {
            e.ToTable("NotificationRules", Schema, t =>
                t.HasCheckConstraint("CK_WorkflowNotificationRules_OffsetDays", "\"OffsetDays\" IS NULL OR \"OffsetDays\" BETWEEN -365 AND 365"));
            e.HasKey(x => x.Id).HasName("PK_WorkflowNotificationRules");
            e.Property(x => x.Module).HasMaxLength(32);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Event).HasMaxLength(64);
            e.Property(x => x.Recipients).HasColumnType("jsonb");
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Body).HasMaxLength(2000);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.Module, x.Event, x.IsActive }).HasDatabaseName("IX_WorkflowNotificationRules_Module_Event_IsActive");
            e.HasIndex(x => x.DefinitionId).HasDatabaseName("IX_WorkflowNotificationRules_DefinitionId");
            e.HasOne<WorkflowDefinition>().WithMany().HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowNotificationRules_Definitions_DefinitionId");
        });

        b.Entity<WorkflowHoliday>(e =>
        {
            e.ToTable("Holidays", Schema);
            e.HasKey(x => x.Date).HasName("PK_WorkflowHolidays");
            e.Property(x => x.Name).HasMaxLength(200);
        });

        b.Entity<WorkflowSettingChange>(e =>
        {
            e.ToTable("SettingChanges", Schema);
            e.HasKey(x => x.Id).HasName("PK_WorkflowSettingChanges");
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.Module).HasMaxLength(32);
            e.Property(x => x.Entity).HasMaxLength(64);
            e.Property(x => x.Action).HasMaxLength(32);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Before).HasColumnType("jsonb");
            e.Property(x => x.After).HasColumnType("jsonb");
            e.Property(x => x.Comment).HasMaxLength(1000);
            e.HasIndex(x => new { x.Module, x.At }).HasDatabaseName("IX_WorkflowSettingChanges_Module_At");
            e.HasIndex(x => new { x.Entity, x.EntityId }).HasDatabaseName("IX_WorkflowSettingChanges_Entity_EntityId");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_WorkflowSettingChanges_Users_ActorId");
        });

        ConfigureRuntime(b);
    }

    /// <summary>
    /// Исполнение: экземпляры (закреплённая версия — ссылка Restrict: версию с заявками в пути не удалить), этапы, исполнители, решения,
    /// журнал и таймеры. Сотрудники не удаляются (только отключаются), поэтому ссылки на них — Restrict.
    /// </summary>
    private static void ConfigureRuntime(ModelBuilder b)
    {
        b.Entity<WorkflowInstance>(e =>
        {
            e.ToTable("Instances", Schema);
            e.HasKey(x => x.Id).HasName("PK_WorkflowInstances");
            e.Property(x => x.Module).HasMaxLength(32);
            e.Property(x => x.Subject).HasMaxLength(64);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Data).HasColumnType("jsonb");
            e.Property(x => x.Error).HasMaxLength(2000);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.Subject, x.SubjectId }).IsUnique().HasDatabaseName("UX_WorkflowInstances_Subject_SubjectId");
            e.HasIndex(x => x.Status).HasDatabaseName("IX_WorkflowInstances_Status");
            e.HasIndex(x => x.VersionId).HasDatabaseName("IX_WorkflowInstances_VersionId");
            e.HasOne(x => x.Definition).WithMany().HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_WorkflowInstances_Definitions_DefinitionId");
            e.HasOne(x => x.PinnedVersion).WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_WorkflowInstances_Versions_VersionId");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.StartedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_WorkflowInstances_Users_StartedById");
        });

        b.Entity<WorkflowStep>(e =>
        {
            e.ToTable("Steps", Schema);
            e.HasKey(x => x.Id).HasName("PK_WorkflowSteps");
            e.Property(x => x.NodeKey).HasMaxLength(40);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Outcome).HasMaxLength(16);
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.Property(x => x.Data).HasColumnType("jsonb");
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.InstanceId, x.Seq }).IsUnique().HasDatabaseName("UX_WorkflowSteps_InstanceId_Seq");
            e.HasIndex(x => new { x.Status, x.Kind }).HasDatabaseName("IX_WorkflowSteps_Status_Kind");
            e.HasOne(x => x.Instance).WithMany().HasForeignKey(x => x.InstanceId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowSteps_Instances_InstanceId");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.FinishedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_WorkflowSteps_Users_FinishedById");
        });

        b.Entity<WorkflowAssignment>(e =>
        {
            e.ToTable("Assignments", Schema);
            e.HasKey(x => x.Id).HasName("PK_WorkflowAssignments");
            e.Property(x => x.Role).HasMaxLength(16);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Comment).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.UserId, x.Status }).HasDatabaseName("IX_WorkflowAssignments_UserId_Status");
            e.HasIndex(x => x.StepId).HasDatabaseName("IX_WorkflowAssignments_StepId");
            e.HasIndex(x => x.InstanceId).HasDatabaseName("IX_WorkflowAssignments_InstanceId");
            e.HasOne(x => x.Step).WithMany().HasForeignKey(x => x.StepId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowAssignments_Steps_StepId");
            e.HasOne<WorkflowInstance>().WithMany().HasForeignKey(x => x.InstanceId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowAssignments_Instances_InstanceId");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_WorkflowAssignments_Users_UserId");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.ReassignedFromId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_WorkflowAssignments_Users_ReassignedFromId");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.AssignedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_WorkflowAssignments_Users_AssignedById");
            e.HasOne<OneBase.Domain.Work.WorkTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_WorkflowAssignments_WorkTasks_TaskId");
        });

        b.Entity<WorkflowDecision>(e =>
        {
            e.ToTable("Decisions", Schema);
            e.HasKey(x => x.Id).HasName("PK_WorkflowDecisions");
            e.Property(x => x.Decision).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.HasIndex(x => x.InstanceId).HasDatabaseName("IX_WorkflowDecisions_InstanceId");
            e.HasIndex(x => x.StepId).HasDatabaseName("IX_WorkflowDecisions_StepId");
            e.HasOne(x => x.Step).WithMany().HasForeignKey(x => x.StepId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowDecisions_Steps_StepId");
            e.HasOne<WorkflowInstance>().WithMany().HasForeignKey(x => x.InstanceId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowDecisions_Instances_InstanceId");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_WorkflowDecisions_Users_UserId");
        });

        b.Entity<WorkflowEvent>(e =>
        {
            e.ToTable("Events", Schema);
            e.HasKey(x => x.Id).HasName("PK_WorkflowEvents");
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.ActorKind).HasMaxLength(16);
            e.Property(x => x.Kind).HasMaxLength(64);
            e.Property(x => x.NodeKey).HasMaxLength(40);
            e.Property(x => x.Text).HasMaxLength(2000);
            e.Property(x => x.Data).HasColumnType("jsonb");
            e.HasIndex(x => new { x.InstanceId, x.Id }).HasDatabaseName("IX_WorkflowEvents_InstanceId_Id");
            e.HasOne<WorkflowInstance>().WithMany().HasForeignKey(x => x.InstanceId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowEvents_Instances_InstanceId");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_WorkflowEvents_Users_ActorId");
        });

        b.Entity<WorkflowTimer>(e =>
        {
            e.ToTable("Timers", Schema);
            e.HasKey(x => x.Id).HasName("PK_WorkflowTimers");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Version).IsRowVersion();
            // Один таймер вида на этап: повторное создание (повтор операции) не плодит дублей.
            e.HasIndex(x => new { x.StepId, x.Kind }).IsUnique().HasDatabaseName("UX_WorkflowTimers_StepId_Kind");
            e.HasIndex(x => x.DueAt).HasFilter("\"FiredAt\" IS NULL").HasDatabaseName("IX_WorkflowTimers_DueAt_Pending");
            e.HasOne<WorkflowStep>().WithMany().HasForeignKey(x => x.StepId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowTimers_Steps_StepId");
            e.HasOne<WorkflowInstance>().WithMany().HasForeignKey(x => x.InstanceId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowTimers_Instances_InstanceId");
        });

        // Сделанное по уведомлениям и правилам «ЕСЛИ → ТО»: одно правило по одному поводу процесса — один раз.
        b.Entity<WorkflowAutomationLog>(e =>
        {
            e.ToTable("AutomationLog", Schema);
            e.HasKey(x => x.Id).HasName("PK_WorkflowAutomationLog");
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.RuleKind).HasMaxLength(16);
            e.Property(x => x.Key).HasMaxLength(200);
            e.Property(x => x.Text).HasMaxLength(1000);
            e.HasIndex(x => new { x.RuleId, x.InstanceId, x.Key }).IsUnique().HasDatabaseName("UX_WorkflowAutomationLog_Rule_Instance_Key");
            e.HasIndex(x => x.InstanceId).HasDatabaseName("IX_WorkflowAutomationLog_InstanceId");
            e.HasOne<WorkflowInstance>().WithMany().HasForeignKey(x => x.InstanceId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_WorkflowAutomationLog_Instances_InstanceId");
        });
    }
}
