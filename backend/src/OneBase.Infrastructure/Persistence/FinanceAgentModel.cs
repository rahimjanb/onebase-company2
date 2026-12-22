using Microsoft.EntityFrameworkCore;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Infrastructure.Persistence;

/// <summary>
/// «AI-финансист». Схема finagent — бот Telegram, сотрудники в Telegram, группы и их участники, входящие обновления (журнал и очередь),
/// документы сотрудников. Схема finance — свои юрлица и доступ сотрудников к ним (общие для плана и фактических операций).
/// Имена ключей и индексов — явные, с префиксом FinAgent / Finance.
/// </summary>
internal static class FinanceAgentModel
{
    public const string Schema = "finagent";
    private const string FinanceSchema = "finance";

    public static void Configure(ModelBuilder b)
    {
        b.Entity<FinanceLegalEntity>(e =>
        {
            e.ToTable("LegalEntities", FinanceSchema);
            e.HasKey(x => x.Id).HasName("PK_FinanceLegalEntities");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Inn).HasMaxLength(20);
            e.Property(x => x.OneCOrganizationId).HasMaxLength(128);
            e.HasIndex(x => x.Name).IsUnique().HasDatabaseName("UX_FinanceLegalEntities_Name");
            e.HasIndex(x => x.Inn).IsUnique().HasFilter("\"Inn\" IS NOT NULL").HasDatabaseName("UX_FinanceLegalEntities_Inn");
        });

