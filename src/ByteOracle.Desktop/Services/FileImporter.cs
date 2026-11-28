using ByteOracle.Application.Files;
using ByteOracle.Desktop.Localization;

namespace ByteOracle.Desktop.Services;

/// <summary>Imports picked or dropped files and reports the outcome in plain language.</summary>
public sealed class FileImporter(IFileService files, INotifier notifier)
{
    public async Task<IReadOnlyList<FileListItem>> ImportAsync(IReadOnlyList<PickedFile> picked, Guid? attachTo = null)
    {
        var imported = new List<FileListItem>();
        var duplicates = 0;
        foreach (var file in picked)
        {
            try
            {
                await using var stream = await file.OpenReadAsync();
                var result = await files.ImportAsync(stream, file.Name, attachTo);
                imported.Add(result.File);
                duplicates += result.WasDuplicate ? 1 : 0;
            }
            catch (FileTooLargeException)
            {
                notifier.Error(Loc.Get("Files.TooLarge"), Loc.Format("Files.TooLargeBody", file.Name, FileLimits.MaxImportBytes / (1024 * 1024)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notifier.Error(Loc.Get("Files.ImportFailed"), $"{file.Name}: {ex.Message}");
            }
        }

        var added = imported.Count - duplicates;
        if (added > 0)
        {
            notifier.Success(Loc.Format(added == 1 ? "Files.AddedOne" : "Files.Added", added), Loc.Get("Files.AddedBody"));
        }

        if (duplicates > 0)
        {
            notifier.Info(Loc.Format("Files.Duplicates", duplicates), Loc.Get("Files.DuplicatesBody"));
        }

        return imported;
    }
}
