using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations
{
    public class UserConfiguration : IEntityTypeConfiguration<User>
    {
        public void Configure(EntityTypeBuilder<User> builder)
        {
            builder.HasKey(e => e.UserId).HasName("PK__Users__1788CC4C1D4F50BC");

            builder.HasIndex(e => e.Username, "UQ__Users__536C85E4949BD20E").IsUnique();

            builder.HasIndex(e => e.Email, "UQ__Users__A9D10534C9965D6B").IsUnique();

            builder.Property(e => e.AvatarUrl)
                .HasMaxLength(500)
                .IsUnicode(false);
            builder.Property(e => e.Bio).HasMaxLength(500);
            builder.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnType("datetime");
            builder.Property(e => e.Email)
                .HasMaxLength(100)
                .IsUnicode(false);
            builder.Property(e => e.FullName).HasMaxLength(100);
            builder.Property(e => e.PasswordHash)
                .HasMaxLength(255)
                .IsUnicode(false);
            builder.Property(e => e.Username)
                .HasMaxLength(50)
                .IsUnicode(false);
                }
    }
}
