using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using CtiCore;

namespace CtiDesktop;

internal static class Program
{
    [STAThread]
    internal static int Main(string[] args)
    {
        if (OperatingSystem.IsWindows())
        {
            if (args is ["--verify-windows-scheduler"]) return WindowsScheduledRefresh.VerifyScheduler();
            if (args is ["--background-refresh" or "--startup-enable" or "--startup-disable" or "--startup-remove"])
            {
                try
                {
                    var startup = WindowsScheduledRefresh.ForInstalledApp();
                    if (args[0] == "--background-refresh") return startup.IsEnabled() ? DesktopDailyCollector.RunBackground() : 0;
                    if (args[0] == "--startup-remove") startup.Remove();
                    else startup.SetPreference(args[0] == "--startup-enable");
                    return 0;
                }
                catch (Exception ex) when (WindowsScheduledRefresh.IsExpectedFailure(ex)) { return 1; }
            }
        }
        if (args.Length != 0 && args is not ["--smoke-test"]) return 2;
        return AppBuilder.Configure<DesktopApp>().UsePlatformDetect()
            .StartWithClassicDesktopLifetime(args);
    }
}

internal sealed class DesktopApp : Application
{
    internal static WindowIcon LoadIcon()
    {
        using var image = AssetLoader.Open(new Uri("avares://CtiDesktop/Assets/cti.png"));
        return new WindowIcon(image);
    }

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (desktop.Args is ["--smoke-test"])
            {
                // The smoke test must never open the profile's real database.
                var fixture = new DesktopFixture();
                desktop.Exit += (_, _) => fixture.Dispose();
                var window = new ReaderWindow(fixture.OpenArchive(), fixture.Transport, fixture.FeedTransport, fixture.Clock);
                desktop.MainWindow = window;
                window.Opened += async (_, _) =>
                {
                    bool passed;
                    try
                    {
                        passed = window.CheckFixture() && await window.CheckGeminiFixture(fixture)
                            && await window.CheckSourceFixture(fixture) && await window.CheckDailyFixture(fixture)
                            && await window.CheckResetFixture() && await window.CheckTopicsFixture(fixture);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"Desktop smoke test failed: {ex.GetType().Name}");
                        passed = false;
                    }
                    desktop.Shutdown(passed ? 0 : 1);
                };
            }
            else
            {
                ArticleStore? store = null;
                try { store = new ArticleStore(CoreOptions.Parse([]).DataDirectory, enableDesktopTopicsForNewArchive: true); }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    desktop.MainWindow = new Avalonia.Controls.Window
                    {
                        Title = "CTI",
                        Icon = LoadIcon(),
                        Width = 510,
                        Height = 170,
                        Content = new Avalonia.Controls.TextBlock
                        {
                            Margin = new Thickness(24),
                            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                            Text = "Haber arşivi açılamadı. Bir başka CTI penceresi çalışıyorsa kapatıp tekrar dene. CTI dosyalarını silmene gerek yok."
                        }
                    };
                }
                if (store is not null)
                {
                    var transport = new HttpClient(FeedClient.CreateTransport());
                    var feedTransport = new HttpClient(FeedClient.CreateTransport());
                    desktop.Exit += (_, _) => transport.Dispose();
                    desktop.Exit += (_, _) => feedTransport.Dispose();
                    var window = new ReaderWindow(store, transport, feedTransport);
                    desktop.MainWindow = window;
                    window.Opened += async (_, _) =>
                    {
                        await window.OfferInitialTopics();
                        if (window.IsVisible) window.StartDailyCollection();
                    };
                }
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
