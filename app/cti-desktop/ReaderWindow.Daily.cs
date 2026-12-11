using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CtiCore;

namespace CtiDesktop;

internal sealed partial class ReaderWindow
{
    private static readonly TimeSpan DueCheckInterval = TimeSpan.FromMinutes(30);
    private readonly TimeProvider collectionClock;
    private readonly DesktopDailyCollector dailyCollector;
    private Task? dailyLoop;

    internal void StartDailyCollection()
    {
        if (dailyLoop is not null) return;
        var token = collectionLifetime.Token;
        dailyLoop = Task.Run(() => RunDailyCollection(token));
    }

    private async Task RunDailyCollection(CancellationToken token)
    {
        using var timer = new PeriodicTimer(DueCheckInterval);
        try
        {
            do
            {
                var updated = await CollectDailyOnce(token);
                if (updated.Count != 0)
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (token.IsCancellationRequested) return;
                        foreach (var source in updated) sourceNotices.Remove(source.Id);
                        if (section == Section.Sources || (section == Section.News && page == 1))
                            Render(preserveScroll: true);
                    }, DispatcherPriority.Background);
            }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (token.IsCancellationRequested) { }
    }

    private Task<IReadOnlyList<FeedSource>> CollectDailyOnce(CancellationToken token) => dailyCollector.RunOnce(token);

    internal async Task<bool> CheckDailyFixture(DesktopFixture fixture)
    {
        var source = FeedSource.BleepingComputer;
        var token = collectionLifetime.Token;
        // Make the other fixture publisher manual, so the synthetic transport only serves the selected publisher.
        store.SetCollectionPolicy(FeedSource.Microsoft, enabled: true, automatic: false);
        var before = fixture.FeedRequestCount;
        ShowSection(Section.Sources);

        CheckBox Option() => ((StackPanel)stories.Children.OfType<Border>().Single(b => Equals(b.Tag, source.Id)).Child!)
            .Children.OfType<CheckBox>().Single();
        void Toggle(bool value)
        {
            var option = Option();
            option.IsChecked = value;
            option.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        if (Option().IsEnabled || (await CollectDailyOnce(token)).Count != 0) return false;
        ChangeSource(source);
        if (!Option().IsEnabled || Option().IsChecked == true || (await CollectDailyOnce(token)).Count != 0
            || fixture.FeedRequestCount != before) return false;
        Toggle(true);
        fixture.Clock.Advance(TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59));
        if (!store.ReadSource(source).Automatic || (await CollectDailyOnce(token)).Count != 0 || fixture.FeedRequestCount != before)
            return false;
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        using (var otherProcess = store.TryLockDesktopCollection())
        {
            if (otherProcess is null || (await CollectDailyOnce(token)).Count != 0 || fixture.FeedRequestCount != before) return false;
        }
        if ((await CollectDailyOnce(token)).Count != 1 || (await CollectDailyOnce(token)).Count != 0
            || fixture.FeedRequestCount != before + 1) return false;

        fixture.FailNextFeed = true;
        fixture.Clock.Advance(TimeSpan.FromDays(1));
        if ((await CollectDailyOnce(token)).Count != 1 || store.ReadSource(source).LastAttemptSucceeded != false
            || (await CollectDailyOnce(token)).Count != 0 || fixture.FeedRequestCount != before + 2) return false;
        Toggle(false);
        fixture.Clock.Advance(TimeSpan.FromDays(1));
        return (await CollectDailyOnce(token)).Count == 0 && fixture.FeedRequestCount == before + 2
            && !store.ReadSource(source).Automatic;
    }
}
