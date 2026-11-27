using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using ByteOracle.Desktop;

[assembly: AvaloniaTestApplication(typeof(ByteOracle.Desktop.Tests.TestAppBuilder))]

namespace ByteOracle.Desktop.Tests;

public static class TestAppBuilder
{
    /// <summary>Real Skia rendering (not headless drawing) so frames can be captured as screenshots.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont();
}

internal static class TestEnvironment
{
    public static string Home { get; } = Path.Combine(Path.GetTempPath(), "byteoracle-desktop-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Redirects all app state away from the real user profile before anything reads AppPaths.</summary>
    [ModuleInitializer]
    internal static void Init() => Environment.SetEnvironmentVariable("BYTEORACLE_HOME", Home);
}
