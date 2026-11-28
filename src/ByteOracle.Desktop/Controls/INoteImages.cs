using Avalonia.Media;
using ByteOracle.Desktop.ViewModels.Records;

namespace ByteOracle.Desktop.Controls;

/// <summary>Pictures a record's notes can show: its attached images, loaded from the vault on demand.</summary>
public interface INoteImages
{
    /// <summary>Attached images offered in the "insert image" menu.</summary>
    IEnumerable<MediaItem> NoteImageChoices { get; }

    /// <summary>Lets the user pick an image file, attaches it to the record and returns it (or null).</summary>
    Task<MediaItem?> AttachImageForNotesAsync();

    /// <summary>Decodes an image file for display in the notes (null if it cannot be shown).</summary>
    Task<IImage?> LoadNoteImageAsync(Guid fileId);

    /// <summary>Opens an image from the notes in the media viewer.</summary>
    Task OpenNoteImageAsync(Guid fileId);
}
