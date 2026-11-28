using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Files;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Domain.Activity;
using ByteOracle.Domain.Objects;
using ByteOracle.Domain.Relationships;
using ByteOracle.Infrastructure.Persistence;
using ByteOracle.Infrastructure.Records;
using ByteOracle.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Files;

internal sealed class FileService(IVaultDatabase database, EncryptedBlobStore blobs, IClock clock) : IFileService
{
    private const int PreviewChars = 4000;

    public async Task<FileImportResult> ImportAsync(Stream content, string fileName, Guid? attachTo = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var name = Path.GetFileName(string.IsNullOrWhiteSpace(fileName) ? "file" : fileName.Trim());
        if (content.CanSeek && content.Length > FileLimits.MaxImportBytes)
        {
            throw new FileTooLargeException(FileLimits.MaxImportBytes);
        }

        // Sniff the type from the first bytes, then stream everything into the encrypted store.
        var head = new byte[MediaTypes.SniffLength];
        var headLength = 0;
        while (headLength < head.Length)
        {
            var read = await content.ReadAsync(head.AsMemory(headLength), cancellationToken);
            if (read == 0)
            {
                break;
            }

            headLength += read;
        }

        var mediaType = MediaTypes.Detect(head.AsSpan(0, headLength), name);
        await using var limited = new LimitedStream(new ConcatStream(head.AsMemory(0, headLength), content), FileLimits.MaxImportBytes);
        var written = await blobs.WriteAsync(limited, cancellationToken);

        await using var context = database.CreateContext();
        var duplicate = await context.Files.Include(f => f.Tags).FirstOrDefaultAsync(f => f.Sha256 == written.Sha256, cancellationToken);
        if (duplicate is not null)
        {
            blobs.Delete(written.BlobId);
            if (attachTo is { } record)
            {
                await AttachAsync(duplicate.Id, record, cancellationToken);
            }

            return new FileImportResult(await ItemAsync(duplicate.Id, cancellationToken), WasDuplicate: true);
        }

        try
        {
            var text = written.Size <= FileLimits.MaxExtractBytes ? await ExtractAsync(written.BlobId, mediaType, cancellationToken) : string.Empty;
            var now = clock.UtcNow;
            var file = new StoredFile(TitleFrom(name), name, mediaType, written.Size, written.Sha256, written.BlobId) { ExtractedText = text, Summary = string.Empty };

            await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);
            file.AssignRefCode(await RecordSupport.NextRefCodeAsync(context, ObjectKind.File, now, cancellationToken));
            file.Touch(now);
            context.Files.Add(file);
            await RecordSupport.LogAsync(context, ActivityAction.FileAttached, file, now, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            if (attachTo is { } target)
            {
                await LinkAsync(context, file.Id, target, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);
            }

            await RecordSupport.IndexAsync(context, file, IndexBody(file), cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return new FileImportResult(await ItemAsync(file.Id, cancellationToken), WasDuplicate: false);
        }
        catch
        {
            blobs.Delete(written.BlobId); // never leave orphaned encrypted content behind
            throw;
        }
    }

    public async Task<IReadOnlyList<FileListItem>> ListAsync(FileQuery query, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var q = context.Files.AsNoTracking().Include(f => f.Tags).AsQueryable();
        if (!query.IncludeArchived)
        {
            q = q.Where(f => f.ArchivedAtUtc == null);
        }

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern = RecordSupport.LikePattern(query.Text);
            q = q.Where(f => EF.Functions.Like(f.Title, pattern, "\\") || EF.Functions.Like(f.OriginalName, pattern, "\\") || EF.Functions.Like(f.RefCode, pattern, "\\"));
        }

        var attachType = await AttachTypeIdAsync(context, cancellationToken);
        if (query.AttachedTo is { } record)
        {
            var ids = context.Relationships.Where(r => r.TypeId == attachType && r.TargetId == record).Select(r => r.SourceId);
            q = q.Where(f => ids.Contains(f.Id));
        }

        var files = await q.OrderByDescending(f => f.CreatedAtUtc).ToListAsync(cancellationToken);
        var counts = await AttachmentCountsAsync(context, attachType, files.Select(f => f.Id), cancellationToken);
        return files
            .Select(f => ToItem(f, counts.GetValueOrDefault(f.Id)))
            .Where(i => query.Category is null || i.Category == query.Category)
            .ToList();
    }

