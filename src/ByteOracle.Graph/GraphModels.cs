using Avalonia.Media;

namespace ByteOracle.Graph;

public enum GraphNodeShape
{
    /// <summary>Entities: circle with a type icon.</summary>
    Circle,

    /// <summary>Dossiers: chamfered square.</summary>
    Chamfered,
}

/// <summary>
/// A node to draw. <see cref="Glyph"/> is a single icon-font character (optional); <see cref="Image"/> (optional)
/// replaces the glyph with a picture cropped to the node's shape, e.g. a profile photo.
/// </summary>
public sealed record GraphNodeModel(Guid Id, string Label, string Subtitle, GraphNodeShape Shape, Color Color, string? Glyph = null, bool IsMuted = false, IImage? Image = null);

/// <summary>An edge to draw. Labels are shown when either endpoint is hovered or selected.</summary>
public sealed record GraphEdgeModel(Guid Id, Guid SourceId, Guid TargetId, string Label, Color Color, int Confidence, bool IsDirected, bool IsDashed);
