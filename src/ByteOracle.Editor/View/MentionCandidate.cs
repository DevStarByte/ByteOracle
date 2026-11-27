using Avalonia.Media;

namespace ByteOracle.Editor.View;

/// <summary>A record offered in the @-mention list.</summary>
public sealed record MentionCandidate(Guid Id, string Label, string Detail, Color? Color = null);

/// <summary>Looks up records for a typed @-query. Supplied by the host application.</summary>
public delegate Task<IReadOnlyList<MentionCandidate>> MentionProvider(string query, CancellationToken cancellationToken);
