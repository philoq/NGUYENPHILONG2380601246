using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgPriceTerms> PriceTerms => Set<KgPriceTerms>();
    public DbSet<KgPriceComponent> PriceComponents => Set<KgPriceComponent>();
    private static void ConfigurePricing(ModelBuilder m)
    {
        m.Entity<KgPriceTerms>(b=> {
            b.ToTable("KgPriceTerms",t=> {
                t.UseSqlOutputClause(false);
                t.HasCheckConstraint("CK_KgPriceTerms_State","[EligibilityState] IN ('unknown','unrestricted','rules') AND [ComponentsState] IN ('unknown','complete') AND [FeesState] IN ('unknown','complete') AND [QuantityBasis] IN ('unknown','person','group','room_night','vehicle','trip') AND ([Capacity] IS NULL OR [Capacity] BETWEEN 1 AND 10000) AND [ComponentCount] BETWEEN 0 AND 100 AND (([EligibilityState]='rules' AND [EligibilityCount] BETWEEN 1 AND 100) OR ([EligibilityState]<>'rules' AND [EligibilityCount]=0))");
                t.HasCheckConstraint("CK_KgPriceTerms_Time","LEN([Timezone])>0 AND ([UseFrom] IS NULL OR [UseFrom]>'0001-01-01') AND ([UseUntil] IS NULL OR [UseUntil]>'0001-01-01') AND ([UseFrom] IS NULL OR [UseUntil] IS NULL OR [UseUntil]>[UseFrom]) AND ([BookingFrom] IS NULL OR [BookingFrom]>'0001-01-01') AND ([BookingUntil] IS NULL OR [BookingUntil]>'0001-01-01') AND ([BookingFrom] IS NULL OR [BookingUntil] IS NULL OR [BookingUntil]>[BookingFrom])");
                t.HasCheckConstraint("CK_KgPriceTerms_Keys","LEN([ItemKey])>0 AND [ItemKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^-a-z0-9_:.]%' AND LEN([ServiceScope])>0 AND [ServiceScope] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^-a-z0-9_:.]%' AND ([AlternativeKey] IS NULL OR LEN([AlternativeKey])>0 AND [AlternativeKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^-a-z0-9_:.]%')");
            });
            b.HasKey(x=>x.EntityId);
            b.HasOne<KgPriceOffer>().WithOne().HasForeignKey<KgPriceTerms>(x=>x.EntityId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgEntity>().WithMany().HasForeignKey(x=>x.ScopeEntityId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x=>x.ItemKey).HasMaxLength(100); b.Property(x=>x.ServiceScope).HasMaxLength(100); b.Property(x=>x.AlternativeKey).HasMaxLength(100);
            b.Property(x=>x.Timezone).HasMaxLength(100); b.Property(x=>x.EligibilityState).HasMaxLength(20);
            b.Property(x=>x.ComponentsState).HasMaxLength(20); b.Property(x=>x.FeesState).HasMaxLength(20); b.Property(x=>x.QuantityBasis).HasMaxLength(20);
            b.HasIndex(x=>new{x.ScopeEntityId,x.ItemKey});
        });
        m.Entity<KgPriceComponent>(b=> {
            b.ToTable("KgPriceComponents",t=> {
                t.UseSqlOutputClause(false);
                t.HasCheckConstraint("CK_KgPriceComponents_Value","LEN([ComponentKey])>0 AND [ComponentKey] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^-a-z0-9_:.]%' AND [Role] IN ('included','excluded','required_extra') AND [Quantity] BETWEEN 1 AND 10000");
            });
            b.HasKey(x=>x.Id); b.Property(x=>x.ComponentKey).HasMaxLength(100); b.Property(x=>x.Role).HasMaxLength(20);
            b.HasOne<KgPriceTerms>().WithMany().HasForeignKey(x=>x.PriceEntityId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x=>new{x.PriceEntityId,x.ComponentKey}).IsUnique();
        });
    }
    private void ValidatePricingAggregate(List<EntityEntry> added)
    {
        var values=added.Select(e=>e.Entity).ToArray();
        var terms=values.OfType<KgPriceTerms>().ToArray();
        var components=values.OfType<KgPriceComponent>().ToArray();
        var facts=values.OfType<KgAssertion>().ToArray();
        foreach(var price in values.OfType<KgPriceOffer>())
        {
            var entity=values.OfType<KgEntity>().SingleOrDefault(e=>e.Id==price.EntityId) ?? Entities.Find(price.EntityId);
            if(entity?.ContractVersion==KgPricingContract.Version && !terms.Any(t=>t.EntityId==price.EntityId))
                throw new ArgumentException("Giá 1.2 phải được tạo cùng điều khoản có kiểu.");
        }
        foreach(var t in terms)
        {
            KgPricingContract.Validate(t);
            var entity=values.OfType<KgEntity>().SingleOrDefault(e=>e.Id==t.EntityId);
            var price=values.OfType<KgPriceOffer>().SingleOrDefault(p=>p.EntityId==t.EntityId);
            var scope=values.OfType<KgEntity>().SingleOrDefault(e=>e.Id==t.ScopeEntityId) ?? Entities.Find(t.ScopeEntityId);
            if(entity?.ContractVersion!=KgPricingContract.Version || price==null || scope?.TypeCode is not ("Place" or "BusinessBranch"))
                throw new ArgumentException("Điều khoản cần giá 1.2 mới và danh tính nơi cung cấp hợp lệ.");
            var rows=components.Where(c=>c.PriceEntityId==t.EntityId).ToArray();
            t.ComponentCount=rows.Length;
            if(KgPricingContract.AtomicKey(t.ItemKey) && rows.Any(c=>c.Role=="included") ||
                t.ItemKey.StartsWith("package:",StringComparison.Ordinal) && t.ComponentsState=="complete" && !rows.Any(c=>c.Role=="included"))
                throw new ArgumentException("Dịch vụ nguyên tử không chứa gói; gói đầy đủ cần thành phần dịch vụ được bao gồm.");
            var rules=facts.Where(a=>a.SubjectId==t.EntityId && a.PredicateCode=="HAS_ELIGIBILITY" && a.RecordedTo==null).ToArray();
            t.EligibilityCount=rules.Length;
            if(rows.Length>100 || rows.Any(c=>c.ComponentKey==t.ItemKey) || rows.Select(c=>c.ComponentKey).Distinct(StringComparer.Ordinal).Count()!=rows.Length ||
                t.EligibilityCount>100 || (t.EligibilityState=="rules")!=(rules.Length>0) || rules.Select(r=>r.ObjectId).Distinct().Count()!=rules.Length)
                throw new ArgumentException("Thành phần tự chứa/trùng hoặc bộ điều kiện giá không đầy đủ.");
            var expected=price.ChargeUnit switch { "per_person"=>"person", "per_group"=>"group", "per_room_per_night"=>"room_night", "per_vehicle"=>"vehicle", "per_trip"=>"trip", _=>"unknown" };
            if(t.QuantityBasis!="unknown" && t.QuantityBasis!=expected) throw new ArgumentException("Cơ sở số lượng không khớp đơn vị thu.");
        }
        foreach(var c in components)
        {
            KgPricingContract.Validate(c);
            if(!terms.Any(t=>t.EntityId==c.PriceEntityId)) throw new ArgumentException("Bộ thành phần đã niêm phong; tạo giá mới thay vì thêm vào giá cũ.");
        }
        foreach(var fact in facts)
        {
            if(fact.PredicateCode=="PRICED_BY" && fact.ObjectId is {} id)
            {
                var t=terms.SingleOrDefault(t=>t.EntityId==id) ?? PriceTerms.Find(id);
                if(t!=null && t.ScopeEntityId!=fact.SubjectId) throw new ArgumentException("Giá không thuộc danh tính dịch vụ được liên kết.");
            }
            if(fact.PredicateCode=="HAS_ELIGIBILITY" && !terms.Any(t=>t.EntityId==fact.SubjectId) && PriceTerms.Find(fact.SubjectId)!=null)
                throw new ArgumentException("Thay bộ điều kiện phải tạo phiên bản giá mới.");
        }
    }
}

