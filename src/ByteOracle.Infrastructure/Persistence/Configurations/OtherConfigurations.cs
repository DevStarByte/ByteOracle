using ByteOracle.Domain.Activity;
using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;
using ByteOracle.Domain.Relationships;
using ByteOracle.Domain.Taxonomy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ByteOracle.Infrastructure.Persistence.Configurations;

internal sealed class RelationshipConfiguration : IEntityTypeConfiguration<Relationship>
{
    public void Configure(EntityTypeBuilder<Relationship> builder)
    {
        builder.ToTable("relationships");
        builder.HasKey(r => r.Id);
        builder.HasOne(r => r.Source).WithMany().HasForeignKey(r => r.SourceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(r => r.Target).WithMany().HasForeignKey(r => r.TargetId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(r => r.Type).WithMany().HasForeignKey(r => r.TypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.SourceId);
        builder.HasIndex(r => r.TargetId);
        builder.Property(r => r.Note).HasMaxLength(4000);
    }
}

internal sealed class RelationshipTypeConfiguration : IEntityTypeConfiguration<RelationshipType>
{
    public void Configure(EntityTypeBuilder<RelationshipType> builder)
    {
        builder.ToTable("relationship_types");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Key).HasMaxLength(64);
        builder.HasIndex(t => t.Key).IsUnique();
        builder.Property(t => t.Label).HasMaxLength(100);
        builder.Property(t => t.InverseLabel).HasMaxLength(100);
        builder.Property(t => t.Color).HasMaxLength(9);
    }
}

internal sealed class TagConfiguration : IEntityTypeConfiguration<Tag>
{
    public void Configure(EntityTypeBuilder<Tag> builder)
    {
        builder.ToTable("tags");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Name).HasMaxLength(100);
        builder.Property(t => t.NormalizedName).HasMaxLength(100);
        builder.HasIndex(t => t.NormalizedName).IsUnique();
        builder.Property(t => t.Color).HasMaxLength(9);
    }
}

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("categories");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Name).HasMaxLength(200);
        builder.HasOne(c => c.Parent).WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ActivityConfiguration : IEntityTypeConfiguration<ActivityEntry>
{
    public void Configure(EntityTypeBuilder<ActivityEntry> builder)
    {
        builder.ToTable("activity_log");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedOnAdd();
        builder.Property(a => a.ObjectTitle).HasMaxLength(500);
        builder.HasIndex(a => a.OccurredAtUtc);
        builder.HasIndex(a => a.ObjectId);
    }
}

internal sealed class VaultSettingConfiguration : IEntityTypeConfiguration<VaultSetting>
{
    public void Configure(EntityTypeBuilder<VaultSetting> builder)
    {
        builder.ToTable("settings");
        builder.HasKey(s => s.Key);
        builder.Property(s => s.Key).HasMaxLength(128);
    }
}

internal sealed class RefCounterConfiguration : IEntityTypeConfiguration<RefCounter>
{
    public void Configure(EntityTypeBuilder<RefCounter> builder)
    {
        builder.ToTable("ref_counters");
        builder.HasKey(c => new { c.Prefix, c.Year });
        builder.Property(c => c.Prefix).HasMaxLength(8);
    }
}

internal sealed class TimelineEventConfiguration : IEntityTypeConfiguration<Domain.Timeline.TimelineEvent>
{
    public void Configure(EntityTypeBuilder<Domain.Timeline.TimelineEvent> builder)
    {
        builder.ToTable("timeline_events");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Title).HasMaxLength(300);
        builder.Property(e => e.Notes).HasMaxLength(20000);
        builder.Property(e => e.Date).HasMaxLength(10);
        builder.Property(e => e.Time).HasMaxLength(5);
        builder.Property(e => e.Place).HasMaxLength(300);
        builder.HasIndex(e => e.Date);
        builder.HasOne<Domain.Objects.IntelObject>().WithMany().HasForeignKey(e => e.PlaceId).OnDelete(DeleteBehavior.SetNull);
        builder.HasMany(e => e.Records).WithOne().HasForeignKey(r => r.EventId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TimelineEventRecordConfiguration : IEntityTypeConfiguration<Domain.Timeline.TimelineEventRecord>
{
    public void Configure(EntityTypeBuilder<Domain.Timeline.TimelineEventRecord> builder)
    {
        builder.ToTable("timeline_event_records");
        builder.HasKey(r => new { r.EventId, r.RecordId });
        builder.HasOne(r => r.Record).WithMany().HasForeignKey(r => r.RecordId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(r => r.RecordId);
    }
}
