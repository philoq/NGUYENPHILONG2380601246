using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations
{
    public class ItineraryConfiguration : IEntityTypeConfiguration<Itinerary>
    {
        public void Configure(EntityTypeBuilder<Itinerary> builder)
        {
            builder.HasKey(e => e.ItineraryId).HasName("PK__Itinerar__361216C6610E99EC");

            builder.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnType("datetime");
            builder.Property(e => e.IsPublic).HasDefaultValue(false);
            builder.Property(e => e.Title).HasMaxLength(255);
            // Compare the original balance on UPDATE so concurrent additions cannot overwrite one another.
            builder.Property(e => e.TotalFund).IsConcurrencyToken();
            builder.Property(e => e.AiPlanningInputJson).HasColumnType("nvarchar(max)");

            builder.HasOne(d => d.OriginalItinerary).WithMany(p => p.InverseOriginalItinerary)
                .HasForeignKey(d => d.OriginalItineraryId)
                .HasConstraintName("FK__Itinerari__Origi__5DCAEF64");

            builder.HasOne(d => d.Owner).WithMany(p => p.Itineraries)
                .HasForeignKey(d => d.OwnerId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__Itinerari__Owner__5BE2A6F2");
                }
    }
}
