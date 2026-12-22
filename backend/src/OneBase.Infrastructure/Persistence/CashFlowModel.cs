using Microsoft.EntityFrameworkCore;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Infrastructure.Persistence;

/// <summary>
/// ДДС (схема finance): статьи, счета юрлиц, лента фактических операций и её история, загрузки выписок, правила разнесения и их история,
/// сверка обязательств с оплатами, пороги уверенности. Имена ключей, индексов и ограничений — явные, с префиксом Finance / CashFlow.
/// </summary>
internal static class CashFlowModel
{
    private const string Schema = "finance";

    public static void Configure(ModelBuilder b)
    {
        b.Entity<CashFlowItem>(e =>
        {
            e.ToTable("CashFlowItems", Schema);
            e.HasKey(x => x.Id).HasName("PK_FinanceCashFlowItems");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Group).HasMaxLength(200);
            e.Property(x => x.Section).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Hint).HasMaxLength(1000);
            e.Property(x => x.OneCItemId).HasMaxLength(128);
            // Название уникально среди общих статей и среди статей одного юрлица (NULLS NOT DISTINCT: две общие с одним названием — нельзя).
            e.HasIndex(x => new { x.LegalEntityId, x.Name }).IsUnique().AreNullsDistinct(false).HasDatabaseName("UX_FinanceCashFlowItems_LegalEntityId_Name");
            e.HasOne(x => x.LegalEntity).WithMany().HasForeignKey(x => x.LegalEntityId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinanceCashFlowItems_LegalEntities_LegalEntityId");
            e.HasOne(x => x.UpdatedBy).WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashFlowItems_Users_UpdatedById");
            e.HasIndex(x => x.UpdatedById).HasDatabaseName("IX_FinanceCashFlowItems_UpdatedById");
        });

        b.Entity<FinanceBankAccount>(e =>
        {
            e.ToTable("BankAccounts", Schema);
            e.HasKey(x => x.Id).HasName("PK_FinanceBankAccounts");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Bank).HasMaxLength(200);
            e.Property(x => x.Number).HasMaxLength(64);
            e.Property(x => x.OpeningBalance).HasPrecision(18, 2);
            e.HasIndex(x => new { x.LegalEntityId, x.Name }).IsUnique().HasDatabaseName("UX_FinanceBankAccounts_LegalEntityId_Name");
            e.HasOne(x => x.LegalEntity).WithMany().HasForeignKey(x => x.LegalEntityId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinanceBankAccounts_LegalEntities_LegalEntityId");
        });

        b.Entity<CashFlowImport>(e =>
        {
            e.ToTable("CashFlowImports", Schema);
            e.HasKey(x => x.Id).HasName("PK_FinanceCashFlowImports");
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.StorageKey).HasMaxLength(500);
            e.HasIndex(x => new { x.LegalEntityId, x.CreatedAt }).HasDatabaseName("IX_FinanceCashFlowImports_LegalEntityId_CreatedAt");
            e.HasIndex(x => x.Sha256).HasDatabaseName("IX_FinanceCashFlowImports_Sha256");
            e.HasOne(x => x.LegalEntity).WithMany().HasForeignKey(x => x.LegalEntityId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinanceCashFlowImports_LegalEntities_LegalEntityId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashFlowImports_Users_CreatedById");
            e.HasIndex(x => x.CreatedById).HasDatabaseName("IX_FinanceCashFlowImports_CreatedById");
        });

        b.Entity<ClassificationRule>(e =>
        {
            e.ToTable("ClassificationRules", Schema, t => t.HasCheckConstraint("CK_FinanceClassificationRules_Condition",
                "\"CounterpartyInn\" IS NOT NULL OR \"Counterparty\" IS NOT NULL OR \"PurposeWords\" IS NOT NULL"));
            e.HasKey(x => x.Id).HasName("PK_FinanceClassificationRules");
            e.Property(x => x.Direction).HasConversion<string>().HasMaxLength(8);
            e.Property(x => x.CounterpartyInn).HasMaxLength(20);
            e.Property(x => x.Counterparty).HasMaxLength(200);
            e.Property(x => x.PurposeWords).HasMaxLength(500);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => new { x.Enabled, x.LegalEntityId }).HasDatabaseName("IX_FinanceClassificationRules_Enabled_LegalEntityId");
            e.HasIndex(x => x.ItemId).HasDatabaseName("IX_FinanceClassificationRules_ItemId");
            e.HasIndex(x => x.LegalEntityId).HasDatabaseName("IX_FinanceClassificationRules_LegalEntityId");
            e.HasIndex(x => x.AccountId).HasDatabaseName("IX_FinanceClassificationRules_AccountId");
            e.HasIndex(x => x.ProjectId).HasDatabaseName("IX_FinanceClassificationRules_ProjectId");
            e.HasIndex(x => x.CreatedById).HasDatabaseName("IX_FinanceClassificationRules_CreatedById");
            e.HasIndex(x => x.UpdatedById).HasDatabaseName("IX_FinanceClassificationRules_UpdatedById");
            e.HasOne(x => x.LegalEntity).WithMany().HasForeignKey(x => x.LegalEntityId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinanceClassificationRules_LegalEntities_LegalEntityId");
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinanceClassificationRules_BankAccounts_AccountId");
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinanceClassificationRules_CashFlowItems_ItemId");
            e.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceClassificationRules_Dictionary_ProjectId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceClassificationRules_Users_CreatedById");
            e.HasOne(x => x.UpdatedBy).WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceClassificationRules_Users_UpdatedById");
        });