        b.Entity<FinanceLegalEntityAccess>(e =>
        {
            e.ToTable("LegalEntityAccess", FinanceSchema);
            e.HasKey(x => x.Id).HasName("PK_FinanceLegalEntityAccess");
            e.Property(x => x.Level).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.LegalEntityId, x.UserId }).IsUnique().HasDatabaseName("UX_FinanceLegalEntityAccess_LegalEntityId_UserId");
            e.HasIndex(x => x.UserId).HasDatabaseName("IX_FinanceLegalEntityAccess_UserId");
            e.HasOne(x => x.LegalEntity).WithMany().HasForeignKey(x => x.LegalEntityId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_FinanceLegalEntityAccess_LegalEntities_LegalEntityId");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_FinanceLegalEntityAccess_Users_UserId");
        });

        b.Entity<FinanceAgentBot>(e =>
        {
            e.ToTable("Bots", Schema, t => t.HasCheckConstraint("CK_FinAgentBots_MaxFileMb", "\"MaxFileMb\" BETWEEN 1 AND 20"));
            e.HasKey(x => x.Id).HasName("PK_FinAgentBots");
            e.Property(x => x.TokenProtected).HasMaxLength(2000);
            e.Property(x => x.TokenHint).HasMaxLength(16);
            e.Property(x => x.Username).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Mode).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.WebhookUrl).HasMaxLength(500);
            e.Property(x => x.WebhookSecretHash).HasMaxLength(64);
            e.Property(x => x.AllowedKinds).HasMaxLength(200);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasOne(x => x.UpdatedBy).WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinAgentBots_Users_UpdatedById");
        });

        b.Entity<FinanceAgentUser>(e =>
        {
            e.ToTable("Users", Schema);
            e.HasKey(x => x.Id).HasName("PK_FinAgentUsers");
            e.Property(x => x.Username).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            // Один Telegram-аккаунт — один сотрудник OneBase; у сотрудника может быть несколько аккаунтов (рабочий и личный телефон).
            e.HasIndex(x => x.TelegramUserId).IsUnique().HasDatabaseName("UX_FinAgentUsers_TelegramUserId");
            e.HasIndex(x => x.UserId).HasDatabaseName("IX_FinAgentUsers_UserId");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_FinAgentUsers_Users_UserId");
        });

        b.Entity<FinanceAgentGroup>(e =>
        {
            e.ToTable("Groups", Schema);
            e.HasKey(x => x.Id).HasName("PK_FinAgentGroups");
            e.Property(x => x.Title).HasMaxLength(255);
            e.Property(x => x.ChatType).HasMaxLength(16);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.AllowedKinds).HasMaxLength(200);
            e.HasIndex(x => x.ChatId).IsUnique().HasDatabaseName("UX_FinAgentGroups_ChatId");
            e.HasIndex(x => x.LegalEntityId).HasDatabaseName("IX_FinAgentGroups_LegalEntityId");
            // Юрлицо удалить нельзя, пока к нему привязаны группы и документы: записи не теряют принадлежность.
            e.HasOne(x => x.LegalEntity).WithMany().HasForeignKey(x => x.LegalEntityId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinAgentGroups_LegalEntities_LegalEntityId");
            e.HasOne(x => x.UpdatedBy).WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinAgentGroups_Users_UpdatedById");
            e.HasMany(x => x.Users).WithOne(x => x.Group).HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_FinAgentGroupUsers_Groups_GroupId");
        });

        b.Entity<FinanceAgentGroupUser>(e =>
        {
            e.ToTable("GroupUsers", Schema);
            e.HasKey(x => x.Id).HasName("PK_FinAgentGroupUsers");
            e.HasIndex(x => new { x.GroupId, x.UserId }).IsUnique().HasDatabaseName("UX_FinAgentGroupUsers_GroupId_UserId");
            e.HasIndex(x => x.UserId).HasDatabaseName("IX_FinAgentGroupUsers_UserId");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_FinAgentGroupUsers_Users_UserId");
        });

        b.Entity<FinanceAgentUpdate>(e =>
        {
            e.ToTable("Updates", Schema);
            e.HasKey(x => x.Id).HasName("PK_FinAgentUpdates");
            e.Property(x => x.Kind).HasMaxLength(32);
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Error).HasMaxLength(1000);
            // update_id уникален у бота: повторная доставка того же обновления не создаёт вторую строку.
            e.HasIndex(x => x.UpdateId).IsUnique().HasDatabaseName("UX_FinAgentUpdates_UpdateId");
            e.HasIndex(x => new { x.Status, x.CreatedAt }).HasDatabaseName("IX_FinAgentUpdates_Status_CreatedAt");
        });

        b.HasSequence<long>("DocumentNumbers", Schema);
        b.Entity<FinanceAgentDocument>(e =>
        {
            e.ToTable("Documents", Schema, t => t.HasCheckConstraint("CK_FinAgentDocuments_SizeBytes", "\"SizeBytes\" >= 0"));
            e.HasKey(x => x.Id).HasName("PK_FinAgentDocuments");
            e.Property(x => x.Number).HasDefaultValueSql("nextval('finagent.\"DocumentNumbers\"')");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.FileUniqueId).HasMaxLength(100);
            e.Property(x => x.StorageKey).HasMaxLength(500);
            e.Property(x => x.Caption).HasMaxLength(4096);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.StatusText).HasMaxLength(1000);
            e.HasIndex(x => x.Number).IsUnique().HasDatabaseName("UX_FinAgentDocuments_Number");
            // Одно сообщение Telegram — один документ: повтор обновления не создаёт копию.
            e.HasIndex(x => new { x.ChatId, x.MessageId }).IsUnique().HasDatabaseName("UX_FinAgentDocuments_ChatId_MessageId");
            e.HasIndex(x => x.Sha256).HasDatabaseName("IX_FinAgentDocuments_Sha256");
            e.HasIndex(x => x.FileUniqueId).HasDatabaseName("IX_FinAgentDocuments_FileUniqueId");
            e.HasIndex(x => new { x.LegalEntityId, x.CreatedAt }).HasDatabaseName("IX_FinAgentDocuments_LegalEntityId_CreatedAt");
            e.HasIndex(x => new { x.SenderId, x.CreatedAt }).HasDatabaseName("IX_FinAgentDocuments_SenderId_CreatedAt");
            e.HasIndex(x => x.Status).HasDatabaseName("IX_FinAgentDocuments_Status");
            e.HasOne(x => x.LegalEntity).WithMany().HasForeignKey(x => x.LegalEntityId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinAgentDocuments_LegalEntities_LegalEntityId");
            e.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinAgentDocuments_Groups_GroupId");
            e.HasOne(x => x.Sender).WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinAgentDocuments_Users_SenderId");
            e.HasOne<FinanceAgentDocument>().WithMany().HasForeignKey(x => x.DuplicateOfId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinAgentDocuments_Documents_DuplicateOfId");
        });
    }
}
