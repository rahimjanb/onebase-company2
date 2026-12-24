using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Crm;

namespace OneBase.Infrastructure.Persistence;

/// <summary>
/// Схема "crm": клиенты, контакты, оборудование у клиентов, сделки и их графики платежей, история работы с клиентами, справочники CRM,
/// журнал продаж (отгрузки и оплаты клиентов), запросы на расходники, настройки товаров склада и пересчёты склада, сервисные заявки с выездами
/// и запчастями (номера — из последовательности crm."ServiceTicketNumbers"), поставки по сделкам с затратами, партии сырья с фурами (номера —
/// crm."LotNumbers"; продажи партии — отгрузки журнала продаж с LotId).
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
            e.ToTable("Equipment", Schema, t => t.HasCheckConstraint("CK_CrmEquipment_ServiceIntervalMonths",
                "\"ServiceIntervalMonths\" IS NULL OR \"ServiceIntervalMonths\" BETWEEN 1 AND 60"));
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
            e.Property(x => x.Scheme).HasConversion<string>().HasMaxLength(16);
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
            e.HasIndex(x => x.LotId).HasDatabaseName("IX_CrmSales_LotId");
            e.HasOne(x => x.Lot).WithMany().HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmSales_Lots_LotId");
            e.HasIndex(x => x.SaleDocumentId).HasDatabaseName("IX_CrmSales_SaleDocumentId");
            e.HasOne(x => x.SaleDocument).WithMany(d => d.Lines).HasForeignKey(x => x.SaleDocumentId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_CrmSales_SaleDocuments_SaleDocumentId");
            e.HasIndex(x => x.ItemId).HasDatabaseName("IX_CrmSales_ItemId");
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmSales_ProcurementItems_ItemId");
            e.HasIndex(x => x.ServicePartId).HasFilter("\"ServicePartId\" IS NOT NULL").HasDatabaseName("IX_CrmSales_ServicePartId");
            e.HasOne<CrmServicePart>().WithMany().HasForeignKey(x => x.ServicePartId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmSales_ServiceParts_ServicePartId");
            // Отменённые строки (продажа отменена) не участвуют ни в журнале, ни в расчётах и сводках; видны только в продаже и истории.
            e.HasQueryFilter(x => x.CancelledAt == null);
        });

        b.Entity<CrmSaleDocument>(e =>
        {
            e.ToTable("SaleDocuments", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmSaleDocuments");
            e.Property(x => x.Number).HasMaxLength(32);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.CancelReason).HasMaxLength(1000);
            e.HasIndex(x => x.Number).IsUnique().HasDatabaseName("UX_CrmSaleDocuments_Number");
            e.HasIndex(x => x.ClientKey).IsUnique().HasFilter("\"ClientKey\" IS NOT NULL").HasDatabaseName("UX_CrmSaleDocuments_ClientKey");
            e.HasIndex(x => x.ReplacesId).IsUnique().HasFilter("\"ReplacesId\" IS NOT NULL").HasDatabaseName("UX_CrmSaleDocuments_ReplacesId");
            e.HasIndex(x => new { x.ClientId, x.Date }).HasDatabaseName("IX_CrmSaleDocuments_ClientId_Date");
            e.HasIndex(x => x.Date).HasDatabaseName("IX_CrmSaleDocuments_Date");
            e.HasIndex(x => x.CancelledAt).HasDatabaseName("IX_CrmSaleDocuments_CancelledAt");
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmSaleDocuments_Clients_ClientId");
            e.HasOne(x => x.CancelledBy).WithMany().HasForeignKey(x => x.CancelledById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_CrmSaleDocuments_Users_CancelledById");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmSaleDocuments_Users_CreatedById");
            e.HasOne<OneBase.Domain.Procurement.ProcurementStockDocument>().WithMany().HasForeignKey(x => x.StockDocumentId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_CrmSaleDocuments_StockDocuments_StockDocumentId");
            e.HasOne<OneBase.Domain.Procurement.ProcurementStockDocument>().WithMany().HasForeignKey(x => x.ReversalDocumentId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_CrmSaleDocuments_StockDocuments_ReversalDocumentId");
            e.HasOne<CrmSaleDocument>().WithMany().HasForeignKey(x => x.ReplacesId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmSaleDocuments_SaleDocuments_ReplacesId");
            e.HasIndex(x => x.ServiceTicketId).HasFilter("\"ServiceTicketId\" IS NOT NULL").HasDatabaseName("IX_CrmSaleDocuments_ServiceTicketId");
            e.HasOne<CrmServiceTicket>().WithMany().HasForeignKey(x => x.ServiceTicketId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_CrmSaleDocuments_ServiceTickets_ServiceTicketId");
        });

        b.Entity<CrmChange>(e =>
        {
            e.ToTable("Changes", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmChanges");
            e.Property(x => x.Entity).HasMaxLength(16);
            e.Property(x => x.Action).HasMaxLength(16);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.Before).HasColumnType("jsonb");
            e.Property(x => x.After).HasColumnType("jsonb");
            e.HasIndex(x => new { x.Entity, x.EntityId }).HasDatabaseName("IX_CrmChanges_Entity_EntityId");
            e.HasIndex(x => new { x.ClientId, x.CreatedAt }).HasDatabaseName("IX_CrmChanges_ClientId_CreatedAt");
            e.HasIndex(x => x.CreatedAt).HasDatabaseName("IX_CrmChanges_CreatedAt");
            e.HasOne(x => x.Actor).WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmChanges_Users_ActorId");
            e.HasOne<CrmClient>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmChanges_Clients_ClientId");
        });

        b.Entity<CrmQuote>(e =>
        {
            e.ToTable("Quotes", Schema, t =>
            {
                t.HasCheckConstraint("CK_CrmQuotes_ValidUntil", "\"ValidUntil\" >= \"Date\"");
                t.HasCheckConstraint("CK_CrmQuotes_Margin", "\"MarginPercent\" >= 0 AND \"MarginPercent\" < 100");
                t.HasCheckConstraint("CK_CrmQuotes_Prepayment", "\"PrepaymentPercent\" >= 0 AND \"PrepaymentPercent\" <= 100");
            });
            e.HasKey(x => x.Id).HasName("PK_CrmQuotes");
            e.Property(x => x.Number).HasMaxLength(32);
            e.Property(x => x.BuyerName).HasMaxLength(300);
            e.Property(x => x.BuyerCity).HasMaxLength(300);
            e.Property(x => x.EquipmentText).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.VatPercent).HasPrecision(5, 2);
            e.Property(x => x.MarginPercent).HasPrecision(5, 2);
            e.Property(x => x.DutyPercent).HasPrecision(5, 2);
            e.Property(x => x.RoundTo).HasPrecision(18, 2);
            e.Property(x => x.EurRate).HasPrecision(18, 4);
            e.Property(x => x.UsdRate).HasPrecision(18, 4);
            e.Property(x => x.OrderOverhead).HasPrecision(18, 2);
            e.Property(x => x.OverheadCurrency).HasMaxLength(3);
            e.Property(x => x.PaymentTerms).HasMaxLength(500);
            e.Property(x => x.DeliveryTime).HasMaxLength(500);
            e.Property(x => x.DeliveryTerms).HasMaxLength(500);
            e.Property(x => x.Warranty).HasMaxLength(500);
            e.Property(x => x.Remark).HasMaxLength(2000);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.SupplierInvoice).HasMaxLength(500);
            e.Property(x => x.Subtotal).HasPrecision(18, 2);
            e.Property(x => x.VatAmount).HasPrecision(18, 2);
            e.Property(x => x.Total).HasPrecision(18, 2);
            e.Property(x => x.CostTotal).HasPrecision(18, 2);
            e.Property(x => x.Supplier).HasColumnType("jsonb");
            e.Property(x => x.CancelReason).HasMaxLength(1000);
            e.HasIndex(x => new { x.Date, x.Number }).IsUnique().HasDatabaseName("UX_CrmQuotes_Date_Number");
            e.HasIndex(x => new { x.ClientId, x.Date }).HasDatabaseName("IX_CrmQuotes_ClientId_Date");
            e.HasIndex(x => x.Status).HasDatabaseName("IX_CrmQuotes_Status");
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmQuotes_Clients_ClientId");
            e.HasOne(x => x.Equipment).WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmQuotes_Equipment_EquipmentId");
            e.HasOne(x => x.Manager).WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmQuotes_Users_ManagerId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmQuotes_Users_CreatedById");
            e.HasOne(x => x.CancelledBy).WithMany().HasForeignKey(x => x.CancelledById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmQuotes_Users_CancelledById");
            e.HasOne<CrmQuote>().WithMany().HasForeignKey(x => x.CopiedFromId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmQuotes_Quotes_CopiedFromId");
            e.Property(x => x.PrepaymentPercent).HasPrecision(5, 2);
            e.Property(x => x.InvoiceNumber).HasMaxLength(100);
            e.HasIndex(x => x.ServiceTicketId).HasDatabaseName("IX_CrmQuotes_ServiceTicketId");
            e.HasOne<CrmServiceTicket>().WithMany().HasForeignKey(x => x.ServiceTicketId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_CrmQuotes_ServiceTickets_ServiceTicketId");
            e.HasIndex(x => x.DealId).HasDatabaseName("IX_CrmQuotes_DealId");
            e.HasOne(x => x.Deal).WithMany().HasForeignKey(x => x.DealId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmQuotes_Deals_DealId");
            e.HasMany(x => x.Lines).WithOne(x => x.Quote).HasForeignKey(x => x.QuoteId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmQuoteLines_Quotes_QuoteId");
            e.HasMany(x => x.Units).WithOne(x => x.Quote).HasForeignKey(x => x.QuoteId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmQuoteEquipment_Quotes_QuoteId");
        });

        b.Entity<CrmQuoteUnit>(e =>
        {
            e.ToTable("QuoteEquipment", Schema);
            e.HasKey(x => new { x.QuoteId, x.EquipmentId }).HasName("PK_CrmQuoteEquipment");
            e.HasIndex(x => x.EquipmentId).HasDatabaseName("IX_CrmQuoteEquipment_EquipmentId");
            e.HasOne(x => x.Equipment).WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmQuoteEquipment_Equipment_EquipmentId");
        });

        b.Entity<CrmQuoteLine>(e =>
        {
            e.ToTable("QuoteLines", Schema, t => t.HasCheckConstraint("CK_CrmQuoteLines_Quantity", "\"Quantity\" > 0"));
            e.HasKey(x => x.Id).HasName("PK_CrmQuoteLines");
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Article).HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(500);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Unit).HasMaxLength(16);
            e.Property(x => x.UnitCost).HasPrecision(18, 4);
            e.Property(x => x.CostCurrency).HasMaxLength(3);
            e.Property(x => x.MarginPercent).HasPrecision(5, 2);
            e.Property(x => x.PriceOverride).HasPrecision(18, 2);
            e.Property(x => x.LandedCost).HasPrecision(18, 2);
            e.Property(x => x.Price).HasPrecision(18, 2);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.HasIndex(x => new { x.QuoteId, x.LineNo }).IsUnique().HasDatabaseName("UX_CrmQuoteLines_QuoteId_LineNo");
            e.HasIndex(x => x.ItemId).HasDatabaseName("IX_CrmQuoteLines_ItemId");
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmQuoteLines_ProcurementItems_ItemId");
            e.Property(x => x.ServiceKind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.CostSource).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => x.ServicePartId).HasDatabaseName("IX_CrmQuoteLines_ServicePartId");
            e.HasOne<CrmServicePart>().WithMany().HasForeignKey(x => x.ServicePartId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_CrmQuoteLines_ServiceParts_ServicePartId");
            e.HasOne<CrmServiceVisit>().WithMany().HasForeignKey(x => x.ServiceVisitId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_CrmQuoteLines_ServiceVisits_ServiceVisitId");
            e.HasIndex(x => x.EquipmentId).HasDatabaseName("IX_CrmQuoteLines_EquipmentId");
            e.HasOne(x => x.Equipment).WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmQuoteLines_Equipment_EquipmentId");
        });

        b.Entity<CrmQuoteSettings>(e =>
        {
            e.ToTable("QuoteSettings", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmQuoteSettings");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.SupplierName).HasMaxLength(300);
            e.Property(x => x.Inn).HasMaxLength(32);
            e.Property(x => x.LegalAddress).HasMaxLength(500);
            e.Property(x => x.BankAccount).HasMaxLength(64);
            e.Property(x => x.BankName).HasMaxLength(300);
            e.Property(x => x.Mfo).HasMaxLength(16);
            e.Property(x => x.OfficeAddress).HasMaxLength(500);
            e.Property(x => x.Phone).HasMaxLength(64);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Website).HasMaxLength(200);
            e.Property(x => x.SignerName).HasMaxLength(200);
            e.Property(x => x.SignerTitle).HasMaxLength(200);
            e.Property(x => x.AccentColor).HasMaxLength(7);
            e.Property(x => x.VatPercent).HasPrecision(5, 2);
            e.Property(x => x.MarginPercent).HasPrecision(5, 2);
            e.Property(x => x.DutyPercent).HasPrecision(5, 2);
            e.Property(x => x.RoundTo).HasPrecision(18, 2);
            e.Property(x => x.PaymentTerms).HasMaxLength(500);
            e.Property(x => x.DeliveryTime).HasMaxLength(500);
            e.Property(x => x.DeliveryTerms).HasMaxLength(500);
            e.Property(x => x.Warranty).HasMaxLength(500);
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmQuoteSettings_Users_UpdatedById");
        });

        b.Entity<CrmSheetImportRun>(e =>
        {
            e.ToTable("SheetImportRuns", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmSheetImportRuns");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.FileName).HasMaxLength(300);
            e.Property(x => x.FileHash).HasMaxLength(64);
            e.Property(x => x.Totals).HasColumnType("jsonb");
            e.Property(x => x.Report).HasColumnType("jsonb");
            e.HasIndex(x => x.CreatedAt).HasDatabaseName("IX_CrmSheetImportRuns_CreatedAt");
            e.HasOne(x => x.Actor).WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmSheetImportRuns_Users_ActorId");
        });

        b.Entity<CrmSheetImportLink>(e =>
        {
            e.ToTable("SheetImportLinks", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmSheetImportLinks");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Sheet).HasMaxLength(100);
            e.Property(x => x.Key).HasMaxLength(400);
            e.Property(x => x.Entity).HasMaxLength(16);
            e.Property(x => x.Hash).HasMaxLength(40);
            e.HasIndex(x => new { x.Kind, x.Sheet, x.Key }).IsUnique().HasDatabaseName("UX_CrmSheetImportLinks_Kind_Sheet_Key");
            e.HasIndex(x => new { x.Entity, x.EntityId }).HasDatabaseName("IX_CrmSheetImportLinks_Entity_EntityId");
            e.HasOne<CrmSheetImportRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmSheetImportLinks_Runs_RunId");
        });

        b.Entity<CrmCatalogModel>(e =>
        {
            e.ToTable("CatalogModels", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmCatalogModels");
            e.Property(x => x.Model).HasMaxLength(200);
            e.Property(x => x.Type).HasMaxLength(200);
            e.Property(x => x.Product).HasMaxLength(500);
            e.Property(x => x.PurchasePrice).HasPrecision(18, 2);
            e.Property(x => x.ClientPrice).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.HasIndex(x => new { x.ManufacturerId, x.Model }).IsUnique().AreNullsDistinct(false).HasDatabaseName("UX_CrmCatalogModels_Manufacturer_Model");
            e.HasOne(x => x.Manufacturer).WithMany().HasForeignKey(x => x.ManufacturerId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_CrmCatalogModels_Dictionary_ManufacturerId");
        });

        b.Entity<CrmCatalogPart>(e =>
        {
            e.ToTable("CatalogParts", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmCatalogParts");
            e.Property(x => x.Article).HasMaxLength(100);
            e.Property(x => x.ArticleKey).HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(500);
            e.Property(x => x.NameRu).HasMaxLength(500);
            e.Property(x => x.PartType).HasMaxLength(100);
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.HasIndex(x => new { x.ManufacturerId, x.ArticleKey }).IsUnique().AreNullsDistinct(false).HasDatabaseName("UX_CrmCatalogParts_Manufacturer_ArticleKey");
            e.HasIndex(x => x.ArticleKey).HasDatabaseName("IX_CrmCatalogParts_ArticleKey");
            e.HasOne(x => x.Manufacturer).WithMany().HasForeignKey(x => x.ManufacturerId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_CrmCatalogParts_Dictionary_ManufacturerId");
        });

        b.Entity<CrmCatalogUsage>(e =>
        {
            e.ToTable("CatalogUsages", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmCatalogUsages");
            e.Property(x => x.Node).HasMaxLength(300);
            e.Property(x => x.Position).HasMaxLength(50);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Name).HasMaxLength(500);
            e.Property(x => x.NameRu).HasMaxLength(500);
            e.Property(x => x.PartType).HasMaxLength(100);
            e.Property(x => x.Source).HasMaxLength(500);
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.HasIndex(x => new { x.ModelId, x.Node, x.Position, x.PartId, x.Seq }).IsUnique().HasDatabaseName("UX_CrmCatalogUsages_Model_Node_Position_Part_Seq");
            e.HasIndex(x => x.PartId).HasDatabaseName("IX_CrmCatalogUsages_PartId");
            e.HasOne(x => x.CatalogModel).WithMany().HasForeignKey(x => x.ModelId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_CrmCatalogUsages_Models_ModelId");
            e.HasOne(x => x.Part).WithMany().HasForeignKey(x => x.PartId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_CrmCatalogUsages_Parts_PartId");
        });

        b.Entity<CrmReceipt>(e =>
        {
            // Сумма больше нуля; возврат денег клиенту — меньше нуля и только со ссылкой на исходную оплату.
            e.ToTable("Receipts", Schema, t => t.HasCheckConstraint("CK_CrmReceipts_Amount", "\"Amount\" > 0 OR (\"Amount\" < 0 AND \"RefundOfId\" IS NOT NULL)"));
            e.HasKey(x => x.Id).HasName("PK_CrmReceipts");
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.DocumentNumber).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.CancelReason).HasMaxLength(1000);
            e.HasIndex(x => new { x.ClientId, x.Date }).HasDatabaseName("IX_CrmReceipts_ClientId_Date");
            e.HasIndex(x => x.Date).HasDatabaseName("IX_CrmReceipts_Date");
            e.HasIndex(x => x.ClientKey).IsUnique().HasFilter("\"ClientKey\" IS NOT NULL").HasDatabaseName("UX_CrmReceipts_ClientKey");
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmReceipts_Clients_ClientId");
            e.HasOne(x => x.Direction).WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmReceipts_Dictionary_DirectionId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmReceipts_Users_CreatedById");
            e.HasOne(x => x.CancelledBy).WithMany().HasForeignKey(x => x.CancelledById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmReceipts_Users_CancelledById");
            e.HasIndex(x => x.RefundOfId).HasFilter("\"RefundOfId\" IS NOT NULL").HasDatabaseName("IX_CrmReceipts_RefundOfId");
            e.HasOne<CrmReceipt>().WithMany().HasForeignKey(x => x.RefundOfId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmReceipts_Receipts_RefundOfId");
            // Отменённые оплаты не участвуют в расчётах; видны только в истории.
            e.HasQueryFilter(x => x.CancelledAt == null);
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

        b.HasSequence<int>("ServiceTicketNumbers", Schema);
        b.Entity<CrmServiceTicket>(e =>
        {
            e.ToTable("ServiceTickets", Schema, t => t.HasCheckConstraint("CK_CrmServiceTickets_RepairPrice", "\"RepairPrice\" IS NULL OR \"RepairPrice\" >= 0"));
            e.HasKey(x => x.Id).HasName("PK_CrmServiceTickets");
            e.Property(x => x.Number).HasDefaultValueSql("nextval('crm.\"ServiceTicketNumbers\"')");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.Contact).HasMaxLength(300);
            e.Property(x => x.Resolution).HasMaxLength(4000);
            e.Property(x => x.ContactPhone).HasMaxLength(50);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.Diagnosis).HasMaxLength(4000);
            e.Property(x => x.RequiredWork).HasMaxLength(4000);
            e.Property(x => x.RepairPrice).HasPrecision(18, 2);
            e.Property(x => x.CancelMoney).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.DiagnosedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_CrmServiceTickets_Users_DiagnosedById");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.RepairedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_CrmServiceTickets_Users_RepairedById");
            e.HasIndex(x => x.Number).IsUnique().HasDatabaseName("UX_CrmServiceTickets_Number");
            e.HasIndex(x => new { x.Status, x.DueDate }).HasDatabaseName("IX_CrmServiceTickets_Status_DueDate");
            e.HasIndex(x => x.ClientId).HasDatabaseName("IX_CrmServiceTickets_ClientId");
            e.HasIndex(x => x.EquipmentId).HasDatabaseName("IX_CrmServiceTickets_EquipmentId");
            e.HasIndex(x => x.EngineerId).HasDatabaseName("IX_CrmServiceTickets_EngineerId");
            e.HasIndex(x => x.ClosedOn).HasDatabaseName("IX_CrmServiceTickets_ClosedOn");
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmServiceTickets_Clients_ClientId");
            e.HasOne(x => x.Equipment).WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmServiceTickets_Equipment_EquipmentId");
            e.HasOne(x => x.Deal).WithMany().HasForeignKey(x => x.DealId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmServiceTickets_Deals_DealId");
            e.HasOne(x => x.Engineer).WithMany().HasForeignKey(x => x.EngineerId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmServiceTickets_Users_EngineerId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmServiceTickets_Users_CreatedById");
            e.HasMany(x => x.Visits).WithOne(x => x.Ticket).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmServiceVisits_ServiceTickets_TicketId");
            e.HasMany(x => x.Parts).WithOne(x => x.Ticket).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmServiceParts_ServiceTickets_TicketId");
        });

        b.Entity<CrmServiceVisit>(e =>
        {
            e.ToTable("ServiceVisits", Schema, t =>
            {
                t.HasCheckConstraint("CK_CrmServiceVisits_Hours", "\"Hours\" BETWEEN 0 AND 500");
                t.HasCheckConstraint("CK_CrmServiceVisits_Amounts", "\"LaborAmount\" >= 0 AND \"Expenses\" >= 0");
                t.HasCheckConstraint("CK_CrmServiceVisits_Fees", "\"VisitFee\" >= 0 AND \"DiagnosticsFee\" >= 0");
            });
            e.HasKey(x => x.Id).HasName("PK_CrmServiceVisits");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).HasDefaultValue(CrmServiceVisitStatus.Done);
            e.Property(x => x.Hours).HasPrecision(8, 2);
            e.Property(x => x.LaborAmount).HasPrecision(18, 2);
            e.Property(x => x.Expenses).HasPrecision(18, 2);
            e.Property(x => x.VisitFee).HasPrecision(18, 2);
            e.Property(x => x.DiagnosticsFee).HasPrecision(18, 2);
            e.Property(x => x.Summary).HasMaxLength(4000);
            e.HasIndex(x => x.TicketId).HasDatabaseName("IX_CrmServiceVisits_TicketId");
            e.HasIndex(x => new { x.Date, x.EngineerId }).HasDatabaseName("IX_CrmServiceVisits_Date_EngineerId");
            e.HasOne(x => x.Engineer).WithMany().HasForeignKey(x => x.EngineerId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmServiceVisits_Users_EngineerId");
        });

        b.Entity<CrmServicePart>(e =>
        {
            e.ToTable("ServiceParts", Schema, t =>
            {
                t.HasCheckConstraint("CK_CrmServiceParts_Amounts", "\"Quantity\" > 0 AND \"Amount\" >= 0 AND (\"Price\" IS NULL OR \"Price\" >= 0)");
                t.HasCheckConstraint("CK_CrmServiceParts_Issued", "\"ReturnedQty\" >= 0 AND \"ReturnedQty\" <= \"IssuedQty\" AND \"IssuedQty\" <= \"Quantity\"");
                t.HasCheckConstraint("CK_CrmServiceParts_UnitCost", "\"UnitCost\" IS NULL OR \"UnitCost\" >= 0");
            });
            e.HasKey(x => x.Id).HasName("PK_CrmServiceParts");
            e.Property(x => x.ItemSourceId).HasMaxLength(128);
            e.Property(x => x.Article).HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(300);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Price).HasPrecision(18, 2);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.UnitCost).HasPrecision(18, 2);
            e.Property(x => x.CostSource).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.IssuedQty).HasPrecision(18, 3);
            e.Property(x => x.ReturnedQty).HasPrecision(18, 3);
            e.HasIndex(x => x.TicketId).HasDatabaseName("IX_CrmServiceParts_TicketId");
            e.HasIndex(x => x.ItemId).HasDatabaseName("IX_CrmServiceParts_ItemId");
            e.HasIndex(x => x.RequestItemId).IsUnique().HasFilter("\"RequestItemId\" IS NOT NULL").HasDatabaseName("UX_CrmServiceParts_RequestItemId");
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmServiceParts_Items_ItemId");
            e.HasOne<OneBase.Domain.Procurement.ProcurementRequestItem>().WithMany().HasForeignKey(x => x.RequestItemId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_CrmServiceParts_RequestItems_RequestItemId");
        });

        b.Entity<CrmServiceEvent>(e =>
        {
            e.ToTable("ServiceEvents", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmServiceEvents");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Text).HasMaxLength(1000);
            e.Property(x => x.RefType).HasMaxLength(16);
            e.HasIndex(x => new { x.TicketId, x.CreatedAt }).HasDatabaseName("IX_CrmServiceEvents_TicketId_CreatedAt");
            e.HasOne<CrmServiceTicket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_CrmServiceEvents_ServiceTickets_TicketId");
            e.HasOne(x => x.Actor).WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmServiceEvents_Users_ActorId");
        });

        b.Entity<CrmServicePayment>(e =>
        {
            e.ToTable("ServicePayments", Schema, t =>
            {
                // Оплата — больше нуля; возврат — меньше нуля и со ссылкой на оплату. Проведённая — с оплатой клиента в журнале.
                t.HasCheckConstraint("CK_CrmServicePayments_Amount", "(\"Amount\" > 0 AND \"RefundOfId\" IS NULL) OR (\"Amount\" < 0 AND \"RefundOfId\" IS NOT NULL)");
                t.HasCheckConstraint("CK_CrmServicePayments_Posted", "\"Status\" <> 'Posted' OR \"ReceiptId\" IS NOT NULL");
            });
            e.HasKey(x => x.Id).HasName("PK_CrmServicePayments");
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.InvoiceNumber).HasMaxLength(100);
            e.Property(x => x.DocumentNumber).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.CancelReason).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => x.TicketId).HasDatabaseName("IX_CrmServicePayments_TicketId");
            e.HasIndex(x => new { x.Status, x.Date }).HasDatabaseName("IX_CrmServicePayments_Status_Date");
            e.HasIndex(x => x.ReceiptId).IsUnique().HasFilter("\"ReceiptId\" IS NOT NULL").HasDatabaseName("UX_CrmServicePayments_ReceiptId");
            e.HasIndex(x => x.RefundOfId).HasFilter("\"RefundOfId\" IS NOT NULL").HasDatabaseName("IX_CrmServicePayments_RefundOfId");
            e.HasIndex(x => new { x.CreatedById, x.ClientKey }).IsUnique().HasFilter("\"ClientKey\" IS NOT NULL").HasDatabaseName("UX_CrmServicePayments_CreatedById_ClientKey");
            e.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmServicePayments_ServiceTickets_TicketId");
            e.HasOne<CrmClient>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmServicePayments_Clients_ClientId");
            e.HasOne<CrmQuote>().WithMany().HasForeignKey(x => x.QuoteId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmServicePayments_Quotes_QuoteId");
            e.HasOne<CrmReceipt>().WithMany().HasForeignKey(x => x.ReceiptId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_CrmServicePayments_Receipts_ReceiptId");
            e.HasOne<CrmServicePayment>().WithMany().HasForeignKey(x => x.RefundOfId).OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_CrmServicePayments_ServicePayments_RefundOfId");
            e.HasOne(x => x.ReceivedBy).WithMany().HasForeignKey(x => x.ReceivedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmServicePayments_Users_ReceivedById");
            e.HasOne(x => x.PostedBy).WithMany().HasForeignKey(x => x.PostedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmServicePayments_Users_PostedById");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmServicePayments_Users_CreatedById");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.CancelledById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_CrmServicePayments_Users_CancelledById");
        });

        // ---------- ВЭД и партии ----------
        b.Entity<CrmShipment>(e =>
        {
            e.ToTable("Shipments", Schema, t => t.HasCheckConstraint("CK_CrmShipments_InvoiceAmount", "\"InvoiceAmount\" IS NULL OR \"InvoiceAmount\" >= 0"));
            e.HasKey(x => x.Id).HasName("PK_CrmShipments");
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.InvoiceNumber).HasMaxLength(100);
            e.Property(x => x.InvoiceAmount).HasPrecision(18, 2);
            e.Property(x => x.InvoiceCurrency).HasMaxLength(3);
            e.Property(x => x.Incoterms).HasMaxLength(16);
            e.Property(x => x.Carrier).HasMaxLength(200);
            e.Property(x => x.TrackingNumber).HasMaxLength(100);
            e.Property(x => x.CustomsDeclaration).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(4000);
            e.HasIndex(x => x.DealId).HasDatabaseName("IX_CrmShipments_DealId");
            e.HasIndex(x => new { x.Cancelled, x.DeliveredOn }).HasDatabaseName("IX_CrmShipments_Cancelled_DeliveredOn");
            e.HasOne(x => x.Deal).WithMany().HasForeignKey(x => x.DealId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmShipments_Deals_DealId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmShipments_Users_CreatedById");
            e.HasMany(x => x.Costs).WithOne(x => x.Shipment).HasForeignKey(x => x.ShipmentId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_CrmShipmentCosts_Shipments_ShipmentId");
        });

        b.Entity<CrmShipmentCost>(e =>
        {
            e.ToTable("ShipmentCosts", Schema, t => t.HasCheckConstraint("CK_CrmShipmentCosts_Amount", "\"Amount\" > 0"));
            e.HasKey(x => x.Id).HasName("PK_CrmShipmentCosts");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => x.ShipmentId).HasDatabaseName("IX_CrmShipmentCosts_ShipmentId");
        });

        b.HasSequence<int>("LotNumbers", Schema);
        b.Entity<CrmLot>(e =>
        {
            e.ToTable("Lots", Schema, t =>
            {
                t.HasCheckConstraint("CK_CrmLots_PricePerKg", "\"PricePerKg\" > 0");
                t.HasCheckConstraint("CK_CrmLots_ContractKg", "\"ContractKg\" > 0");
                t.HasCheckConstraint("CK_CrmLots_ExchangeRate", "\"ExchangeRate\" IS NULL OR \"ExchangeRate\" > 0");
            });
            e.HasKey(x => x.Id).HasName("PK_CrmLots");
            e.Property(x => x.Number).HasDefaultValueSql("nextval('crm.\"LotNumbers\"')");
            e.HasIndex(x => x.Number).IsUnique().HasDatabaseName("UX_CrmLots_Number");
            e.Property(x => x.Product).HasMaxLength(200);
            e.Property(x => x.Supplier).HasMaxLength(200);
            e.Property(x => x.Country).HasMaxLength(100);
            e.Property(x => x.ContractNumber).HasMaxLength(100);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.PricePerKg).HasPrecision(18, 4);
            e.Property(x => x.ExchangeRate).HasPrecision(18, 4);
            e.Property(x => x.ContractKg).HasPrecision(18, 3);
            e.Property(x => x.Notes).HasMaxLength(4000);
            e.HasIndex(x => new { x.Closed, x.OrderedOn }).HasDatabaseName("IX_CrmLots_Closed_OrderedOn");
            e.HasOne(x => x.Direction).WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmLots_Dictionary_DirectionId");
            e.HasOne(x => x.Manager).WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmLots_Users_ManagerId");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmLots_Users_CreatedById");
            e.HasMany(x => x.Trucks).WithOne(x => x.Lot).HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmLotTrucks_Lots_LotId");
        });

        b.Entity<CrmLotTruck>(e =>
        {
            e.ToTable("LotTrucks", Schema, t => t.HasCheckConstraint("CK_CrmLotTrucks_Amounts", "\"Kg\" > 0 AND \"Freight\" >= 0 AND \"Customs\" >= 0 AND \"OtherCosts\" >= 0"));
            e.HasKey(x => x.Id).HasName("PK_CrmLotTrucks");
            e.Property(x => x.Plate).HasMaxLength(32);
            e.Property(x => x.Kg).HasPrecision(18, 3);
            e.Property(x => x.Freight).HasPrecision(18, 2);
            e.Property(x => x.Customs).HasPrecision(18, 2);
            e.Property(x => x.OtherCosts).HasPrecision(18, 2);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => x.LotId).HasDatabaseName("IX_CrmLotTrucks_LotId");
        });
    }
}
