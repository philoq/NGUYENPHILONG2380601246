using Microsoft.EntityFrameworkCore;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgOpeningSchedule> OpeningSchedules => Set<KgOpeningSchedule>();
    public DbSet<KgScheduleException> ScheduleExceptions => Set<KgScheduleException>();
    public DbSet<KgOpeningWindow> OpeningWindows => Set<KgOpeningWindow>();
    public DbSet<KgAdmissionPolicy> AdmissionPolicies => Set<KgAdmissionPolicy>();
    public DbSet<KgPriceOffer> PriceOffers => Set<KgPriceOffer>();
    public DbSet<KgEligibilityRule> EligibilityRules => Set<KgEligibilityRule>();
    public DbSet<KgOperationalStatus> OperationalStatuses => Set<KgOperationalStatus>();
    public DbSet<KgTravelMode> TravelModes => Set<KgTravelMode>();
    public DbSet<KgRouteEstimate> RouteEstimates => Set<KgRouteEstimate>();

    private static void ConfigureOperations(ModelBuilder m)
    {
        Value<KgOpeningSchedule>(m, "KgOpeningSchedules");
        m.Entity<KgOpeningSchedule>(b => {
            b.Property(x => x.Timezone).HasMaxLength(100); b.Property(x => x.ServiceScope).HasMaxLength(80); b.Property(x => x.Pattern).HasMaxLength(20);
            b.ToTable("KgOpeningSchedules", t => t.HasCheckConstraint("CK_KgOpeningSchedules_Pattern", "[Pattern] IN ('unknown','weekly','always_open','closed') AND LEN([ServiceScope])>0 AND LEN([Timezone])>0 AND (([Pattern]='weekly' AND [WindowCount]>0 AND [WindowCount]<=100) OR ([Pattern]<>'weekly' AND [WindowCount]=0))"));
        });
        Value<KgScheduleException>(m, "KgScheduleExceptions");
        m.Entity<KgScheduleException>(b => {
            b.Property(x => x.ExceptionKind).HasMaxLength(20);
            b.ToTable("KgScheduleExceptions", t => t.HasCheckConstraint("CK_KgScheduleExceptions_Kind", "[ExceptionKind] IN ('closed','custom') AND [Priority] BETWEEN 0 AND 1000 AND [LocalDate]>'0001-01-01' AND (([ExceptionKind]='custom' AND [WindowCount]>0 AND [WindowCount]<=100) OR ([ExceptionKind]='closed' AND [WindowCount]=0))"));
        });
        m.Entity<KgOpeningWindow>(b => {
            b.ToTable("KgOpeningWindows", t => {
                t.UseSqlOutputClause(false);
                t.HasCheckConstraint("CK_KgOpeningWindows_Time", "([Weekday] IS NULL OR [Weekday] BETWEEN 0 AND 6) AND [StartMinute] BETWEEN 0 AND 1439 AND [EndMinute]>[StartMinute] AND [EndMinute]<=[StartMinute]+1440 AND ([LastAdmissionMinute] IS NULL OR ([LastAdmissionMinute]>=[StartMinute] AND [LastAdmissionMinute]<[EndMinute]))");
            });
            b.HasKey(x => x.Id); b.HasIndex(x => new { x.OwnerEntityId, x.Weekday, x.StartMinute }).IsUnique();
            b.HasOne<KgEntity>().WithMany().HasForeignKey(x => x.OwnerEntityId).OnDelete(DeleteBehavior.Restrict);
        });
        Value<KgAdmissionPolicy>(m, "KgAdmissionPolicies");
        m.Entity<KgAdmissionPolicy>(b => {
            b.Property(x => x.ServiceScope).HasMaxLength(80); b.Property(x => x.VisitorAccess).HasMaxLength(20); b.Property(x => x.Conditions).HasMaxLength(1000);
            b.ToTable("KgAdmissionPolicies", t => t.HasCheckConstraint("CK_KgAdmissionPolicies_Access", "LEN([ServiceScope])>0 AND [VisitorAccess] IN ('unknown','allowed','restricted','not_allowed') AND ([VisitorAccess]<>'restricted' OR LEN([Conditions])>0 AND [Conditions] IS NOT NULL)"));
        });
        Value<KgPriceOffer>(m, "KgPriceOffers");
        m.Entity<KgPriceOffer>(b => {
            b.Property(x => x.Item).HasMaxLength(160); b.Property(x => x.CurrencyCode).HasMaxLength(3);
            b.Property(x => x.ChargeUnit).HasMaxLength(30); b.Property(x => x.PriceKind).HasMaxLength(20);
            b.Property(x => x.Amount).HasPrecision(18, 2); b.Property(x => x.UpperAmount).HasPrecision(18, 2);
            b.Property(x => x.ParticipantCategory).HasMaxLength(20); b.Property(x => x.Basis).HasMaxLength(20);
            b.Property(x => x.Tax).HasMaxLength(20); b.Property(x => x.Inclusions).HasMaxLength(1000); b.Property(x => x.BookingChannel).HasMaxLength(160);
            b.ToTable("KgPriceOffers", t => t.HasCheckConstraint("CK_KgPriceOffers_Units", "LEN([Item])>0 AND LEN([Inclusions])>0 AND [CurrencyCode] IN ('VND','USD','EUR') AND [ChargeUnit] IN ('per_person','per_group','per_room_per_night','per_vehicle','per_trip') AND [PriceKind] IN ('exact','range','from','estimate') AND [Amount]>=0 AND (([PriceKind]='range' AND [UpperAmount] IS NOT NULL AND [UpperAmount]>=[Amount]) OR ([PriceKind]<>'range' AND [UpperAmount] IS NULL)) AND [ParticipantCategory] IN ('unknown','all','adult','child') AND [Basis] IN ('listed','quote','planning_estimate') AND (([PriceKind]='estimate' AND [Basis]='planning_estimate') OR ([PriceKind]<>'estimate' AND [Basis]<>'planning_estimate')) AND [Tax] IN ('unknown','included','excluded')"));
        });
        Value<KgEligibilityRule>(m, "KgEligibilityRules");
        m.Entity<KgEligibilityRule>(b => {
            b.Property(x => x.RuleVersion).HasMaxLength(30);
            b.ToTable("KgEligibilityRules", t => t.HasCheckConstraint("CK_KgEligibilityRules_Bounds", "LEN([RuleVersion])>0 AND ([MinAge] IS NULL OR [MinAge] BETWEEN 0 AND 150) AND ([MaxAge] IS NULL OR [MaxAge] BETWEEN 0 AND 150) AND ([MinAge] IS NULL OR [MaxAge] IS NULL OR [MinAge]<=[MaxAge]) AND ([MinHeightCm] IS NULL OR [MinHeightCm] BETWEEN 0 AND 300) AND ([MaxHeightCm] IS NULL OR [MaxHeightCm] BETWEEN 0 AND 300) AND ([MinHeightCm] IS NULL OR [MaxHeightCm] IS NULL OR [MinHeightCm]<=[MaxHeightCm]) AND ([MinPeople] IS NULL OR [MinPeople] BETWEEN 1 AND 10000) AND ([MaxPeople] IS NULL OR [MaxPeople] BETWEEN 1 AND 10000) AND ([MinPeople] IS NULL OR [MaxPeople] IS NULL OR [MinPeople]<=[MaxPeople]) AND COALESCE([MinAge],[MaxAge],[MinHeightCm],[MaxHeightCm],[MinPeople],[MaxPeople]) IS NOT NULL"));
        });
        Value<KgOperationalStatus>(m, "KgOperationalStatuses");
        m.Entity<KgOperationalStatus>(b => {
            b.Property(x => x.Status).HasMaxLength(30);
            b.ToTable("KgOperationalStatuses", t => t.HasCheckConstraint("CK_KgOperationalStatuses_State", "[Status] IN ('unknown','operating','temporarily_closed','permanently_closed') AND [ObservedAt]>'0001-01-01'"));
        });
        Value<KgTravelMode>(m, "KgTravelModes");
        m.Entity<KgTravelMode>(b => {
            b.Property(x => x.Mode).HasMaxLength(20); b.Property(x => x.ProfileVersion).HasMaxLength(100);
            b.ToTable("KgTravelModes", t => t.HasCheckConstraint("CK_KgTravelModes_Mode", "[Mode] IN ('car','motorbike','foot') AND LEN([ProfileVersion])>0"));
        });
        Value<KgRouteEstimate>(m, "KgRouteEstimates");
        m.Entity<KgRouteEstimate>(b => {
            b.Property(x => x.Status).HasMaxLength(20); b.Property(x => x.Provider).HasMaxLength(80);
            b.Property(x => x.ProfileVersion).HasMaxLength(100); b.Property(x => x.TrafficContext).HasMaxLength(20); b.Property(x => x.DataVersion).HasMaxLength(160);
            b.HasOne<KgPosition>().WithMany().HasForeignKey(x => x.FromPositionId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgPosition>().WithMany().HasForeignKey(x => x.ToPositionId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable("KgRouteEstimates", t => t.HasCheckConstraint("CK_KgRouteEstimates_Metrics", "[Status] IN ('routed','no_route','timeout','unknown') AND LEN([Provider])>0 AND LEN([ProfileVersion])>0 AND [CheckedAt]>'0001-01-01' AND [TrafficContext] IN ('unknown','static','live') AND [BufferSeconds] BETWEEN 0 AND 86400 AND (([Status]='routed' AND [DistanceMeters] IS NOT NULL AND [DistanceMeters]>=0 AND [RawSeconds] IS NOT NULL AND [RawSeconds]>=0 AND [FromSnapMeters] IS NOT NULL AND [FromSnapMeters]>=0 AND [ToSnapMeters] IS NOT NULL AND [ToSnapMeters]>=0) OR ([Status]<>'routed' AND [DistanceMeters] IS NULL AND [RawSeconds] IS NULL AND [FromSnapMeters] IS NULL AND [ToSnapMeters] IS NULL AND [BufferSeconds]=0))"));
        });
    }
}
