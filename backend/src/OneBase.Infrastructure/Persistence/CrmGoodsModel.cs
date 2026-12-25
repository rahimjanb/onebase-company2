using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Crm;

namespace OneBase.Infrastructure.Persistence;

/// <summary>
/// Схема crm, «Товары» — планирование закупок: коробки и страховой запас в настройках товара, отметка «учтено в 1С» у пересчёта, заказы
/// поставщикам (crm.GoodsOrders), продажи из файла (crm.GoodsFileSales), отправленные уведомления «пора заказать» (crm.GoodsAlerts).
/// Остальное по товарам (настройки, пересчёт) — в <see cref="CrmModel"/>.
/// </summary>
internal static class CrmGoodsModel
{
    private const string Schema = "crm";

    public static void Configure(ModelBuilder b)
    {
        b.Entity<CrmGoodsItem>(e =>
        {
            e.ToTable("GoodsItems", Schema, t =>
            {
                t.HasCheckConstraint("CK_CrmGoodsItems_PackQty", "\"PackQty\" IS NULL OR \"PackQty\" > 0");
                t.HasCheckConstraint("CK_CrmGoodsItems_SafetyMonths", "\"SafetyMonths\" IS NULL OR \"SafetyMonths\" BETWEEN 0 AND 24");
            });
            e.Property(x => x.PackQty).HasPrecision(18, 3);
            e.Property(x => x.SafetyMonths).HasPrecision(5, 2);
        });

        b.Entity<CrmStockCount>(e =>
        {
            e.HasIndex(x => x.RecordedById).HasDatabaseName("IX_CrmStockCounts_RecordedById");
            e.HasOne(x => x.RecordedBy).WithMany().HasForeignKey(x => x.RecordedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_CrmStockCounts_Users_RecordedById");
        });

        b.Entity<CrmGoodsOrder>(e =>
        {
            e.ToTable("GoodsOrders", Schema, t => t.HasCheckConstraint("CK_CrmGoodsOrders_Quantity", "\"Quantity\" > 0"));
            e.HasKey(x => x.Id).HasName("PK_CrmGoodsOrders");
            e.Property(x => x.ItemSourceId).HasMaxLength(128);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Supplier).HasMaxLength(300);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.ItemSourceId, x.Status }).HasDatabaseName("IX_CrmGoodsOrders_ItemSourceId_Status");
            e.HasIndex(x => x.CreatedById).HasDatabaseName("IX_CrmGoodsOrders_CreatedById");
            e.HasIndex(x => x.ClosedById).HasDatabaseName("IX_CrmGoodsOrders_ClosedById");
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmGoodsOrders_Users_CreatedById");
            e.HasOne(x => x.ClosedBy).WithMany().HasForeignKey(x => x.ClosedById).OnDelete(DeleteBehavior.SetNull).HasConstraintName("FK_CrmGoodsOrders_Users_ClosedById");
        });

        b.Entity<CrmGoodsFileSale>(e =>
        {
            e.ToTable("GoodsFileSales", Schema);
            e.HasKey(x => x.Id).HasName("PK_CrmGoodsFileSales");
            e.Property(x => x.ItemSourceId).HasMaxLength(128);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Revenue).HasPrecision(18, 2);
            e.Property(x => x.Number).HasMaxLength(100);
            e.Property(x => x.Customer).HasMaxLength(300);
            e.HasIndex(x => x.Date).HasDatabaseName("IX_CrmGoodsFileSales_Date");
            e.HasIndex(x => new { x.ItemSourceId, x.Date }).HasDatabaseName("IX_CrmGoodsFileSales_ItemSourceId_Date");
            e.HasIndex(x => x.LoadedById).HasDatabaseName("IX_CrmGoodsFileSales_LoadedById");
            e.HasOne<OneBase.Domain.Identity.User>().WithMany().HasForeignKey(x => x.LoadedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_CrmGoodsFileSales_Users_LoadedById");
        });

        b.Entity<CrmGoodsAlert>(e =>
        {
            e.ToTable("GoodsAlerts", Schema);
            e.HasKey(x => x.ItemSourceId).HasName("PK_CrmGoodsAlerts");
            e.Property(x => x.ItemSourceId).HasMaxLength(128);
        });
    }
}