    public async Task<FileDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var file = await context.Files.AsNoTracking().Include(f => f.Tags).FirstOrDefaultAsync(f => f.Id == id, cancellationToken);
        if (file is null)
        {
            return null;
        }

        var attachType = await AttachTypeIdAsync(context, cancellationToken);
        var targets = await context.Relationships.AsNoTracking()
            .Where(r => r.TypeId == attachType && r.SourceId == id)
            .Select(r => r.TargetId)
            .ToListAsync(cancellationToken);
        var refs = await context.Objects.AsNoTracking().Where(o => targets.Contains(o.Id)).ToListAsync(cancellationToken);
        var entityTypes = await context.Entities.AsNoTracking().Where(e => targets.Contains(e.Id))
            .Select(e => new { e.Id, e.EntityType!.Key, e.EntityType.Color, e.EntityType.Icon })
            .ToDictionaryAsync(e => e.Id, cancellationToken);
        var attached = refs
            .Select(o =>
            {
                entityTypes.TryGetValue(o.Id, out var t);
                return new RecordRef(o.Id, o.Kind, o.RefCode, o.Title, t?.Key, t?.Color, t?.Icon, o.IsArchived);
            })
            .OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var text = file.ExtractedText;
        return new FileDetail(
            file.Id, file.RefCode, file.Title, file.Summary, file.OriginalName, file.MediaType, MediaTypes.Categorize(file.MediaType),
            file.SizeBytes, file.Sha256, RecordSupport.TagInfos(file.Tags), attached,
            text.Length > PreviewChars ? text[..PreviewChars] : text, text.Length, file.IsArchived, file.CreatedAtUtc, file.UpdatedAtUtc);
    }

    public async Task<FileDetail> UpdateAsync(Guid id, string title, string summary, IReadOnlyList<string> tags, CancellationToken cancellationToken = default)
    {
        var (t, s) = RecordSupport.Validate(title, summary);
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);
        var file = await context.Files.Include(f => f.Tags).FirstOrDefaultAsync(f => f.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        var now = clock.UtcNow;
        file.Rename(t);
        file.Summary = s;
        RecordSupport.ReplaceTags(file, await RecordSupport.ResolveTagsAsync(context, tags, cancellationToken));
        file.Touch(now);
        await RecordSupport.LogAsync(context, ActivityAction.Updated, file, now, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await RecordSupport.IndexAsync(context, file, IndexBody(file), cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return (await GetAsync(id, cancellationToken))!;
    }

    public async Task AttachAsync(Guid fileId, Guid recordId, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        if (!await context.Files.AnyAsync(f => f.Id == fileId, cancellationToken))
        {
            throw new RecordNotFoundException(fileId);
        }

        if (await context.Files.AnyAsync(f => f.Id == recordId, cancellationToken) || !await context.Objects.AnyAsync(o => o.Id == recordId, cancellationToken))
        {
            throw new RecordValidationException("target", "Files can be attached to dossiers and entities.");
        }

        await LinkAsync(context, fileId, recordId, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DetachAsync(Guid fileId, Guid recordId, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var attachType = await AttachTypeIdAsync(context, cancellationToken);
        var links = await context.Relationships.Where(r => r.TypeId == attachType && r.SourceId == fileId && r.TargetId == recordId).ToListAsync(cancellationToken);
        context.Relationships.RemoveRange(links);
        foreach (var portrait in await context.Entities.Where(e => e.Id == recordId && e.ProfileImageId == fileId).ToListAsync(cancellationToken))
        {
            portrait.ProfileImageId = null; // a profile photo must stay attached to its entity
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<Stream> OpenReadAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var blobId = await context.Files.AsNoTracking().Where(f => f.Id == id).Select(f => f.BlobId).FirstOrDefaultAsync(cancellationToken)
                     ?? throw new RecordNotFoundException(id);
        return blobs.OpenRead(blobId);
    }

    public async Task ExportAsync(Guid id, Stream destination, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var blobId = await context.Files.AsNoTracking().Where(f => f.Id == id).Select(f => f.BlobId).FirstOrDefaultAsync(cancellationToken)
                     ?? throw new RecordNotFoundException(id);
        await blobs.DecryptToAsync(blobId, destination, cancellationToken);
    }

    public async Task SetArchivedAsync(Guid id, bool archived, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var file = await context.Files.FirstOrDefaultAsync(f => f.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        if (file.IsArchived == archived)
        {
            return;
        }

        var now = clock.UtcNow;
        if (archived)
        {
            file.Archive(now);
        }
        else
        {
            file.Restore();
        }

        await RecordSupport.LogAsync(context, archived ? ActivityAction.Archived : ActivityAction.Restored, file, now, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        await using var tx = await context.Database.BeginTransactionAsync(cancellationToken);
        var file = await context.Files.FirstOrDefaultAsync(f => f.Id == id, cancellationToken) ?? throw new RecordNotFoundException(id);
        var blobId = file.BlobId;
        await RecordSupport.LogAsync(context, ActivityAction.Deleted, file, clock.UtcNow, cancellationToken);
        foreach (var portrait in await context.Entities.Where(e => e.ProfileImageId == id).ToListAsync(cancellationToken))
        {
            portrait.ProfileImageId = null; // a deleted image is no longer anyone's profile photo
        }

        context.Files.Remove(file);
        await context.SaveChangesAsync(cancellationToken);
        await RecordSupport.RemoveFromIndexAsync(context, id, cancellationToken);
        var stillUsed = await context.Files.AnyAsync(f => f.BlobId == blobId, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        if (!stillUsed)
        {
            blobs.Delete(blobId);
        }
    }

    // ------------------------------------------------------------------ helpers

    internal static string IndexBody(StoredFile file) => file.OriginalName + "\n" + file.ExtractedText;

    private async Task<string> ExtractAsync(string blobId, string mediaType, CancellationToken cancellationToken)
    {
        if (MediaTypes.Categorize(mediaType) is FileCategory.Image or FileCategory.Other)
        {
            return string.Empty;
        }

        using var buffer = new MemoryStream();
        await blobs.DecryptToAsync(blobId, buffer, cancellationToken);
        var bytes = buffer.ToArray();
        try
        {
            return await TextExtractor.ExtractAsync(bytes, mediaType, cancellationToken);
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    private static async Task LinkAsync(ByteOracleDbContext context, Guid fileId, Guid recordId, CancellationToken cancellationToken)
    {
        var attachType = await AttachTypeIdAsync(context, cancellationToken);
        if (await context.Relationships.AnyAsync(r => r.TypeId == attachType && r.SourceId == fileId && r.TargetId == recordId, cancellationToken))
        {
            return;
        }

        context.Relationships.Add(new Relationship(fileId, recordId, attachType) { Confidence = 100 });
        var titles = await context.Objects.Where(o => o.Id == fileId || o.Id == recordId).ToDictionaryAsync(o => o.Id, o => o.Title, cancellationToken);
        context.Activity.Add(new ActivityEntry(ActivityAction.FileAttached, recordId, $"{titles.GetValueOrDefault(fileId)} → {titles.GetValueOrDefault(recordId)}"));
    }

    private static Task<Guid> AttachTypeIdAsync(ByteOracleDbContext context, CancellationToken cancellationToken) =>
        context.RelationshipTypes.Where(t => t.Key == RelationshipKeys.AttachedTo).Select(t => t.Id).FirstAsync(cancellationToken);

    private static async Task<Dictionary<Guid, int>> AttachmentCountsAsync(ByteOracleDbContext context, Guid attachType, IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var set = ids.ToList();
        return await context.Relationships.AsNoTracking()
            .Where(r => r.TypeId == attachType && set.Contains(r.SourceId))
            .GroupBy(r => r.SourceId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
    }

    private async Task<FileListItem> ItemAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var context = database.CreateContext();
        var file = await context.Files.AsNoTracking().Include(f => f.Tags).FirstAsync(f => f.Id == id, cancellationToken);
        var counts = await AttachmentCountsAsync(context, await AttachTypeIdAsync(context, cancellationToken), [id], cancellationToken);
        return ToItem(file, counts.GetValueOrDefault(id));
    }

    private static FileListItem ToItem(StoredFile f, int attachments) => new(
        f.Id, f.RefCode, f.Title, f.OriginalName, f.MediaType, MediaTypes.Categorize(f.MediaType), f.SizeBytes,
        RecordSupport.TagInfos(f.Tags), attachments, f.ExtractedText.Length > 0, f.IsArchived, f.CreatedAtUtc);

    private static string TitleFrom(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName).Replace('_', ' ').Trim();
        stem = stem.Length == 0 ? fileName : stem;
        return stem.Length > RecordSupport.MaxTitle ? stem[..RecordSupport.MaxTitle] : stem;
    }
}
