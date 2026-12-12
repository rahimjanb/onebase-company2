using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Crm;

namespace OneBase.Infrastructure.Persistence;

/// <summary>
/// «Управление»: схема "manage" — трекер вопросов руководства (вопросы с номером по последовательности IssueNumbers, ход работы) и подписки
/// на утреннюю сводку в Telegram; план менеджеров продаж на месяц (KPI) — в схеме "crm" рядом с данными, по которым считается.
/// Имена ключей и индексов — явные.
/// </summary>
internal static class ManagementModel
{
    private const string Schema = "manage";

    public static void Configure(ModelBuilder b)
    {
        b.HasSequence<int>("IssueNumbers", Schema);
        b.Entity<ManageIssue>(e =>
        {
            e.ToTable("Issues", Schema, t => t.HasCheckConstraint("CK_ManageIssues_Decision", "\"Status\" <> 'Decided' OR \"Decision\" IS NOT NULL"));
            e.HasKey(x => x.Id).HasName("PK_ManageIssues");
            e.Property(x => x.Number).HasDefaultValueSql("nextval('manage.\"IssueNumbers\"')");
            e.HasIndex(x => x.Number).IsUnique().HasDatabaseName("UX_ManageIssues_Number");
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Details).HasMaxLength(4000);
            e.Property(x => x.Urgency).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Area).HasMaxLength(60);
            e.Property(x => x.Decision).HasMaxLength(4000);
            e.HasIndex(x => new { x.Status, x.DueDate }).HasDatabaseName("IX_ManageIssues_Status_DueDate");
            e.HasIndex(x => x.OwnerId).HasDatabaseName("IX_ManageIssues_OwnerId");
            e.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_ManageIssues_Users_OwnerId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_ManageIssues_Users_CreatedById");
            e.HasMany(x => x.Notes).WithOne(x => x.Issue).HasForeignKey(x => x.IssueId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_ManageIssueNotes_Issues_IssueId");
        });

        b.Entity<ManageIssueNote>(e =>
        {
            e.ToTable("IssueNotes", Schema);
            e.HasKey(x => x.Id).HasName("PK_ManageIssueNotes");
            e.Property(x => x.Text).HasMaxLength(2000);
            e.HasIndex(x => new { x.IssueId, x.CreatedAt }).HasDatabaseName("IX_ManageIssueNotes_IssueId_CreatedAt");
            e.HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_ManageIssueNotes_Users_AuthorId");
        });

        b.Entity<ManageDigestSubscription>(e =>
        {
            e.ToTable("DigestSubscriptions", Schema);
            e.HasKey(x => x.Id).HasName("PK_ManageDigestSubscriptions");
            e.Property(x => x.LastError).HasMaxLength(300);
            e.HasIndex(x => x.UserId).IsUnique().HasDatabaseName("UX_ManageDigestSubscriptions_UserId");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_ManageDigestSubscriptions_Users_UserId");
        });

        b.Entity<CrmManagerTarget>(e =>
        {
            e.ToTable("ManagerTargets", "crm", t =>
            {
                t.HasCheckConstraint("CK_CrmManagerTargets_Amounts",
                    "(\"WonUzs\" IS NULL OR \"WonUzs\" >= 0) AND (\"SalesUzs\" IS NULL OR \"SalesUzs\" >= 0) AND (\"ReceiptsUzs\" IS NULL OR \"ReceiptsUzs\" >= 0)"
                    + " AND (\"Activities\" IS NULL OR \"Activities\" >= 0)");
                t.HasCheckConstraint("CK_CrmManagerTargets_Month", "EXTRACT(DAY FROM \"Month\") = 1");
            });
            e.HasKey(x => x.Id).HasName("PK_CrmManagerTargets");
            e.Property(x => x.WonUzs).HasPrecision(18, 2);
            e.Property(x => x.SalesUzs).HasPrecision(18, 2);
            e.Property(x => x.ReceiptsUzs).HasPrecision(18, 2);
            e.HasIndex(x => new { x.UserId, x.Month }).IsUnique().HasDatabaseName("UX_CrmManagerTargets_UserId_Month");
            e.HasIndex(x => x.Month).HasDatabaseName("IX_CrmManagerTargets_Month");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_CrmManagerTargets_Users_UserId");
        });
    }
}
