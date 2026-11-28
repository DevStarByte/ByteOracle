using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Desktop.Views;
using ByteOracle.Infrastructure;
using ByteOracle.Infrastructure.Vault;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace ByteOracle.Desktop;

public sealed class App : Avalonia.Application
{
    private ServiceProvider? _services;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var platform = new WindowPlatformServices();
            var notifier = new WindowNotifier();
            _services = ConfigureServices(platform, notifier);

            var settings = _services.GetRequiredService<AppSettings>();
            settings.Load();
            Loc.Instance.Culture = Loc.Resolve(settings.Data.Language);
            MotionPreference.Reduced = settings.Data.ReduceMotion;

            _ = _services.GetRequiredService<AutoLockService>();
            _ = _services.GetRequiredService<TempFiles>(); // clears decrypted copies left by a crash
            var window = new MainWindow(settings, _services.GetRequiredService<AutoLockService>(), _services.GetRequiredService<EditSessions>())
            {
                DataContext = _services.GetRequiredService<MainWindowViewModel>(),
            };
            platform.Attach(window);
            notifier.Attach(window);
            desktop.MainWindow = window;
            // Every way out locks the vault first (wipes keys and decrypted copies, writes the final activity entry).
            // The window locks when it closes; these cover the app exiting by other routes.
            var vault = _services.GetRequiredService<IVaultService>();
            desktop.ShutdownRequested += (_, _) => vault.Lock();
            desktop.Exit += (_, _) =>
            {
                vault.Lock();
                _signals?.Dispose();
                _services.Dispose();
            };
            AppDomain.CurrentDomain.ProcessExit += (_, _) => vault.Lock();
            _signals = ExitSignals.Register(window, vault);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private ExitSignals? _signals;

    internal static ServiceProvider ConfigureServices(IPlatformServices platform, INotifier notifier, Action<VaultCryptoOptions>? crypto = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddSerilog(dispose: false));
        services.AddByteOracleInfrastructure(crypto);
        services.AddSingleton(platform);
        services.AddSingleton(notifier);
        services.AddSingleton<AppSettings>();
        services.AddSingleton<AutoLockService>();
        services.AddSingleton<EditSessions>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<RecordNavigator>();
        services.AddSingleton<LockScreenIntent>();
        services.AddSingleton<FileImporter>();
        services.AddSingleton<TempFiles>();
        services.AddSingleton<MediaCache>();
        services.AddSingleton<VideoEngine>();
        services.AddSingleton<MediaViewerService>();
        services.AddSingleton<AttachmentsFactory>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddTransient<LockViewModel>();
        services.AddTransient<ShellViewModel>();
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<EntityTypesViewModel>();
        services.AddTransient<DossiersViewModel>();
        services.AddTransient<EntitiesViewModel>();
        services.AddTransient<SearchViewModel>();
        services.AddTransient<NetworkViewModel>();
        services.AddTransient<TimelineViewModel>();
        services.AddTransient<MapViewModel>();
        services.AddTransient<DocumentsViewModel>();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
