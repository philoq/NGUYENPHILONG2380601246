using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations
{
    public class LocationReviewConfiguration : IEntityTypeConfiguration<LocationReview>
    {
        public void Configure(EntityTypeBuilder<LocationReview> builder)
        {
            builder.HasKey(e => e.ReviewId).HasName("PK__Location__74BC79CED4B0F971");

            builder.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnType("datetime");

            builder.HasOne(d => d.Location).WithMany(p => p.LocationReviews)
                .HasForeignKey(d => d.LocationId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__LocationR__Locat__5629CD9C");

            builder.HasOne(d => d.User).WithMany(p => p.LocationReviews)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__LocationR__UserI__571DF1D5");
                }
    }
}
