using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;

namespace OneBase.Infrastructure.Persistence;

/// <summary>
/// Настраиваемые закупки (схема procurement): типы закупок, условия оплаты и их части, правила согласования, условия клиентов,
/// типы документов, а также новые поля поставщика и заявки. Всё — добавочно: старые заявки и настройки не меняются.
/// </summary>
internal static class ProcurementSetupModel
{
    private const string Schema = ProcurementModel.Schema;

    public static void Configure(ModelBuilder b)
    {
        b.Entity<ProcurementType>(e =>
        {
            e.ToTable("Types", Schema);
            e.HasKey(x => x.Id).HasName("PK_ProcurementTypes");
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.BaseKind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.RequiredFields).HasColumnType("jsonb");
            e.Property(x => x.StockRules).HasColumnType("jsonb");
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => x.Code).IsUnique().HasDatabaseName("UX_ProcurementTypes_Code");
            e.HasIndex(x => x.Name).IsUnique().HasDatabaseName("UX_ProcurementTypes_Name");
            e.HasIndex(x => x.DefinitionId).IsUnique().HasDatabaseName("UX_ProcurementTypes_DefinitionId");
            e.HasOne<WorkflowDefinition>().WithMany().HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementTypes_Definitions_DefinitionId");
            e.HasOne<ProcurementPaymentTerm>().WithMany().HasForeignKey(x => x.SupplierTermId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementTypes_PaymentTerms_SupplierTermId");
            e.HasOne<ProcurementPaymentTerm>().WithMany().HasForeignKey(x => x.ClientTermId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementTypes_PaymentTerms_ClientTermId");
            e.HasOne<ProcurementPaymentTerm>().WithMany().HasForeignKey(x => x.WarrantyClientTermId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementTypes_PaymentTerms_WarrantyClientTermId");
            e.HasIndex(x => x.SupplierTermId).HasDatabaseName("IX_ProcurementTypes_SupplierTermId");
            e.HasIndex(x => x.ClientTermId).HasDatabaseName("IX_ProcurementTypes_ClientTermId");
            e.HasIndex(x => x.WarrantyClientTermId).HasDatabaseName("IX_ProcurementTypes_WarrantyClientTermId");
        });

        b.Entity<ProcurementPaymentTerm>(e =>
        {
            e.ToTable("PaymentTerms", Schema);
            e.HasKey(x => x.Id).HasName("PK_ProcurementPaymentTerms");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Party).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.DayKind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.Party, x.Name }).IsUnique().HasDatabaseName("UX_ProcurementPaymentTerms_Party_Name");
            e.HasMany(x => x.Parts).WithOne().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_ProcurementPaymentTermParts_PaymentTerms_TermId");
        });

        b.Entity<ProcurementPaymentTermPart>(e =>
        {
            e.ToTable("PaymentTermParts", Schema, t =>
            {
                t.HasCheckConstraint("CK_ProcurementPaymentTermParts_Value",
                    "(\"Percent\" IS NULL) <> (\"Amount\" IS NULL) AND (\"Percent\" IS NULL OR (\"Percent\" > 0 AND \"Percent\" <= 100)) AND (\"Amount\" IS NULL OR \"Amount\" > 0)");
                t.HasCheckConstraint("CK_ProcurementPaymentTermParts_OffsetDays", "\"OffsetDays\" BETWEEN -365 AND 365");
            });
            e.HasKey(x => x.Id).HasName("PK_ProcurementPaymentTermParts");
            e.Property(x => x.Percent).HasPrecision(5, 2);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Base).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => new { x.TermId, x.SortOrder }).HasDatabaseName("IX_ProcurementPaymentTermParts_TermId_SortOrder");
        });

        b.Entity<ProcurementApprovalRule>(e =>
        {
            e.ToTable("ApprovalRules", Schema, t =>
                t.HasCheckConstraint("CK_ProcurementApprovalRules_Amounts",
                    "(\"MinAmount\" IS NULL OR \"MinAmount\" >= 0) AND (\"MaxAmount\" IS NULL OR \"MaxAmount\" >= 0) AND (\"MinAmount\" IS NULL OR \"MaxAmount\" IS NULL OR \"MinAmount\" <= \"MaxAmount\")"));
            e.HasKey(x => x.Id).HasName("PK_ProcurementApprovalRules");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.MinAmount).HasPrecision(18, 2);
            e.Property(x => x.MaxAmount).HasPrecision(18, 2);
            e.Property(x => x.Levels).HasColumnType("jsonb");
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.IsActive, x.Priority }).HasDatabaseName("IX_ProcurementApprovalRules_IsActive_Priority");
            e.HasIndex(x => x.TypeId).HasDatabaseName("IX_ProcurementApprovalRules_TypeId");
            e.HasIndex(x => x.DepartmentId).HasDatabaseName("IX_ProcurementApprovalRules_DepartmentId");
            e.HasIndex(x => x.SupplierId).HasDatabaseName("IX_ProcurementApprovalRules_SupplierId");
            e.HasOne<ProcurementType>().WithMany().HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementApprovalRules_Types_TypeId");
            e.HasOne<OneBase.Domain.Identity.Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementApprovalRules_Departments_DepartmentId");
            e.HasOne<ProcurementSupplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementApprovalRules_Suppliers_SupplierId");
        });

        b.Entity<ProcurementClientTerms>(e =>
        {
            e.ToTable("ClientTerms", Schema, t =>
            {
                t.HasCheckConstraint("CK_ProcurementClientTerms_PrepaymentPercent", "\"PrepaymentPercent\" IS NULL OR (\"PrepaymentPercent\" > 0 AND \"PrepaymentPercent\" <= 100)");
                t.HasCheckConstraint("CK_ProcurementClientTerms_Amounts", "(\"MinOrderAmount\" IS NULL OR \"MinOrderAmount\" >= 0) AND (\"DebtLimit\" IS NULL OR \"DebtLimit\" >= 0)");
            });
            e.HasKey(x => x.ClientId).HasName("PK_ProcurementClientTerms");
            e.Property(x => x.ClientId).ValueGeneratedNever();
            e.Property(x => x.PrepaymentPercent).HasPrecision(5, 2);
            e.Property(x => x.MinOrderAmount).HasPrecision(18, 2);
            e.Property(x => x.DebtLimit).HasPrecision(18, 2);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<OneBase.Domain.Crm.CrmClient>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_ProcurementClientTerms_Clients_ClientId");
            e.HasOne<ProcurementPaymentTerm>().WithMany().HasForeignKey(x => x.PaymentTermId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementClientTerms_PaymentTerms_PaymentTermId");
            e.HasIndex(x => x.PaymentTermId).HasDatabaseName("IX_ProcurementClientTerms_PaymentTermId");
        });

        b.Entity<ProcurementDocumentType>(e =>
        {
            e.ToTable("DocumentTypes", Schema);
            e.HasKey(x => x.Id).HasName("PK_ProcurementDocumentTypes");
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Formats).HasMaxLength(200);
            e.HasIndex(x => x.Code).IsUnique().HasDatabaseName("UX_ProcurementDocumentTypes_Code");
            e.HasIndex(x => x.Name).IsUnique().HasDatabaseName("UX_ProcurementDocumentTypes_Name");
        });

        // Условия поставщика: шаблон оплаты, валюта, минимальная сумма, поставка, ответственный менеджер, договорённости.
        b.Entity<ProcurementSupplier>(e =>
        {
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.MinOrderAmount).HasPrecision(18, 2);
            e.Property(x => x.DeliveryTerms).HasMaxLength(500);
            e.Property(x => x.Agreements).HasMaxLength(2000);
            e.HasIndex(x => x.PaymentTermId).HasDatabaseName("IX_ProcurementSuppliers_PaymentTermId");
            e.HasIndex(x => x.ManagerId).HasDatabaseName("IX_ProcurementSuppliers_ManagerId");
            e.HasOne<ProcurementPaymentTerm>().WithMany().HasForeignKey(x => x.PaymentTermId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementSuppliers_PaymentTerms_PaymentTermId");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_ProcurementSuppliers_Users_ManagerId");
        });

        // Заявка: тип закупки (у старых заявок пусто — они идут прежним маршрутом), клиент, гарантия, снимок условий на момент запуска.
        b.Entity<ProcurementRequest>(e =>
        {
            e.Property(x => x.TermsSnapshot).HasColumnType("jsonb");
            e.HasIndex(x => x.TypeId).HasDatabaseName("IX_ProcurementRequests_TypeId");
            e.HasIndex(x => x.ClientId).HasDatabaseName("IX_ProcurementRequests_ClientId");
            e.HasOne<ProcurementType>().WithMany().HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementRequests_Types_TypeId");
            e.HasOne<OneBase.Domain.Crm.CrmClient>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementRequests_Clients_ClientId");
            // Оборудование клиента и поставщик заявки (этап 3): оборудование удалили из CRM — ссылка очищается, поставщика с заявками не удалить.
            e.HasIndex(x => x.EquipmentId).HasDatabaseName("IX_ProcurementRequests_EquipmentId");
            e.HasIndex(x => x.SupplierId).HasDatabaseName("IX_ProcurementRequests_SupplierId");
            e.HasOne<OneBase.Domain.Crm.CrmEquipment>().WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_ProcurementRequests_Equipment_EquipmentId");
            e.HasOne<ProcurementSupplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementRequests_Suppliers_SupplierId");
            // Продажа клиенту и график платежей (этап 6).
            e.Property(x => x.ClientAmount).HasPrecision(18, 2);
            e.Property(x => x.ClientCurrency).HasMaxLength(3);
            e.Property(x => x.ScheduleParties).HasMaxLength(32);
            e.HasIndex(x => x.SchedulePending).HasFilter("\"SchedulePending\"").HasDatabaseName("IX_ProcurementRequests_SchedulePending");
        });

        // Тип закупки для запчастей сервисных заявок (этап 6): тип удалить нельзя, пока он выбран.
        b.Entity<ProcurementSettings>(e =>
        {
            e.HasOne<ProcurementType>().WithMany().HasForeignKey(x => x.ServiceTypeId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_ProcurementSettings_Types_ServiceTypeId");
        });
    }
}
