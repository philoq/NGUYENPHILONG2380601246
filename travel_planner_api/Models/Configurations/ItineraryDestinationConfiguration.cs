using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations
{
    public class ItineraryDestinationConfiguration : IEntityTypeConfiguration<ItineraryDestination>
    {
        public void Configure(EntityTypeBuilder<ItineraryDestination> builder)
        {
            builder.HasKey(e => e.DestinationId).HasName("PK__Itinerar__DB5FE4CC1AF8C65D");
            builder.Property(e => e.ActivityType).HasMaxLength(32);
            builder.Property(e => e.OpeningHoursStatus).HasMaxLength(16);

            builder.HasOne(d => d.Day).WithMany(p => p.ItineraryDestinations)
                .HasForeignKey(d => d.DayId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__Itinerary__DayId__6A30C649");

            builder.HasOne(d => d.Location).WithMany(p => p.ItineraryDestinations)
                .HasForeignKey(d => d.LocationId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__Itinerary__Locat__6B24EA82");
                }
    }
}
