using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace TravelPlannerAPI.Models.Configurations;
public sealed class PlanSnapshotConfiguration:IEntityTypeConfiguration<PlanSnapshot>
{
    public void Configure(EntityTypeBuilder<PlanSnapshot> b)
    {
        b.ToTable("PlanSnapshots",t=>t.HasTrigger("TR_PlanSnapshots_Immutable"));b.HasKey(s=>s.Id);
        b.Property(s=>s.Id).ValueGeneratedNever();b.Property(s=>s.Stage).HasMaxLength(24);
        b.Property(s=>s.PayloadHash).HasMaxLength(64);b.Property(s=>s.PayloadJson).HasColumnType("nvarchar(max)");
        b.HasIndex(s=>new{s.ItineraryId,s.CapturedAt});
        b.HasOne<Itinerary>().WithMany().HasForeignKey(s=>s.ItineraryId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_PlanSnapshots_Itineraries");
    }
}
