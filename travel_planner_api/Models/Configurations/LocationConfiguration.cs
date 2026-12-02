using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations
{
    public class LocationConfiguration : IEntityTypeConfiguration<Location>
    {
        public void Configure(EntityTypeBuilder<Location> builder)
        {
            builder.HasKey(e => e.LocationId).HasName("PK__Location__E7FEA497DC742360");

            builder.Property(e => e.Address).HasMaxLength(500);
            builder.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnType("datetime");
            builder.Property(e => e.Latitude).HasColumnType("decimal(10, 8)");
            builder.Property(e => e.Longitude).HasColumnType("decimal(11, 8)");
            builder.Property(e => e.Name).HasMaxLength(255);

            builder.HasMany(d => d.Categories)
                .WithMany(p => p.Locations)
                .UsingEntity<Dictionary<string, object>>(
                    "LocationCategories",
                    right => right.HasOne<Category>().WithMany().HasForeignKey("CategoryId").HasConstraintName("FK_LocationCategories_Categories"),
                    left => left.HasOne<Location>().WithMany().HasForeignKey("LocationId").HasConstraintName("FK_LocationCategories_Locations")
                );
                }
    }
}
