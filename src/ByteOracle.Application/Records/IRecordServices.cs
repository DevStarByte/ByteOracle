namespace ByteOracle.Application.Records;

public interface IDossierService
{
    Task<IReadOnlyList<DossierListItem>> ListAsync(DossierQuery query, CancellationToken cancellationToken = default);

    Task<DossierDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<DossierDetail> CreateAsync(DossierInput input, CancellationToken cancellationToken = default);

    Task<DossierDetail> UpdateAsync(Guid id, DossierInput input, CancellationToken cancellationToken = default);

    Task SetArchivedAsync(Guid id, bool archived, CancellationToken cancellationToken = default);

    Task SetPinnedAsync(Guid id, bool pinned, CancellationToken cancellationToken = default);

    /// <summary>Permanently deletes the dossier, its tag links, relationships and search entry. History is kept.</summary>
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public interface IEntityService
{
    Task<IReadOnlyList<EntityTypeInfo>> ListTypesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EntityListItem>> ListAsync(EntityQuery query, CancellationToken cancellationToken = default);

    Task<EntityDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<EntityDetail> CreateAsync(EntityInput input, CancellationToken cancellationToken = default);

    Task<EntityDetail> UpdateAsync(Guid id, EntityInput input, CancellationToken cancellationToken = default);

    Task SetArchivedAsync(Guid id, bool archived, CancellationToken cancellationToken = default);

    Task SetPinnedAsync(Guid id, bool pinned, CancellationToken cancellationToken = default);

    /// <summary>Sets (or with null clears) the entity's profile photo. The image is attached to the entity if it is not yet.</summary>
    Task SetProfileImageAsync(Guid entityId, Guid? fileId, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public interface ITaxonomyService
{
    Task<IReadOnlyList<TagUsage>> ListTagsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CategoryInfo>> ListCategoriesAsync(CancellationToken cancellationToken = default);

    Task<CategoryInfo> CreateCategoryAsync(string name, Guid? parentId = null, CancellationToken cancellationToken = default);
}
