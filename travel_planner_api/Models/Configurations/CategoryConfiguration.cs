using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TravelPlannerAPI.Models.Configurations
{
    public class CategoryConfiguration : IEntityTypeConfiguration<Category>
    {
        public void Configure(EntityTypeBuilder<Category> builder)
        {
            builder.HasKey(e => e.Id).HasName("PK__Categories");
            builder.Property(e => e.Name).HasMaxLength(100).IsRequired();

            builder.HasData(
            new Category { Id = 1, Name = "Nhà hàng" },
            new Category { Id = 2, Name = "Quán cà phê" },
            new Category { Id = 3, Name = "Khách sạn" },
            new Category { Id = 4, Name = "Địa điểm tham quan" },
            new Category { Id = 5, Name = "Khu mua sắm" },
            new Category { Id = 6, Name = "Chợ truyền thống" }
            );
                }
    }
}
