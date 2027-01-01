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
    internal DbSet<AiUsageLog> AiUsageLogs => Set<AiUsageLog>();
    public DbSet<ChatImport> ChatImports => Set<ChatImport>();
    public DbSet<ImportedMessage> ImportedMessages => Set<ImportedMessage>();
    public DbSet<ImportEntry> ImportEntries => Set<ImportEntry>();
    internal DbSet<OwnerActivity> OwnerActivities => Set<OwnerActivity>();
    internal DbSet<CourseCover> CourseCovers => Set<CourseCover>();
    internal DbSet<ActivityMark> ActivityMarks => Set<ActivityMark>();
    internal DbSet<VocabularyItem> VocabularyItems => Set<VocabularyItem>();
    internal DbSet<LearnerError> LearnerErrors => Set<LearnerError>();
    internal DbSet<Flashcard> Flashcards => Set<Flashcard>();
    internal DbSet<CardRevision> CardRevisions => Set<CardRevision>();
    internal DbSet<CardBatch> CardBatches => Set<CardBatch>();
    internal DbSet<CardBatchItem> CardBatchItems => Set<CardBatchItem>();
    internal DbSet<ReviewState> ReviewStates => Set<ReviewState>();
    internal DbSet<ReviewLog> ReviewLogs => Set<ReviewLog>();

    internal Task LockConversationStateAsync(Guid id, CancellationToken ct) =>
        Database.ExecuteSqlAsync($"""
            SELECT 1 FROM learning."ConversationStates"
            WHERE "OwnerId" = {OwnerId} AND "ConversationId" = {id} FOR UPDATE
            """, ct);

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema(Schema);

        // Including OwnerId in every foreign key also enforces isolation in PostgreSQL.
        var courses = model.Entity<Course>();
        courses.HasKey(c => new { c.OwnerId, c.Id });
        courses.HasIndex(c => new { c.OwnerId, c.ClientRequestId }).IsUnique();
        courses.HasOne(c => c.Profile).WithOne()
            .HasForeignKey<LearningProfile>(p => new { p.OwnerId, p.CourseId });
        courses.HasMany(c => c.Conversations).WithOne(c => c.Course)
            .HasForeignKey(c => new { c.OwnerId, c.CourseId });

        var profiles = model.Entity<LearningProfile>();
        profiles.HasKey(p => new { p.OwnerId, p.CourseId });
        profiles.Property(p => p.MethodSourcesJson).HasDefaultValue("[]");

        ConfigureEntry<VocabularyItem>();
        ConfigureEntry<Flashcard>();
        var revisions = model.Entity<CardRevision>();
        revisions.HasKey(r => new { r.OwnerId, r.CourseId, r.CardId, r.Version });
        revisions.HasOne<Flashcard>().WithMany().HasForeignKey(r => new { r.OwnerId, r.CourseId, r.CardId });
        Scope<CardRevision>();

        var batches = model.Entity<CardBatch>();
        batches.HasKey(b => new { b.OwnerId, b.CourseId, b.Id });
        batches.HasOne<Course>().WithMany().HasForeignKey(b => new { b.OwnerId, b.CourseId });
        batches.HasMany(b => b.Items).WithOne().HasForeignKey(i => new { i.OwnerId, i.CourseId, i.BatchId });
        Scope<CardBatch>();

        var items = model.Entity<CardBatchItem>();
        items.HasKey(i => new { i.OwnerId, i.CourseId, i.VocabularyId });
        items.HasOne<VocabularyItem>().WithOne()
            .HasForeignKey<CardBatchItem>(i => new { i.OwnerId, i.CourseId, i.VocabularyId });
        items.HasOne(i => i.Card).WithOne()
            .HasForeignKey<CardBatchItem>(i => new { i.OwnerId, i.CourseId, i.CardId });
        Scope<CardBatchItem>();

        ConfigureEntry<LearnerError>();
        var mistakes = model.Entity<LearnerError>();
        mistakes.Property(e => e.Occurrences).HasDefaultValue(1);
        mistakes.ToTable("LearnerErrors", table => table.HasCheckConstraint("CK_LearnerErrors_Occurrences",
            $"\"Occurrences\" BETWEEN 1 AND {LearnerError.OccurrenceLimit}"));

        // A derived card has a stable course/card key but no row in Flashcards until edited.
        var reviews = model.Entity<ReviewState>();
        reviews.HasKey(s => new { s.OwnerId, s.CourseId, s.CardId });
        reviews.HasOne<Course>().WithMany().HasForeignKey(s => new { s.OwnerId, s.CourseId });
        reviews.Property(s => s.StateJson).HasColumnType("jsonb");
        reviews.HasIndex(s => new { s.OwnerId, s.DueAt });
        var log = model.Entity<ReviewLog>();
        log.HasKey(l => new { l.OwnerId, l.EventId });
        log.HasOne<ReviewState>().WithMany().HasForeignKey(l => new { l.OwnerId, l.CourseId, l.CardId });
        log.HasIndex(l => new { l.OwnerId, l.CourseId, l.CardId, l.ReviewVersion }).IsUnique();
        log.ToTable("ReviewLogs", table => table.HasCheckConstraint("CK_ReviewLogs_Rating",
            "\"Rating\" BETWEEN 1 AND 4"));

        var conversations = model.Entity<Conversation>();
        conversations.HasKey(c => new { c.OwnerId, c.Id });
        conversations.HasIndex(c => new { c.OwnerId, c.CourseId, c.Kind }).IsUnique();
        conversations.HasOne(c => c.State).WithOne()
            .HasForeignKey<ConversationState>(s => new { s.OwnerId, s.ConversationId });
        conversations.HasMany(c => c.Messages).WithOne()
            .HasForeignKey(m => new { m.OwnerId, m.ConversationId });

        var activity = model.Entity<OwnerActivity>();
        activity.HasKey(a => a.OwnerId);
        activity.Property(a => a.OwnerId).ValueGeneratedNever();
        activity.HasOne(a => a.RecentConversation).WithMany()
            .HasForeignKey(a => new { a.OwnerId, a.RecentConversationId });

        var covers = model.Entity<CourseCover>();
        covers.HasKey(c => new { c.OwnerId, c.CourseId });
        covers.HasOne<Course>().WithMany().HasForeignKey(c => new { c.OwnerId, c.CourseId });

        var marks = model.Entity<ActivityMark>();
        marks.HasKey(m => new { m.OwnerId, m.ConversationId, m.Day });
        marks.HasOne(m => m.Conversation).WithMany().HasForeignKey(m => new { m.OwnerId, m.ConversationId });

        var states = model.Entity<ConversationState>();
        states.HasKey(s => new { s.OwnerId, s.ConversationId });
        states.HasOne<ChatImport>().WithMany().HasForeignKey(s => new { s.OwnerId, s.TaskImportId });
        var messages = model.Entity<Message>();
        messages.HasKey(m => new { m.OwnerId, m.Id });
        messages.HasIndex(m => new { m.OwnerId, m.ConversationId, m.Position }).IsUnique();
        messages.HasIndex(m => new { m.OwnerId, m.ConversationId, m.ClientMessageId }).IsUnique();

        var usage = model.Entity<AiUsageLog>();
        usage.HasKey(u => new { u.OwnerId, u.Id });
        usage.HasOne<Conversation>().WithMany().HasForeignKey(u => new { u.OwnerId, u.ConversationId });
        usage.HasIndex(u => new { u.OwnerId, u.ConversationId, u.CreatedAt });
        usage.Property(u => u.Status).HasConversion<string>();
        usage.Property(u => u.CostUsd).HasColumnType("numeric");
        usage.ToTable("AiUsageLogs", table => table.HasCheckConstraint("CK_AiUsageLogs_NonNegativeMetrics",
            """
            "DurationMs" >= 0 AND "InputTokens" >= 0 AND "OutputTokens" >= 0 AND "CostUsd" >= 0
            """));

        var imports = model.Entity<ChatImport>();
        imports.HasKey(i => new { i.OwnerId, i.Id });
        imports.HasIndex(i => new { i.OwnerId, i.CourseId, i.ExternalChatId, i.BranchId }).IsUnique();
        imports.HasOne<Course>().WithMany().HasForeignKey(i => new { i.OwnerId, i.CourseId });

        var imported = model.Entity<ImportedMessage>();
        imported.HasKey(m => new { m.OwnerId, m.CourseId, m.ExternalChatId, m.ExternalMessageId });
        imported.HasOne<Course>().WithMany().HasForeignKey(m => new { m.OwnerId, m.CourseId });

        // A branch and its messages must belong to the same course and external chat.
        var entries = model.Entity<ImportEntry>();
        entries.HasKey(e => new { e.OwnerId, e.ImportId, e.Position });
        entries.HasIndex(e => new { e.OwnerId, e.ImportId, e.ExternalMessageId }).IsUnique();
        entries.HasOne<ChatImport>().WithMany()
            .HasForeignKey(e => new { e.OwnerId, e.CourseId, e.ExternalChatId, e.ImportId })
            .HasPrincipalKey(i => new { i.OwnerId, i.CourseId, i.ExternalChatId, i.Id });
        entries.HasOne<ImportedMessage>().WithMany()
            .HasForeignKey(e => new { e.OwnerId, e.CourseId, e.ExternalChatId, e.ExternalMessageId });

        Scope<Course>();
        Scope<ReviewState>();
        Scope<ReviewLog>();
        Scope<LearningProfile>();
        Scope<Conversation>();
        Scope<ConversationState>();
        Scope<Message>();
        Scope<AiUsageLog>();
        Scope<ChatImport>();
        Scope<ImportedMessage>();
        Scope<ImportEntry>();
        Scope<OwnerActivity>();
        Scope<CourseCover>();
        Scope<ActivityMark>();

        void ConfigureEntry<T>() where T : CourseEntry
        {
            var entries = model.Entity<T>();
            entries.HasKey(e => new { e.OwnerId, e.CourseId, e.Id });
            entries.HasOne<Course>().WithMany().HasForeignKey(e => new { e.OwnerId, e.CourseId });
            Scope<T>();
        }

        void Scope<T>() where T : OwnedRow
        {
            model.Entity<T>().HasQueryFilter(row => row.OwnerId == OwnerId);
            model.Entity<T>().Property(row => row.Version).IsConcurrencyToken();
        }
    }

    // A restore imports the original timestamps and versions, including immutable card revisions.
    // Use a clean context per trial and only INSERT. All owner keys come from that context.
    internal async Task RestoreAsync(IEnumerable<OwnedRow> rows, CancellationToken ct)
    {
        if (OwnerId == Guid.Empty || Database.CurrentTransaction == null || ChangeTracker.Entries().Any())
            throw new InvalidOperationException("Expected an isolated restore transaction.");

        foreach (var batch in rows.Chunk(500))
        {
            foreach (var row in batch)
            {
                row.OwnerId = OwnerId;
                Entry(row).State = EntityState.Added;
            }
            await base.SaveChangesAsync(ct);
            ChangeTracker.Clear();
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
