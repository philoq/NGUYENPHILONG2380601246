using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations
{
    public class ItineraryMemberConfiguration : IEntityTypeConfiguration<ItineraryMember>
    {
        public void Configure(EntityTypeBuilder<ItineraryMember> builder)
        {
            builder.HasKey(e => new { e.ItineraryId, e.UserId }).HasName("PK__Itinerar__E76A9A02353262FE");

            builder.Property(e => e.JoinedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnType("datetime");
            builder.Property(e => e.Role)
                .HasMaxLength(50)
                .IsUnicode(false)
                .HasDefaultValue("Viewer");

            builder.HasOne(d => d.Itinerary).WithMany(p => p.ItineraryMembers)
                .HasForeignKey(d => d.ItineraryId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__Itinerary__Itine__619B8048");

            builder.HasOne(d => d.User).WithMany(p => p.ItineraryMembers)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__Itinerary__UserI__628FA481");
                }
    }
}
