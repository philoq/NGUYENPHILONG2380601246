using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations;
public sealed class AiSaveOperationConfiguration : IEntityTypeConfiguration<AiSaveOperation>
{
    public void Configure(EntityTypeBuilder<AiSaveOperation> b)
    {
        b.ToTable("AiSaveOperations");
        b.HasKey(o => new { o.UserId, o.RequestId });
        b.Property(o => o.RequestId).ValueGeneratedNever();
        b.Property(o => o.RequestHash).HasMaxLength(64).IsRequired();
        b.HasIndex(o => o.ItineraryId);
        b.HasOne<Itinerary>().WithMany().HasForeignKey(o => o.ItineraryId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<User>().WithMany().HasForeignKey(o => o.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
