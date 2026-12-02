using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations
{
    public class ExpenseSplitConfiguration : IEntityTypeConfiguration<ExpenseSplit>
    {
        public void Configure(EntityTypeBuilder<ExpenseSplit> builder)
        {
            builder.HasKey(e => e.SplitId).HasName("PK__ExpenseS__06CEF2B3A08DB4B2");

            builder.Property(e => e.Amount).HasColumnType("decimal(18, 2)");

            builder.HasOne(d => d.Expense).WithMany(p => p.ExpenseSplits)
                .HasForeignKey(d => d.ExpenseId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__ExpenseSp__Expen__01142BA1");

            builder.HasOne(d => d.OwedByUser).WithMany(p => p.ExpenseSplits)
                .HasForeignKey(d => d.OwedByUserId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__ExpenseSp__OwedB__02084FDA");
                }
    }
}
