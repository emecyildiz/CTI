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
        if (args.Length != 0 && args is not ["--smoke-test"]) return 2;
        return AppBuilder.Configure<DesktopApp>().UsePlatformDetect()
            .StartWithClassicDesktopLifetime(args);
    }
}

internal sealed class DesktopApp : Application
{
    internal static Stream OpenIcon() => AssetLoader.Open(new Uri("avares://CtiDesktop/Assets/cti.png"));

    internal static WindowIcon LoadIcon()
    {
        using var image = OpenIcon();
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
                var window = new ReaderWindow(fixture.OpenArchive());
                desktop.MainWindow = window;
                window.Opened += (_, _) => desktop.Shutdown(window.CheckFixture() ? 0 : 1);
            }
            else
            {
                ArticleStore? store = null;
                try { store = new ArticleStore(CoreOptions.Parse([]).DataDirectory); }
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
                if (store is not null) desktop.MainWindow = new ReaderWindow(store);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
