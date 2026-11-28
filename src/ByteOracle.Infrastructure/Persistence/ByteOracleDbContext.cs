using ByteOracle.Domain.Activity;
using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;
using ByteOracle.Domain.Relationships;
using ByteOracle.Domain.Taxonomy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ByteOracle.Infrastructure.Persistence;

public sealed class ByteOracleDbContext : DbContext
{
    public ByteOracleDbContext(DbContextOptions<ByteOracleDbContext> options)
        : base(options)
    {
    }

    public DbSet<IntelObject> Objects => Set<IntelObject>();

    public DbSet<Dossier> Dossiers => Set<Dossier>();

    public DbSet<Entity> Entities => Set<Entity>();

    public DbSet<StoredFile> Files => Set<StoredFile>();

    public DbSet<EntityType> EntityTypes => Set<EntityType>();

    public DbSet<Relationship> Relationships => Set<Relationship>();

    public DbSet<RelationshipType> RelationshipTypes => Set<RelationshipType>();

    public DbSet<Tag> Tags => Set<Tag>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<ActivityEntry> Activity => Set<ActivityEntry>();

    public DbSet<VaultSetting> Settings => Set<VaultSetting>();

    public DbSet<RefCounter> RefCounters => Set<RefCounter>();

    public DbSet<Domain.Timeline.TimelineEvent> TimelineEvents => Set<Domain.Timeline.TimelineEvent>();

    public DbSet<Domain.Timeline.TimelineEventRecord> TimelineEventRecords => Set<Domain.Timeline.TimelineEventRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ByteOracleDbContext).Assembly);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite has no timezone-aware type: store UTC and restore DateTimeKind.Utc on read.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcConverter>();
    }

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private sealed class NullableUtcConverter() : ValueConverter<DateTime?, DateTime?>(
        v => v.HasValue ? v.Value.ToUniversalTime() : v,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
}
