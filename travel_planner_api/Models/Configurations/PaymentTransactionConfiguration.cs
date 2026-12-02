using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations
{
    public class PaymentTransactionConfiguration : IEntityTypeConfiguration<PaymentTransaction>
    {
        public void Configure(EntityTypeBuilder<PaymentTransaction> builder)
        {
            builder.HasKey(e => e.TransactionId);
            builder.Property(e => e.Provider).HasMaxLength(50).IsRequired();
            builder.Property(e => e.TransactionReference).HasMaxLength(255).IsRequired();
            builder.Property(e => e.Amount).HasColumnType("decimal(18, 2)");
            builder.Property(e => e.Status).HasMaxLength(50);
            builder.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnType("datetime");

            builder.HasOne(d => d.Booking)
                .WithMany(p => p.PaymentTransactions)
                .HasForeignKey(d => d.BookingId)
                .OnDelete(DeleteBehavior.Cascade);
                }
    }
}
