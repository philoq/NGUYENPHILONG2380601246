using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations
{
    public class AccommodationBookingConfiguration : IEntityTypeConfiguration<AccommodationBooking>
    {
        public void Configure(EntityTypeBuilder<AccommodationBooking> builder)
        {
            builder.HasKey(e => e.BookingId);
            builder.Property(e => e.CheckInDate).HasColumnType("datetime");
            builder.Property(e => e.CheckOutDate).HasColumnType("datetime");
            builder.Property(e => e.TotalPrice).HasColumnType("decimal(18, 2)");
            builder.Property(e => e.Status).HasMaxLength(50);
            builder.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnType("datetime");

            builder.HasOne<Itinerary>().WithMany().HasForeignKey(b => b.ItineraryId).OnDelete(DeleteBehavior.SetNull);

            builder.HasOne(d => d.Property)
                .WithMany(p => p.AccommodationBookings)
                .HasForeignKey(d => d.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(d => d.User)
                .WithMany(p => p.AccommodationBookings)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.NoAction);
                }
    }
}
