using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations
{
    public class PropertyConfiguration : IEntityTypeConfiguration<Property>
    {
        public void Configure(EntityTypeBuilder<Property> builder)
        {
            builder.HasKey(e => e.PropertyId);
            builder.Property(e => e.Name).HasMaxLength(255).IsRequired();
            builder.Property(e => e.Address).HasMaxLength(500).IsRequired();
            builder.Property(e => e.PricePerNight).HasColumnType("decimal(18, 2)");
            builder.Property(e => e.Latitude).HasColumnType("decimal(10, 8)");
            builder.Property(e => e.Longitude).HasColumnType("decimal(11, 8)");
            builder.Property(e => e.PropertyType).HasMaxLength(100).HasDefaultValue("Khác");
            builder.Property(e => e.MaxGuests).HasDefaultValue(1);
            builder.Property(e => e.Bedrooms).HasDefaultValue(1);
            builder.Property(e => e.Beds).HasDefaultValue(1);
            builder.Property(e => e.Bathrooms).HasDefaultValue(1);
            builder.Property(e => e.Area).HasDefaultValue(0);
            builder.Property(e => e.CheckInTime).HasMaxLength(50).HasDefaultValue("14:00");
            builder.Property(e => e.CheckOutTime).HasMaxLength(50).HasDefaultValue("12:00");
            builder.Property(e => e.IsActive).HasDefaultValue(true);
            builder.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnType("datetime");

            builder.HasOne(d => d.Host)
                .WithMany(p => p.Properties)
                .HasForeignKey(d => d.HostId)
                .OnDelete(DeleteBehavior.Cascade);
                }
    }
}
