using System.Text.RegularExpressions;
using System.Xml.Linq;
using ByteOracle.Desktop.Controls;

namespace ByteOracle.Desktop.Tests;

public sealed partial class LocalizationTests
{
    private static readonly string DesktopDir = FindDesktopProject();

    [Fact]
    public void English_and_German_have_identical_keys()
    {
        var en = Keys("Strings.resx");
        var de = Keys("Strings.de.resx");
        Assert.Empty(en.Except(de));
        Assert.Empty(de.Except(en));
    }

    [Fact]
    public void German_strings_are_not_empty()
    {
        var doc = XDocument.Load(Path.Combine(DesktopDir, "Localization", "Strings.de.resx"));
        var empty = doc.Root!.Elements("data").Where(d => string.IsNullOrWhiteSpace(d.Element("value")?.Value)).Select(d => (string)d.Attribute("name")!);
        Assert.Empty(empty);
    }

    [Fact]
    public void Every_key_used_in_xaml_and_code_exists()
    {
        var known = Keys("Strings.resx");
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in SourceFiles("*.axaml"))
        {
            foreach (Match m in XamlKey().Matches(File.ReadAllText(file)))
            {
                used.Add(m.Groups[1].Value);
            }
        }

        foreach (var file in SourceFiles("*.cs"))
        {
            foreach (Match m in CodeKey().Matches(File.ReadAllText(file)))
            {
                used.Add(m.Groups[1].Value);
            }
        }

        Assert.NotEmpty(used);
        Assert.Empty(used.Except(known));
    }

    [Fact]
    public void Every_icon_used_in_xaml_exists()
    {
        var missing = SourceFiles("*.axaml")
            .SelectMany(f => IconKind().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Where(k => !k.StartsWith('{') && !Icon.Exists(k))
            .Distinct()
            .ToList();
        Assert.Empty(missing);
    }

    private static HashSet<string> Keys(string file) =>
        XDocument.Load(Path.Combine(DesktopDir, "Localization", file)).Root!
            .Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> SourceFiles(string pattern) =>
        Directory.EnumerateFiles(DesktopDir, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string FindDesktopProject()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ByteOracle.slnx")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("Solution root not found"), "src", "ByteOracle.Desktop");
    }

    [GeneratedRegex(@"\{l:Tr ([A-Za-z0-9.]+)\}")]
    private static partial Regex XamlKey();

    // Literal keys only: Loc.Get("X.Y") / Loc.Format("X.Y", ...). Interpolated keys are covered by the flow test.
    [GeneratedRegex(@"Loc\.(?:Get|Format)\(""([A-Za-z0-9.]+)""")]
    private static partial Regex CodeKey();

    [GeneratedRegex(@"Kind=""([^""]+)""")]
    private static partial Regex IconKind();
}
