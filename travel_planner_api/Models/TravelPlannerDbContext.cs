using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

namespace TravelPlannerAPI.Models;

public partial class TravelPlannerDbContext : DbContext
{
    public TravelPlannerDbContext()
    {
    }

    public TravelPlannerDbContext(DbContextOptions<TravelPlannerDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<ChatMessage> ChatMessages { get; set; }
    public virtual DbSet<Category> Categories { get; set; }

    public virtual DbSet<Expense> Expenses { get; set; }

    public virtual DbSet<ExpenseSplit> ExpenseSplits { get; set; }

    public virtual DbSet<Follow> Follows { get; set; }

    public virtual DbSet<Itinerary> Itineraries { get; set; }
    public DbSet<PlanSnapshot> PlanSnapshots { get; set; }
    public DbSet<AiSaveOperation> AiSaveOperations { get; set; }

    private void GuardSnapshotHistory()
    {
        if(ChangeTracker.Entries<PlanSnapshot>().Any(e=>e.State==EntityState.Modified))
            throw new InvalidOperationException("Plan snapshots are immutable; append a new snapshot.");
    }
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {GuardSnapshotHistory();return base.SaveChanges(acceptAllChangesOnSuccess);}
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,CancellationToken cancellationToken=default)
    {GuardSnapshotHistory();return base.SaveChangesAsync(acceptAllChangesOnSuccess,cancellationToken);}

    public virtual DbSet<ItineraryDay> ItineraryDays { get; set; }

    public virtual DbSet<ItineraryDestination> ItineraryDestinations { get; set; }

    public virtual DbSet<ItineraryMember> ItineraryMembers { get; set; }

    public virtual DbSet<Location> Locations { get; set; }
    public virtual DbSet<LocationCatalogEntry> LocationCatalogEntries { get; set; }
    public virtual DbSet<LocationCatalogAlias> LocationCatalogAliases { get; set; }
    public virtual DbSet<LocationCatalogProposal> LocationCatalogProposals { get; set; }
    public virtual DbSet<LocationCatalogAudit> LocationCatalogAudits { get; set; }

    public virtual DbSet<LocationReview> LocationReviews { get; set; }

    public virtual DbSet<Post> Posts { get; set; }

    public virtual DbSet<PostComment> PostComments { get; set; }

    public virtual DbSet<PostLike> PostLikes { get; set; }

    public virtual DbSet<PostImage> PostImages { get; set; }

    public virtual DbSet<User> Users { get; set; }

    public virtual DbSet<Comment> Comments { get; set; }

    public virtual DbSet<CommentLike> CommentLikes { get; set; }

    public virtual DbSet<Notification> Notifications { get; set; }

    public virtual DbSet<SavedPost> SavedPosts { get; set; }

    public virtual DbSet<Property> Properties { get; set; }
    public virtual DbSet<PropertyImage> PropertyImages { get; set; }
    public virtual DbSet<AccommodationBooking> AccommodationBookings { get; set; }
    public virtual DbSet<PaymentTransaction> PaymentTransactions { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TravelPlannerDbContext).Assembly);

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
