using System.Text;
using Avalonia.Headless.XUnit;
using ByteOracle.Application.Files;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Desktop.Views;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Crypto;
using Microsoft.Extensions.DependencyInjection;
using static ByteOracle.Desktop.Tests.DocumentsTests;

namespace ByteOracle.Desktop.Tests;

/// <summary>Photos and videos on profiles: gallery, profile photo, viewer, in-app playback, cleanup on lock.</summary>
public sealed class MediaTests
{
    private const string Password = "correct horse battery staple";

    private static byte[] SampleVideo => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "sample.webm"));

    [AvaloniaFact]
    public async Task People_get_a_gallery_a_profile_photo_and_an_in_app_viewer()
    {
        using var services = App.ConfigureServices(new FilePlatform(), new TestNotifier(), o => o.FixedParameters = KdfParameters.Testing);
        var settings = services.GetRequiredService<AppSettings>();
        settings.Load();
        settings.Data.RecentVaults.Clear();
        var main = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow(settings, services.GetRequiredService<AutoLockService>(), services.GetRequiredService<EditSessions>())
        {
            DataContext = main, Width = 1440, Height = 900,
        };
        window.Show();
        var vault = services.GetRequiredService<IVaultService>();
        await vault.CreateAsync(Path.Combine(TestEnvironment.Home, "media-" + Guid.NewGuid().ToString("N")), "Media", Password);
        Pump();

        var entities = services.GetRequiredService<IEntityService>();
        var types = await entities.ListTypesAsync();
        var hale = await entities.CreateAsync(new EntityInput("Viktor Hale", "Logistics broker", types[0].Id, Sensitivity.Restricted, [], "", ""));
        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Entities");
        var page = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        await page.OpenAsync(hale.Id);
        Pump();

        // Photo, video and a note in one drop: media goes to the gallery, the first photo becomes the profile photo.
        var attachments = page.Detail!.Attachments!;
        await attachments.AttachAsync(
        [
            Picked("cctv_0312.png", RenderPng()),
            Picked("pier41-night.webm", SampleVideo),
            Picked("notes.txt", Encoding.UTF8.GetBytes("Seen at pier 41.")),
        ]);
        Pump();
        Assert.Equal(2, attachments.Media.Count);
        Assert.Single(attachments.Files);
        var photo = attachments.Media.Single(m => m.IsImage);
        var video = attachments.Media.Single(m => m.IsVideo);
        Assert.NotNull(photo.Thumbnail);
        if (services.GetRequiredService<VideoEngine>().IsAvailable)
        {
            // Videos get a still decoded by VLC in memory; the capture player is released afterwards.
            Assert.Equal(MediaCache.ThumbnailWidth, video.Thumbnail!.PixelSize.Width);
            Assert.Equal(0, services.GetRequiredService<VideoEngine>().ActiveCount);
        }

        Assert.True(photo.IsProfile);
        Assert.Equal(photo.Id, page.Detail.ProfileImageId);
        Assert.True(page.Detail.HasPortrait);
        Assert.NotNull(page.Rows.Single(r => r.Id == hale.Id).Portrait);
        Assert.Equal(photo.Id, (await entities.GetAsync(hale.Id))!.ProfileImageId);
        Snap(window, "24-entity-media");

        // Clicking the portrait opens the viewer on the photo.
        var viewerService = services.GetRequiredService<MediaViewerService>();
        await page.Detail.OpenPortraitCommand.ExecuteAsync(null);
        Pump();
        var viewer = viewerService.Current!;
        Assert.True(viewer.ShowImage);
        Assert.Equal(photo.Id, viewer.Current!.Id);
        Assert.EndsWith("/ 2", viewer.Counter, StringComparison.Ordinal);
        Assert.True(viewer.CanRemoveProfile);
        Snap(window, "25-media-viewer-photo");

        // Next: the video plays inside the app, decrypted on the fly.
        await viewer.NextCommand.ExecuteAsync(null);
        Pump();
        Assert.True(viewer.IsVideo);
        Assert.False(viewer.CanSetProfile); // videos cannot be profile photos
        var engine = services.GetRequiredService<VideoEngine>();
        if (engine.IsAvailable)
        {
            var playback = viewer.Playback!;
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (playback.Frame is null && !playback.HasError && DateTime.UtcNow < deadline)
            {
                await Task.Delay(40);
                Pump();
            }

            Assert.False(playback.HasError);
            Assert.Equal(320, playback.Frame!.PixelSize.Width);
            Assert.Equal(320, playback.Frame!.PixelSize.Width);
            Assert.Equal(180, playback.Frame.PixelSize.Height);
            playback.Pause();
            Snap(window, "26-media-viewer-video");
            Assert.Equal(1, engine.ActiveCount);
        }
        else
        {
            Assert.True(viewer.PlayerUnavailable);
        }

        // Previous goes back to the photo (wrapping around) and releases the player.
        await viewer.PreviousCommand.ExecuteAsync(null);
        Pump();
        Assert.True(viewer.ShowImage);
        Assert.Equal(0, engine.ActiveCount);

        // Removing the profile photo from the viewer updates the profile.
        await viewer.RemoveProfileCommand.ExecuteAsync(null);
        Pump();
        Assert.Null(page.Detail.ProfileImageId);
        Assert.False(page.Detail.HasPortrait);
        Assert.True(viewer.CanSetProfile);
        await viewer.SetProfileCommand.ExecuteAsync(null);
        Pump();
        Assert.Equal(photo.Id, page.Detail.ProfileImageId);
        viewer.CloseCommand.Execute(null);
        Assert.False(viewerService.IsOpen);

        // The network shows the photo on the person's node.
        var network = services.GetRequiredService<IRelationshipService>();
        var graph = await network.GetGraphAsync(new GraphQuery(hale.Id, 1, null, true, true));
        Assert.Equal(photo.Id, graph.Nodes.Single(n => n.Id == hale.Id).ProfileImageId);
        shell.Navigate("Graph");
        var graphPage = Assert.IsType<NetworkViewModel>(shell.CurrentPage);
        await graphPage.ActivateAsync();
        var nodeDeadline = DateTime.UtcNow.AddSeconds(5);
        while (graphPage.Nodes.SingleOrDefault(n => n.Id == hale.Id)?.Image is null && DateTime.UtcNow < nodeDeadline)
        {
            await Task.Delay(20);
            Pump();
        }

        Assert.NotNull(graphPage.Nodes.Single(n => n.Id == hale.Id).Image);
        await Task.Delay(1200); // let the layout settle
        Snap(window, "28-network-photo");

        // Documents page: videos get the same player.
        shell.Navigate("Files");
        var docs = Assert.IsType<DocumentsViewModel>(shell.CurrentPage);
        await docs.OpenAsync(video.Id);
        Pump();
        Assert.Contains(docs.Filters, f => f.Category == FileCategory.Video && f.Count == 1);
        if (engine.IsAvailable)
        {
            Assert.True(docs.Detail!.IsVideo);
            Assert.NotNull(docs.Detail.Playback);
            Snap(window, "27-documents-video");
        }

        // Re-open the viewer with a playing video, then lock: everything decrypted is released.
        shell.Navigate("Entities");
        await page.OpenAsync(hale.Id);
        await page.Detail!.Attachments!.OpenMediaAsync(video.Id);
        Pump();
        Assert.True(viewerService.IsOpen);
        var cache = services.GetRequiredService<MediaCache>();
        Assert.True(cache.Count > 0);

        vault.Lock();
        Pump();
        Assert.False(viewerService.IsOpen);
        Assert.Equal(0, engine.ActiveCount);
        Assert.Equal(0, cache.Count);
        window.Close();
    }
}
