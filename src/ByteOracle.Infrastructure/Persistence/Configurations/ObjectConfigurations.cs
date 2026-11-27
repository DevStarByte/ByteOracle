using ByteOracle.Domain.Objects;
using ByteOracle.Domain.Taxonomy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ByteOracle.Infrastructure.Persistence.Configurations;

internal sealed class IntelObjectConfiguration : IEntityTypeConfiguration<IntelObject>
{
    public void Configure(EntityTypeBuilder<IntelObject> builder)
    {
        builder.ToTable("objects");
        builder.UseTptMappingStrategy();
        builder.HasKey(o => o.Id);
        builder.Ignore(o => o.Kind);
        builder.Ignore(o => o.IsArchived);
        builder.Property(o => o.RefCode).HasMaxLength(32).IsRequired();
        builder.HasIndex(o => o.RefCode).IsUnique();
        builder.Property(o => o.Title).HasMaxLength(500).IsRequired();
        builder.Property(o => o.Summary).HasMaxLength(4000);
        builder.HasIndex(o => o.UpdatedAtUtc);
        builder.HasIndex(o => o.CreatedAtUtc);

        builder.HasMany(o => o.Tags)
            .WithMany()
            .UsingEntity<Dictionary<string, object>>(
                "object_tags",
                r => r.HasOne<Tag>().WithMany().HasForeignKey("tag_id").OnDelete(DeleteBehavior.Cascade),
                l => l.HasOne<IntelObject>().WithMany().HasForeignKey("object_id").OnDelete(DeleteBehavior.Cascade));
    }
}

internal sealed class DossierConfiguration : IEntityTypeConfiguration<Dossier>
{
    public void Configure(EntityTypeBuilder<Dossier> builder)
    {
        builder.ToTable("dossiers");
        builder.HasOne(d => d.Category).WithMany().HasForeignKey(d => d.CategoryId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(d => d.Status);
    }
}

internal sealed class EntityConfiguration : IEntityTypeConfiguration<Entity>
{
    public void Configure(EntityTypeBuilder<Entity> builder)
    {
        builder.ToTable("entities");
        builder.HasOne(e => e.EntityType).WithMany().HasForeignKey(e => e.EntityTypeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StoredFileConfiguration : IEntityTypeConfiguration<StoredFile>
{
    public void Configure(EntityTypeBuilder<StoredFile> builder)
    {
        builder.ToTable("files");
        builder.Property(f => f.OriginalName).HasMaxLength(1024);
        builder.Property(f => f.MediaType).HasMaxLength(255);
        builder.Property(f => f.Sha256).HasMaxLength(64);
        builder.Property(f => f.BlobId).HasMaxLength(64);
        builder.HasIndex(f => f.Sha256);
    }
}

internal sealed class EntityTypeConfiguration : IEntityTypeConfiguration<EntityType>
{
    public void Configure(EntityTypeBuilder<EntityType> builder)
    {
        builder.ToTable("entity_types");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Key).HasMaxLength(64);
        builder.HasIndex(t => t.Key).IsUnique();
        builder.Property(t => t.Label).HasMaxLength(100);
        builder.Property(t => t.Icon).HasMaxLength(64);
        builder.Property(t => t.Color).HasMaxLength(9);
    }
}