        b.Entity<ClassificationRuleChange>(e =>
        {
            e.ToTable("ClassificationRuleChanges", Schema);
            e.HasKey(x => x.Id).HasName("PK_FinanceClassificationRuleChanges");
            e.Property(x => x.Action).HasMaxLength(16);
            e.Property(x => x.Snapshot).HasColumnType("jsonb");
            e.HasIndex(x => new { x.RuleId, x.CreatedAt }).HasDatabaseName("IX_FinanceClassificationRuleChanges_RuleId_CreatedAt");
            e.HasIndex(x => x.UserId).HasDatabaseName("IX_FinanceClassificationRuleChanges_UserId");
            e.HasOne(x => x.Rule).WithMany().HasForeignKey(x => x.RuleId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_FinanceClassificationRuleChanges_ClassificationRules_RuleId");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceClassificationRuleChanges_Users_UserId");
        });

        b.Entity<CashFlowOperation>(e =>
        {
            e.ToTable("CashFlowOperations", Schema, t =>
            {
                t.HasCheckConstraint("CK_FinanceCashFlowOperations_Amount", "\"Amount\" > 0");
                t.HasCheckConstraint("CK_FinanceCashFlowOperations_AmountUzs", "\"AmountUzs\" IS NULL OR \"AmountUzs\" >= 0");
                t.HasCheckConstraint("CK_FinanceCashFlowOperations_Matched", "\"MatchedAmount\" >= 0 AND \"MatchedAmount\" <= \"Amount\"");
                t.HasCheckConstraint("CK_FinanceCashFlowOperations_Confidence", "\"Confidence\" IS NULL OR \"Confidence\" BETWEEN 0 AND 100");
            });
            e.HasKey(x => x.Id).HasName("PK_FinanceCashFlowOperations");
            e.Property(x => x.Direction).HasConversion<string>().HasMaxLength(8);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.AmountUzs).HasPrecision(20, 2);
            e.Property(x => x.RateSource).HasMaxLength(16);
            e.Property(x => x.Counterparty).HasMaxLength(300);
            e.Property(x => x.CounterpartyInn).HasMaxLength(20);
            e.Property(x => x.Purpose).HasMaxLength(2000);
            e.Property(x => x.DocumentNumber).HasMaxLength(100);
            e.Property(x => x.BankReference).HasMaxLength(100);
            e.Property(x => x.ClassifiedBy).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ClassificationNote).HasMaxLength(1000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.SourceKey).HasMaxLength(128);
            e.Property(x => x.MatchedAmount).HasPrecision(18, 2);
            e.Property(x => x.Version).IsConcurrencyToken();
            // Отчёт ДДС: юрлицо и период; фильтры ленты; ключ источника — защита от повторной загрузки той же строки.
            e.HasIndex(x => new { x.LegalEntityId, x.Date }).HasDatabaseName("IX_FinanceCashFlowOperations_LegalEntityId_Date");
            e.HasIndex(x => new { x.LegalEntityId, x.SourceKey }).IsUnique().HasFilter("\"SourceKey\" IS NOT NULL")
                .HasDatabaseName("UX_FinanceCashFlowOperations_LegalEntityId_SourceKey");
            e.HasIndex(x => new { x.LegalEntityId, x.BankReference }).HasFilter("\"BankReference\" IS NOT NULL")
                .HasDatabaseName("IX_FinanceCashFlowOperations_LegalEntityId_BankReference");
            e.HasIndex(x => x.Status).HasDatabaseName("IX_FinanceCashFlowOperations_Status");
            e.HasIndex(x => x.ItemId).HasDatabaseName("IX_FinanceCashFlowOperations_ItemId");
            e.HasIndex(x => x.SuggestedItemId).HasDatabaseName("IX_FinanceCashFlowOperations_SuggestedItemId");
            e.HasIndex(x => x.AccountId).HasDatabaseName("IX_FinanceCashFlowOperations_AccountId");
            e.HasIndex(x => x.RuleId).HasDatabaseName("IX_FinanceCashFlowOperations_RuleId");
            e.HasIndex(x => x.ProjectId).HasDatabaseName("IX_FinanceCashFlowOperations_ProjectId");
            e.HasIndex(x => x.ImportId).HasDatabaseName("IX_FinanceCashFlowOperations_ImportId");
            e.HasIndex(x => x.CounterpartyInn).HasDatabaseName("IX_FinanceCashFlowOperations_CounterpartyInn");
            e.HasIndex(x => x.CreatedById).HasDatabaseName("IX_FinanceCashFlowOperations_CreatedById");
            e.HasIndex(x => x.ConfirmedById).HasDatabaseName("IX_FinanceCashFlowOperations_ConfirmedById");
            e.HasOne(x => x.LegalEntity).WithMany().HasForeignKey(x => x.LegalEntityId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinanceCashFlowOperations_LegalEntities_LegalEntityId");
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinanceCashFlowOperations_BankAccounts_AccountId");
            e.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashFlowOperations_Dictionary_ProjectId");
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinanceCashFlowOperations_CashFlowItems_ItemId");
            e.HasOne(x => x.SuggestedItem).WithMany().HasForeignKey(x => x.SuggestedItemId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashFlowOperations_CashFlowItems_SuggestedItemId");
            e.HasOne(x => x.Rule).WithMany().HasForeignKey(x => x.RuleId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashFlowOperations_ClassificationRules_RuleId");
            e.HasOne(x => x.Import).WithMany().HasForeignKey(x => x.ImportId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashFlowOperations_CashFlowImports_ImportId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashFlowOperations_Users_CreatedById");
            e.HasOne(x => x.ConfirmedBy).WithMany().HasForeignKey(x => x.ConfirmedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashFlowOperations_Users_ConfirmedById");
        });

        b.Entity<CashFlowOperationChange>(e =>
        {
            e.ToTable("CashFlowOperationChanges", Schema);
            e.HasKey(x => x.Id).HasName("PK_FinanceCashFlowOperationChanges");
            e.Property(x => x.Action).HasMaxLength(16);
            e.Property(x => x.Field).HasMaxLength(40);
            e.Property(x => x.Before).HasMaxLength(2000);
            e.Property(x => x.After).HasMaxLength(2000);
            e.HasIndex(x => new { x.OperationId, x.CreatedAt }).HasDatabaseName("IX_FinanceCashFlowOperationChanges_OperationId_CreatedAt");
            e.HasIndex(x => x.UserId).HasDatabaseName("IX_FinanceCashFlowOperationChanges_UserId");
            e.HasOne(x => x.Operation).WithMany().HasForeignKey(x => x.OperationId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_FinanceCashFlowOperationChanges_CashFlowOperations_OperationId");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashFlowOperationChanges_Users_UserId");
        });

        b.Entity<PaymentMatch>(e =>
        {
            e.ToTable("PaymentMatches", Schema, t =>
            {
                t.HasCheckConstraint("CK_FinancePaymentMatches_Amount", "\"Amount\" > 0");
                t.HasCheckConstraint("CK_FinancePaymentMatches_OperationAmount", "\"OperationAmount\" > 0");
            });
            e.HasKey(x => x.Id).HasName("PK_FinancePaymentMatches");
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.OperationAmount).HasPrecision(18, 2);
            // Одна связь на пару «обязательство — оплата»: повтор той же связи не закроет обязательство дважды.
            e.HasIndex(x => new { x.PlannedPaymentId, x.OperationId }).IsUnique().HasDatabaseName("UX_FinancePaymentMatches_PlannedPaymentId_OperationId");
            e.HasIndex(x => x.OperationId).HasDatabaseName("IX_FinancePaymentMatches_OperationId");
            e.HasIndex(x => x.CreatedById).HasDatabaseName("IX_FinancePaymentMatches_CreatedById");
            e.HasOne(x => x.PlannedPayment).WithMany().HasForeignKey(x => x.PlannedPaymentId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinancePaymentMatches_PlannedPayments_PlannedPaymentId");
            e.HasOne(x => x.Operation).WithMany().HasForeignKey(x => x.OperationId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinancePaymentMatches_CashFlowOperations_OperationId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinancePaymentMatches_Users_CreatedById");
        });

        b.Entity<CashFlowSettings>(e =>
        {
            e.ToTable("CashFlowSettings", Schema, t => t.HasCheckConstraint("CK_FinanceCashFlowSettings_Thresholds",
                "\"ReviewThreshold\" BETWEEN 0 AND 100 AND \"AutoThreshold\" BETWEEN 0 AND 100 AND \"ReviewThreshold\" <= \"AutoThreshold\""));
            e.HasKey(x => x.Id).HasName("PK_FinanceCashFlowSettings");
            e.HasOne(x => x.UpdatedBy).WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashFlowSettings_Users_UpdatedById");
            e.HasIndex(x => x.UpdatedById).HasDatabaseName("IX_FinanceCashFlowSettings_UpdatedById");
        });
    }
}
