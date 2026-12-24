using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Crm;

namespace OneBase.Infrastructure.Persistence;

/// <summary>
/// Схема "finance" — «Финансы: план»: направления групп номенклатуры 1С, курсы плана, кредиты и займы с графиком платежей, плановые платежи
/// платёжного календаря, бюджет по статьям, наличные расходы вне 1С. Данные 1С здесь не хранятся — только то, что вводят люди.
/// Имена ключей и индексов — явные, с префиксом Finance.
/// </summary>
internal static class FinancePlanModel
{
    private const string Schema = "finance";

    public static void Configure(ModelBuilder b)
    {
        b.Entity<FinanceGroupDirection>(e =>
        {
            e.ToTable("GroupDirections", Schema);
            e.HasKey(x => x.Id).HasName("PK_FinanceGroupDirections");
            e.Property(x => x.GroupSourceId).HasMaxLength(128);
            e.HasIndex(x => x.GroupSourceId).IsUnique().HasDatabaseName("UX_FinanceGroupDirections_GroupSourceId");
            e.HasIndex(x => x.DirectionId).HasDatabaseName("IX_FinanceGroupDirections_DirectionId");
            e.HasOne(x => x.Direction).WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_FinanceGroupDirections_Dictionary_DirectionId");
        });

        b.Entity<FinanceRate>(e =>
        {
            e.ToTable("Rates", Schema, t => t.HasCheckConstraint("CK_FinanceRates_Rate", "\"Rate\" > 0"));
            e.HasKey(x => x.Id).HasName("PK_FinanceRates");
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.HasIndex(x => x.Currency).IsUnique().HasDatabaseName("UX_FinanceRates_Currency");
            e.HasOne(x => x.UpdatedBy).WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceRates_Users_UpdatedById");
        });

        b.Entity<FinanceLoan>(e =>
        {
            e.ToTable("Loans", Schema, t =>
            {
                t.HasCheckConstraint("CK_FinanceLoans_Principal", "\"Principal\" > 0");
                t.HasCheckConstraint("CK_FinanceLoans_RatePercent", "\"RatePercent\" BETWEEN 0 AND 100");
                t.HasCheckConstraint("CK_FinanceLoans_Dates", "\"EndDate\" > \"StartDate\"");
            });
            e.HasKey(x => x.Id).HasName("PK_FinanceLoans");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Lender).HasMaxLength(200);
            e.Property(x => x.ContractNumber).HasMaxLength(100);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Principal).HasPrecision(18, 2);
            e.Property(x => x.RatePercent).HasPrecision(7, 3);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasIndex(x => x.EndDate).HasDatabaseName("IX_FinanceLoans_EndDate");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceLoans_Users_CreatedById");
            e.HasMany(x => x.Payments).WithOne(x => x.Loan).HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_FinanceLoanPayments_Loans_LoanId");
        });

        b.Entity<FinanceLoanPayment>(e =>
        {
            e.ToTable("LoanPayments", Schema, t => t.HasCheckConstraint("CK_FinanceLoanPayments_Amounts", "\"Principal\" >= 0 AND \"Interest\" >= 0"));
            e.HasKey(x => x.Id).HasName("PK_FinanceLoanPayments");
            e.Property(x => x.Principal).HasPrecision(18, 2);
            e.Property(x => x.Interest).HasPrecision(18, 2);
            e.HasIndex(x => new { x.LoanId, x.DueDate }).HasDatabaseName("IX_FinanceLoanPayments_LoanId_DueDate");
            e.HasIndex(x => new { x.PaidOn, x.DueDate }).HasDatabaseName("IX_FinanceLoanPayments_PaidOn_DueDate");
        });

        b.Entity<FinancePlannedPayment>(e =>
        {
            e.ToTable("PlannedPayments", Schema, t =>
            {
                t.HasCheckConstraint("CK_FinancePlannedPayments_Amount", "\"Amount\" > 0");
                // Сверка с оплатами (ДДС): закрыто не больше суммы платежа — даже если сумму поменяют в другом месте.
                t.HasCheckConstraint("CK_FinancePlannedPayments_Matched", "\"MatchedAmount\" >= 0 AND \"MatchedAmount\" <= \"Amount\"");
            });
            e.HasKey(x => x.Id).HasName("PK_FinancePlannedPayments");
            e.Property(x => x.Flow).HasConversion<string>().HasMaxLength(8);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Counterparty).HasMaxLength(200);
            e.Property(x => x.DocumentNumber).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.HasIndex(x => new { x.PaidOn, x.Date }).HasDatabaseName("IX_FinancePlannedPayments_PaidOn_Date");
            e.HasIndex(x => x.SeriesId).HasDatabaseName("IX_FinancePlannedPayments_SeriesId");
            e.Property(x => x.CostKind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.HasIndex(x => x.PurchaseOrderId).HasFilter("\"PurchaseOrderId\" IS NOT NULL").HasDatabaseName("IX_FinancePlannedPayments_PurchaseOrderId");
            e.HasOne<OneBase.Domain.Procurement.ProcurementPurchaseOrder>().WithMany().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinancePlannedPayments_PurchaseOrders_PurchaseOrderId");
            e.HasIndex(x => x.CreatedById).HasDatabaseName("IX_PlannedPayments_CreatedById");
            e.HasIndex(x => new { x.CreatedById, x.ClientKey }).IsUnique().HasFilter("\"ClientKey\" IS NOT NULL")
                .HasDatabaseName("IX_FinancePlannedPayments_CreatedById_ClientKey");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinancePlannedPayments_Users_CreatedById");
            // ДДС: юрлицо, статья, ИНН контрагента обязательства и закрытая оплатами сумма.
            e.Property(x => x.CounterpartyInn).HasMaxLength(20);
            e.Property(x => x.MatchedAmount).HasPrecision(18, 2);
            e.HasIndex(x => x.LegalEntityId).HasDatabaseName("IX_FinancePlannedPayments_LegalEntityId");
            e.HasIndex(x => x.CashFlowItemId).HasDatabaseName("IX_FinancePlannedPayments_CashFlowItemId");
            e.HasOne(x => x.LegalEntity).WithMany().HasForeignKey(x => x.LegalEntityId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinancePlannedPayments_LegalEntities_LegalEntityId");
            e.HasOne(x => x.CashFlowItem).WithMany().HasForeignKey(x => x.CashFlowItemId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinancePlannedPayments_CashFlowItems_CashFlowItemId");
            // График платежей заявки на закупку: ссылка на заявку и ключ части графика (повтор не дублирует строки).
            e.Property(x => x.ScheduleKey).HasMaxLength(100);
            e.HasIndex(x => x.ProcurementRequestId).HasFilter("\"ProcurementRequestId\" IS NOT NULL")
                .HasDatabaseName("IX_FinancePlannedPayments_ProcurementRequestId");
            e.HasIndex(x => x.ScheduleKey).IsUnique().HasFilter("\"ScheduleKey\" IS NOT NULL").HasDatabaseName("UX_FinancePlannedPayments_ScheduleKey");
            e.HasOne<OneBase.Domain.Procurement.ProcurementRequest>().WithMany().HasForeignKey(x => x.ProcurementRequestId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_FinancePlannedPayments_Requests_ProcurementRequestId");
            // Оплата поставщику по поставке ВЭД: поставку удалили — платёж остаётся в плане без привязки (деньги могли уже уйти).
            e.HasIndex(x => x.ShipmentId).HasFilter("\"ShipmentId\" IS NOT NULL").HasDatabaseName("IX_FinancePlannedPayments_ShipmentId");
            e.HasOne<CrmShipment>().WithMany().HasForeignKey(x => x.ShipmentId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinancePlannedPayments_Shipments_ShipmentId");
        });

        b.Entity<FinanceBudgetLine>(e =>
        {
            e.ToTable("BudgetLines", Schema, t => t.HasCheckConstraint("CK_FinanceBudgetLines_Month", "\"Month\" BETWEEN 1 AND 12"));
            e.HasKey(x => x.Id).HasName("PK_FinanceBudgetLines");
            e.Property(x => x.Article).HasMaxLength(40);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.HasIndex(x => new { x.Year, x.Article, x.Month }).IsUnique().HasDatabaseName("UX_FinanceBudgetLines_Year_Article_Month");
        });

        b.Entity<FinanceCashExpense>(e =>
        {
            e.ToTable("CashExpenses", Schema, t => t.HasCheckConstraint("CK_FinanceCashExpenses_Amount", "\"Amount\" > 0"));
            e.HasKey(x => x.Id).HasName("PK_FinanceCashExpenses");
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Category).HasMaxLength(100);
            e.Property(x => x.PaidBy).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(2000);
            e.HasIndex(x => x.Date).HasDatabaseName("IX_FinanceCashExpenses_Date");
            e.HasIndex(x => x.DirectionId).HasDatabaseName("IX_FinanceCashExpenses_DirectionId");
            e.HasOne(x => x.Direction).WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashExpenses_Dictionary_DirectionId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_FinanceCashExpenses_Users_CreatedById");
        });
    }
}
