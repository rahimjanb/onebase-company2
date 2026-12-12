using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Crm;

namespace OneBase.Infrastructure.Persistence;

/// <summary>
/// Схема "crm": клиенты, контакты, оборудование у клиентов, сделки и их графики платежей, история работы с клиентами, справочники CRM,
/// журнал продаж (отгрузки и оплаты клиентов), запросы на расходники, настройки товаров склада и пересчёты склада.
/// Имена ключей и индексов — явные, с префиксом Crm: в других схемах есть одноимённые таблицы.
/// </summary>
internal static class CrmModel
{
    private const string Schema = "crm";

    public static void Configure(ModelBuilder b)
    {
        b.Entity<CrmDictionaryItem>(e =>
        {
            e.ToTable("Dictionary", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmDictionary");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => new { x.Kind, x.Name }).IsUnique().HasDatabaseName("UX_CrmDictionary_Kind_Name");
        });

        b.Entity<CrmClient>(e =>
        {
            e.ToTable("Clients", Schema, t => t.HasCheckConstraint("CK_CrmClients_PaymentTermDays", "\"PaymentTermDays\" IS NULL OR \"PaymentTermDays\" BETWEEN 0 AND 365"));
            e.HasKey(x => x.Id).HasName("PK_CrmClients");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.LegalName).HasMaxLength(300);
            e.Property(x => x.Inn).HasMaxLength(14);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Phone).HasMaxLength(200);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Address).HasMaxLength(500);
            e.Property(x => x.Website).HasMaxLength(200);
            e.Property(x => x.ClipSupplier).HasMaxLength(200);
            e.Property(x => x.ClipSizes).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(4000);
            e.HasIndex(x => x.Inn).IsUnique().HasFilter("\"Inn\" IS NOT NULL").HasDatabaseName("UX_CrmClients_Inn");
            e.HasIndex(x => x.Name).HasDatabaseName("IX_CrmClients_Name");
            e.HasIndex(x => new { x.ManagerId, x.Status }).HasDatabaseName("IX_CrmClients_ManagerId_Status");
            e.HasOne(x => x.Segment).WithMany().HasForeignKey(x => x.SegmentId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmClients_Dictionary_SegmentId");
            e.HasOne(x => x.Region).WithMany().HasForeignKey(x => x.RegionId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmClients_Dictionary_RegionId");
            e.HasOne(x => x.Source).WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmClients_Dictionary_SourceId");
            e.HasOne(x => x.Manager).WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmClients_Users_ManagerId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmClients_Users_CreatedById");
            e.HasMany(x => x.Directions).WithOne(x => x.Client).HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmClientDirections_Clients_ClientId");
            e.HasMany(x => x.Contacts).WithOne(x => x.Client).HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmContacts_Clients_ClientId");
        });

        b.Entity<CrmClientDirection>(e =>
        {
            e.ToTable("ClientDirections", Schema);
            e.HasKey(x => new { x.ClientId, x.DirectionId }).HasName("PK_CrmClientDirections");
            e.HasIndex(x => x.DirectionId).HasDatabaseName("IX_CrmClientDirections_DirectionId");
            e.HasOne(x => x.Direction).WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmClientDirections_Dictionary_DirectionId");
        });

        b.Entity<CrmContact>(e =>
        {
            e.ToTable("Contacts", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmContacts");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Position).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(200);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.HasIndex(x => x.ClientId).HasDatabaseName("IX_CrmContacts_ClientId");
        });

        b.Entity<CrmEquipment>(e =>
        {
            e.ToTable("Equipment", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmEquipment");
            e.Property(x => x.Model).HasMaxLength(200);
            e.Property(x => x.SerialNumber).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasIndex(x => x.ClientId).HasDatabaseName("IX_CrmEquipment_ClientId");
            e.HasIndex(x => x.WarrantyUntil).HasDatabaseName("IX_CrmEquipment_WarrantyUntil");
            e.HasIndex(x => x.DealId).HasDatabaseName("IX_CrmEquipment_DealId");
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmEquipment_Clients_ClientId");
            e.HasOne(x => x.Manufacturer).WithMany().HasForeignKey(x => x.ManufacturerId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmEquipment_Dictionary_ManufacturerId");
            e.HasOne(x => x.Deal).WithMany().HasForeignKey(x => x.DealId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmEquipment_Deals_DealId");
        });

        b.Entity<CrmDeal>(e =>
        {
            e.ToTable("Deals", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmDeals");
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Stage).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.CommissionPercent).HasPrecision(5, 2);
            e.Property(x => x.ExchangeRate).HasPrecision(18, 4);
            e.Property(x => x.ContractNumber).HasMaxLength(100);
            e.Property(x => x.LossComment).HasMaxLength(1000);
            e.Property(x => x.Notes).HasMaxLength(4000);
            e.HasIndex(x => x.ClientId).HasDatabaseName("IX_CrmDeals_ClientId");
            e.HasIndex(x => new { x.Stage, x.ManagerId }).HasDatabaseName("IX_CrmDeals_Stage_ManagerId");
            e.HasIndex(x => x.RevenueMonth).HasDatabaseName("IX_CrmDeals_RevenueMonth");
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmDeals_Clients_ClientId");
            e.HasOne(x => x.Direction).WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmDeals_Dictionary_DirectionId");
            e.HasOne(x => x.Manufacturer).WithMany().HasForeignKey(x => x.ManufacturerId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmDeals_Dictionary_ManufacturerId");
            e.HasOne(x => x.LossReason).WithMany().HasForeignKey(x => x.LossReasonId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmDeals_Dictionary_LossReasonId");
            e.HasOne(x => x.Manager).WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmDeals_Users_ManagerId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmDeals_Users_CreatedById");
            e.HasMany(x => x.Payments).WithOne(x => x.Deal).HasForeignKey(x => x.DealId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmDealPayments_Deals_DealId");
        });

        b.Entity<CrmDealPayment>(e =>
        {
            e.ToTable("DealPayments", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmDealPayments");
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.PaidAmount).HasPrecision(18, 2);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => new { x.DealId, x.DueDate }).HasDatabaseName("IX_CrmDealPayments_DealId_DueDate");
        });

        b.Entity<CrmActivity>(e =>
        {
            e.ToTable("Activities", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmActivities");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Summary).HasMaxLength(4000);
            e.Property(x => x.NextStep).HasMaxLength(500);
            e.HasIndex(x => new { x.ClientId, x.Date }).HasDatabaseName("IX_CrmActivities_ClientId_Date");
            e.HasIndex(x => x.DealId).HasDatabaseName("IX_CrmActivities_DealId");
            e.HasIndex(x => new { x.AuthorId, x.NextStepDue }).HasDatabaseName("IX_CrmActivities_AuthorId_NextStepDue");
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmActivities_Clients_ClientId");
            e.HasOne(x => x.Deal).WithMany().HasForeignKey(x => x.DealId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmActivities_Deals_DealId");
            e.HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmActivities_Users_AuthorId");
        });

        b.Entity<CrmSale>(e =>
        {
            e.ToTable("Sales", Schema, t =>
            {
                t.HasCheckConstraint("CK_CrmSales_Quantity", "\"Quantity\" > 0");
                t.HasCheckConstraint("CK_CrmSales_Amount", "\"Amount\" > 0");
                t.HasCheckConstraint("CK_CrmSales_DueDate", "\"DueDate\" >= \"Date\"");
            });
            e.HasKey(x => x.Id).HasName("PK_CrmSales");
            e.Property(x => x.Article).HasMaxLength(200);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Unit).HasMaxLength(16);
            e.Property(x => x.Price).HasPrecision(18, 2);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.DocumentNumber).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasIndex(x => new { x.ClientId, x.Date }).HasDatabaseName("IX_CrmSales_ClientId_Date");
            e.HasIndex(x => x.Date).HasDatabaseName("IX_CrmSales_Date");
            e.HasIndex(x => x.DirectionId).HasDatabaseName("IX_CrmSales_DirectionId");
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmSales_Clients_ClientId");
            e.HasOne(x => x.Direction).WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmSales_Dictionary_DirectionId");
            e.HasOne(x => x.Manager).WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmSales_Users_ManagerId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmSales_Users_CreatedById");
        });

        b.Entity<CrmReceipt>(e =>
        {
            e.ToTable("Receipts", Schema, t => t.HasCheckConstraint("CK_CrmReceipts_Amount", "\"Amount\" > 0"));
            e.HasKey(x => x.Id).HasName("PK_CrmReceipts");
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.DocumentNumber).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasIndex(x => new { x.ClientId, x.Date }).HasDatabaseName("IX_CrmReceipts_ClientId_Date");
            e.HasIndex(x => x.Date).HasDatabaseName("IX_CrmReceipts_Date");
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmReceipts_Clients_ClientId");
            e.HasOne(x => x.Direction).WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmReceipts_Dictionary_DirectionId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmReceipts_Users_CreatedById");
        });

        b.Entity<CrmRequest>(e =>
        {
            e.ToTable("Requests", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmRequests");
            e.Property(x => x.Product).HasMaxLength(100);
            e.Property(x => x.Text).HasMaxLength(1000);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Price).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.HasIndex(x => new { x.Status, x.Date }).HasDatabaseName("IX_CrmRequests_Status_Date");
            e.HasIndex(x => x.ClientId).HasDatabaseName("IX_CrmRequests_ClientId");
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmRequests_Clients_ClientId");
            e.HasOne(x => x.Manufacturer).WithMany().HasForeignKey(x => x.ManufacturerId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmRequests_Dictionary_ManufacturerId");
            e.HasOne(x => x.Manager).WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmRequests_Users_ManagerId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmRequests_Users_CreatedById");
        });

        b.Entity<CrmGoodsItem>(e =>
        {
            e.ToTable("GoodsItems", Schema, t =>
            {
                t.HasCheckConstraint("CK_CrmGoodsItems_PurchasePrice", "\"PurchasePrice\" IS NULL OR \"PurchasePrice\" >= 0");
                t.HasCheckConstraint("CK_CrmGoodsItems_LeadTimeDays", "\"LeadTimeDays\" IS NULL OR \"LeadTimeDays\" BETWEEN 0 AND 730");
                t.HasCheckConstraint("CK_CrmGoodsItems_MinQty", "\"MinQty\" IS NULL OR \"MinQty\" >= 0");
            });
            e.HasKey(x => x.Id).HasName("PK_CrmGoodsItems");
            e.Property(x => x.ItemSourceId).HasMaxLength(128);
            e.Property(x => x.PurchasePrice).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.MinQty).HasPrecision(18, 3);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasIndex(x => x.ItemSourceId).IsUnique().HasDatabaseName("UX_CrmGoodsItems_ItemSourceId");
            e.HasOne(x => x.Direction).WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmGoodsItems_Dictionary_DirectionId");
            e.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmGoodsItems_Dictionary_SupplierId");
            e.HasOne(x => x.UpdatedBy).WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmGoodsItems_Users_UpdatedById");
        });

        b.Entity<CrmStockCount>(e =>
        {
            e.ToTable("StockCounts", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmStockCounts");
            e.Property(x => x.WarehouseSourceId).HasMaxLength(128);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.HasIndex(x => x.Date).HasDatabaseName("IX_CrmStockCounts_Date");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmStockCounts_Users_CreatedById");
            e.HasOne(x => x.CompletedBy).WithMany().HasForeignKey(x => x.CompletedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmStockCounts_Users_CompletedById");
            e.HasMany(x => x.Lines).WithOne(x => x.Count).HasForeignKey(x => x.CountId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmStockCountLines_StockCounts_CountId");
        });

        b.Entity<CrmStockCountLine>(e =>
        {
            e.ToTable("StockCountLines", Schema, t => t.HasCheckConstraint("CK_CrmStockCountLines_Counted", "\"Counted\" IS NULL OR \"Counted\" >= 0"));
            e.HasKey(x => x.Id).HasName("PK_CrmStockCountLines");
            e.Property(x => x.ItemSourceId).HasMaxLength(128);
            e.Property(x => x.Counted).HasPrecision(18, 3);
            e.Property(x => x.BookQty).HasPrecision(18, 3);
            e.Property(x => x.UnitCost).HasPrecision(18, 4);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => new { x.CountId, x.ItemSourceId }).IsUnique().HasDatabaseName("UX_CrmStockCountLines_CountId_ItemSourceId");
        });
    }
}
