using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Data;

public sealed record CurrentOwner(Guid Id);

public sealed class LearningDb(DbContextOptions<LearningDb> options, CurrentOwner owner) : DbContext(options)
{
    public const string Schema = "learning";
    public Guid OwnerId => owner.Id;
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<LearningProfile> LearningProfiles => Set<LearningProfile>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationState> ConversationStates => Set<ConversationState>();
    public DbSet<Message> Messages => Set<Message>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema(Schema);

        // Including OwnerId in every foreign key also enforces isolation in PostgreSQL.
        var courses = model.Entity<Course>();
        courses.HasKey(c => new { c.OwnerId, c.Id });
        courses.HasOne(c => c.Profile).WithOne()
            .HasForeignKey<LearningProfile>(p => new { p.OwnerId, p.CourseId });
        courses.HasMany(c => c.Conversations).WithOne(c => c.Course)
            .HasForeignKey(c => new { c.OwnerId, c.CourseId });

        var profiles = model.Entity<LearningProfile>();
        profiles.HasKey(p => new { p.OwnerId, p.CourseId });

        var conversations = model.Entity<Conversation>();
        conversations.HasKey(c => new { c.OwnerId, c.Id });
        conversations.HasIndex(c => new { c.OwnerId, c.CourseId, c.Kind }).IsUnique();
        conversations.HasOne(c => c.State).WithOne()
            .HasForeignKey<ConversationState>(s => new { s.OwnerId, s.ConversationId });
        conversations.HasMany(c => c.Messages).WithOne()
            .HasForeignKey(m => new { m.OwnerId, m.ConversationId });

        model.Entity<ConversationState>().HasKey(s => new { s.OwnerId, s.ConversationId });
        var messages = model.Entity<Message>();
        messages.HasKey(m => new { m.OwnerId, m.Id });
        messages.HasIndex(m => new { m.OwnerId, m.ConversationId, m.Position }).IsUnique();
        messages.HasIndex(m => new { m.OwnerId, m.ConversationId, m.ClientMessageId }).IsUnique();

        Scope<Course>();
        Scope<LearningProfile>();
        Scope<Conversation>();
        Scope<ConversationState>();
        Scope<Message>();

        void Scope<T>() where T : OwnedRow
        {
            model.Entity<T>().HasQueryFilter(row => row.OwnerId == OwnerId);
            model.Entity<T>().Property(row => row.Version).IsConcurrencyToken();
        }
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in ChangeTracker.Entries<OwnedRow>())
        {
            if (OwnerId == Guid.Empty || entry.Entity.OwnerId != OwnerId)
                throw new InvalidOperationException("Invalid owner.");

            if (entry.State == EntityState.Added)
                entry.Entity.CreatedAt = now;
            else if (entry.State == EntityState.Modified)
                entry.Entity.Version++;
            else
                continue;
            entry.Entity.UpdatedAt = now;
        }
        return base.SaveChangesAsync(cancellationToken);
    }
}
