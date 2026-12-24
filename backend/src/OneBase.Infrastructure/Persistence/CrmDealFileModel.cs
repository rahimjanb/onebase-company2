using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Crm;

namespace OneBase.Infrastructure.Persistence;

/// <summary>Схема crm: файлы договора сделки (crm.DealFiles). Остальные таблицы CRM — в <see cref="CrmModel"/>.</summary>
internal static class CrmDealFileModel
{
    public static void Configure(ModelBuilder b) =>
        b.Entity<CrmDealFile>(e =>
        {
            e.ToTable("DealFiles", "crm");
            e.HasKey(x => x.Id).HasName("PK_CrmDealFiles");
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(200);
            e.Property(x => x.ObjectKey).HasMaxLength(300);
            e.HasIndex(x => x.DealId).HasDatabaseName("IX_CrmDealFiles_DealId");
            e.HasIndex(x => x.UploadedById).HasDatabaseName("IX_CrmDealFiles_UploadedById");
            e.HasOne(x => x.Deal).WithMany().HasForeignKey(x => x.DealId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CrmDealFiles_Deals_DealId");
            e.HasOne(x => x.UploadedBy).WithMany().HasForeignKey(x => x.UploadedById).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_CrmDealFiles_Users_UploadedById");
        });
}
