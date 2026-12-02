using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations;

public class LocationCatalogConfiguration : IEntityTypeConfiguration<LocationCatalogEntry>
{
    public void Configure(EntityTypeBuilder<LocationCatalogEntry> b)
    {
        b.ToTable("LocationCatalogEntries"); b.HasKey(e => e.Id);
        b.HasIndex(e => e.LocationId).IsUnique();
        b.HasIndex(e => e.SeedKey).IsUnique().HasFilter("[SeedKey] IS NOT NULL");
        b.HasIndex(e => new { e.CityKey, e.Status, e.IsActive });
        b.HasIndex(e => e.NormalizedName);
        b.Property(e => e.SeedKey).HasMaxLength(100);
        b.Property(e => e.City).HasMaxLength(100); b.Property(e => e.CityKey).HasMaxLength(100);
        b.Property(e => e.Kind).HasMaxLength(30); b.Property(e => e.Area).HasMaxLength(200);
        b.Property(e => e.HouseNumber).HasMaxLength(40); b.Property(e => e.Street).HasMaxLength(200);
        b.Property(e => e.SearchText).HasMaxLength(4000); b.Property(e => e.NormalizedName).HasMaxLength(255);
        b.Property(e => e.Status).HasMaxLength(20); b.Property(e => e.CoordinateStatus).HasMaxLength(20);
        b.Property(e => e.SourceUrl).HasMaxLength(1000); b.Property(e => e.VerificationScope).HasMaxLength(40);
        b.Property(e => e.AccessSourceUrl).HasMaxLength(1000); b.Property(e => e.AccessVehicle).HasMaxLength(20);
        b.Property(e => e.Revision).HasMaxLength(32).IsConcurrencyToken();
        b.HasOne(e => e.Location).WithMany().HasForeignKey(e => e.LocationId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LocationCatalogAliasConfiguration : IEntityTypeConfiguration<LocationCatalogAlias>
{
    public void Configure(EntityTypeBuilder<LocationCatalogAlias> b)
    {
        b.ToTable("LocationCatalogAliases"); b.HasKey(e => e.Id);
        b.Property(e => e.Name).HasMaxLength(255); b.Property(e => e.NormalizedName).HasMaxLength(255);
        b.HasIndex(e => new { e.EntryId, e.NormalizedName }).IsUnique();
        b.HasOne(e => e.Entry).WithMany(e => e.Aliases).HasForeignKey(e => e.EntryId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class LocationCatalogProposalConfiguration : IEntityTypeConfiguration<LocationCatalogProposal>
{
    public void Configure(EntityTypeBuilder<LocationCatalogProposal> b)
    {
        b.ToTable("LocationCatalogProposals"); b.HasKey(e => e.Id);
        b.Property(e => e.Status).HasMaxLength(20); b.Property(e => e.ReviewNote).HasMaxLength(1000);
        b.HasIndex(e => new { e.Status, e.CreatedAt });
    }
}

public class LocationCatalogAuditConfiguration : IEntityTypeConfiguration<LocationCatalogAudit>
{
    public void Configure(EntityTypeBuilder<LocationCatalogAudit> b)
    {
        b.ToTable("LocationCatalogAudits"); b.HasKey(e => e.Id);
        b.Property(e => e.Action).HasMaxLength(40); b.HasIndex(e => new { e.EntryId, e.CreatedAt });
    }
}
