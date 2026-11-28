using System.Collections.Frozen;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ByteOracle.Desktop.Controls;

/// <summary>
/// Glyph from the bundled Lucide icon font (ISC licence). Use the icon's Lucide name:
/// <c>&lt;c:Icon Kind="lock" Size="16" /&gt;</c>.
/// </summary>
public sealed class Icon : TextBlock
{
    public static readonly StyledProperty<string?> KindProperty =
        AvaloniaProperty.Register<Icon, string?>(nameof(Kind));

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<Icon, double>(nameof(Size), 16);

    private static readonly FontFamily IconFamily = new("avares://ByteOracle/Assets/Fonts/lucide.ttf#lucide");

    private static readonly FrozenDictionary<string, char> Glyphs = new Dictionary<string, char>(StringComparer.Ordinal)
    {
        ["layout-dashboard"] = '', ["folder-open"] = '', ["folder"] = '', ["users"] = '',
        ["user"] = '', ["building-2"] = '', ["map-pin"] = '', ["network"] = '',
        ["share-2"] = '', ["files"] = '', ["file-text"] = '', ["search"] = '',
        ["settings"] = '', ["lock"] = '', ["lock-keyhole"] = '', ["unlock"] = '',
        ["shield"] = '', ["shield-check"] = '', ["key-round"] = '', ["plus"] = '',
        ["x"] = '', ["copy"] = '', ["chevron-right"] = '', ["chevron-down"] = '',
        ["command"] = '', ["eye"] = '', ["eye-off"] = '', ["activity"] = '',
        ["tag"] = '', ["clock"] = '', ["languages"] = '', ["circle-alert"] = '',
        ["check"] = '', ["hard-drive"] = '', ["database"] = '', ["fingerprint"] = '',
        ["scan-eye"] = '', ["radar"] = '', ["globe"] = '', ["layers"] = '',
        ["briefcase"] = '', ["boxes"] = '', ["arrow-right"] = '', ["log-out"] = '',
        ["info"] = '', ["triangle-alert"] = '',
        ["heading"] = '\ue384', ["pilcrow"] = '\ue3a3', ["list"] = '\ue106', ["list-ordered"] = '\ue1d1', ["list-checks"] = '\ue1d0', ["quote"] = '\ue239', ["bold"] = '\ue05d', ["italic"] = '\ue0fb', ["underline"] = '\ue19a', ["strikethrough"] = '\ue177', ["code"] = '\ue093', ["highlighter"] = '\ue0f4', ["link"] = '\ue102', ["undo-2"] = '\ue2a1', ["redo-2"] = '\ue2a0', ["pin"] = '\ue259', ["pin-off"] = '\ue2b6', ["archive"] = '\ue041', ["archive-restore"] = '\ue2cd', ["trash-2"] = '\ue18e', ["file-plus"] = '\ue0c9', ["user-plus"] = '\ue1a2', ["filter"] = '\ue0dc', ["calendar"] = '\ue063', ["hash"] = '\ue0ef', ["ellipsis-vertical"] = '\ue0b7', ["maximize-2"] = '\ue113', ["minus"] = '\ue11c', ["image"] = '\ue0f6', ["external-link"] = '\ue0b9', ["download"] = '\ue0b2', ["upload"] = '\ue19e', ["paperclip"] = '\ue12d', ["chevron-left"] = '\ue06e', ["file-up"] = '\ue32a', ["list-x"] = '\ue240',
        ["film"] = '\ue0d0', ["play"] = '\ue13c', ["pause"] = '\ue12e', ["volume-2"] = '\ue1ab', ["volume-x"] = '\ue1ac', ["star"] = '\ue176',
        ["circle-play"] = '\ue080', ["image-off"] = '\ue1c0', ["images"] = '\ue5c4', ["square-user"] = '\ue465',
        ["anchor"] = '\ue03f', ["arrow-down"] = '\ue042', ["arrow-up"] = '\ue04a', ["banknote"] = '\ue052', ["bike"] = '\ue1d2', ["bookmark"] = '\ue060', ["bus"] = '\ue1d4', ["calendar-days"] = '\ue2b9', ["camera"] = '\ue064', ["car"] = '\ue1d5', ["circle-dot"] = '\ue345', ["crosshair"] = '\ue0ac', ["crown"] = '\ue1d6', ["flag"] = '\ue0d1', ["gem"] = '\ue242', ["grip-vertical"] = '\ue0eb', ["history"] = '\ue1f5', ["image-plus"] = '\ue1f7', ["landmark"] = '\ue23a', ["laptop"] = '\ue1cd', ["list-filter"] = '\ue460', ["locate"] = '\ue1da', ["mail"] = '\ue10f', ["map"] = '\ue110', ["map-pinned"] = '\ue53d', ["milestone"] = '\ue298', ["package"] = '\ue129', ["pencil"] = '\ue1f9', ["pill"] = '\ue3bd', ["plane"] = '\ue1de', ["route"] = '\ue53e', ["save"] = '\ue14d', ["server"] = '\ue153', ["ship"] = '\ue3ba', ["skull"] = '\ue221', ["sliders-horizontal"] = '\ue29a', ["smartphone"] = '\ue163', ["swords"] = '\ue2b4', ["syringe"] = '\ue2f2', ["table"] = '\ue17d', ["target"] = '\ue180', ["timer"] = '\ue1e0', ["train-front"] = '\ue506', ["truck"] = '\ue194', ["wallet"] = '\ue204',
    }.ToFrozenDictionary(StringComparer.Ordinal);

    static Icon()
    {
        KindProperty.Changed.AddClassHandler<Icon>((icon, _) => icon.Text = Resolve(icon.Kind));
        SizeProperty.Changed.AddClassHandler<Icon>((icon, _) => icon.FontSize = icon.Size);
    }

    public Icon()
    {
        FontFamily = IconFamily;
        FontSize = Size;
        LineHeight = double.NaN;
        TextAlignment = TextAlignment.Center;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
    }

    public string? Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public static bool Exists(string kind) => Glyphs.ContainsKey(kind);

    /// <summary>The icon-font character for <paramref name="kind"/> (for custom-drawn controls).</summary>
    public static string GlyphFor(string? kind) => Resolve(kind);

    private static string Resolve(string? kind) =>
        kind is not null && Glyphs.TryGetValue(kind, out var glyph) ? glyph.ToString() : string.Empty;
}
