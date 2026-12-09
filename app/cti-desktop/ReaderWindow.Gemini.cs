using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using CtiCore;

namespace CtiDesktop;

internal sealed partial class ReaderWindow
{
    private readonly SummaryCoordinator summaries;
    private CancellationTokenSource? summaryRequest;
    private readonly TextBox apiKeyInput = new()
    {
        PasswordChar = '●', PlaceholderText = "Gemini API anahtarı", MaxLength = GeminiSettings.MaximumApiKeyLength,
        IsUndoEnabled = false
    };
    private readonly TextBlock geminiState = Label("");
    private readonly Button connectGemini = new() { Content = "Bu oturum için etkinleştir" };
    private readonly Button disconnectGemini = new() { Content = "Kapat" };

    private Border GeminiCard()
    {
        AutomationProperties.SetName(apiKeyInput, "Gemini API anahtarı");
        connectGemini.Click += (_, _) => ConfigureGemini("connect");
        disconnectGemini.Click += (_, _) => ConfigureGemini("disconnect");
        return Card(Label("Türkçe AI özeti · Gemini", 17, bold: true),
            Label("İsteğe bağlıdır. Yalnız bir haberde özet düğmesine bastığında başlığı ve RSS açıklaması Gemini’ye gönderilir. Kota veya ücret uygulanabilir."),
            Label("Anahtar diske kaydedilmez ve uygulama kapanınca unutulur."),
            geminiState, apiKeyInput, ActionRow(connectGemini, disconnectGemini));
    }

    private void UpdateGeminiControls()
    {
        geminiState.Text = summaries.Enabled ? "Gemini bu oturum için açık." : "Gemini kapalı.";
        disconnectGemini.IsEnabled = summaries.Enabled;
    }

    private void ConfigureGemini(string mode)
    {
        var result = summaries.Configure(mode, mode == "connect" ? apiKeyInput.Text : null);
        apiKeyInput.Text = "";
        if (result is "configured" or "disconnected") summaryRequest?.Cancel();
        UpdateGeminiControls();
        status.Text = result switch
        {
            "configured" => "Gemini etkin. Anahtar ancak ilk özet isteğinde doğrulanır.",
            "disconnected" => "Gemini kapatıldı ve anahtar unutuldu. Kayıtlı özetler duruyor.",
            _ => "API anahtarının biçimi geçersiz. Önceki ayar değişmedi."
        };
    }

    private async Task Summarize(string url, Button button)
    {
        if (summaryRequest is not null || !summaries.Enabled) return;
        using var request = new CancellationTokenSource();
        summaryRequest = request;
        button.IsEnabled = false;
        status.Text = "Türkçe özet hazırlanıyor…";
        string? result = null;
        try { result = await summaries.Create(url, request.Token); }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally { summaryRequest = null; }
        if (section != Section.News || !IsVisible) return;
        Render(preserveScroll: true);
        if (result is not null)
            status.Text = result switch
            {
                "saved" => "Türkçe özet haber kartına eklendi.",
                "limited" => "Gemini kota sınırına ulaştı. Daha sonra tekrar dene.",
                "key" => "Gemini anahtarı kabul edilmedi. Ayarlar’dan kontrol et.",
                "unavailable" => "Bu haberde özet için yeterli RSS açıklaması yok.",
                "storage" => "Özet yerel arşive kaydedilemedi.",
                "reset" => "Arşiv değiştiği için özet kaydedilmedi.",
                _ => "Türkçe özet alınamadı. Biraz sonra tekrar dene."
            };
    }

    internal async Task<bool> CheckGeminiFixture(DesktopFixture fixture)
    {
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        if (summaries.Enabled || fixture.RequestCount != 0) return false;
        apiKeyInput.Text = "hatali anahtar";
        Click(connectGemini);
        if (summaries.Enabled || fixture.RequestCount != 0 || !string.IsNullOrEmpty(apiKeyInput.Text)) return false;
        apiKeyInput.Text = DesktopFixture.FakeKey;
        Click(connectGemini);
        if (!summaries.Enabled || fixture.RequestCount != 0 || !string.IsNullOrEmpty(apiKeyInput.Text)) return false;
        Click(newsButton);
        var story = (StackPanel)((Border)stories.Children[0]).Child!;
        var button = story.Children.OfType<Button>().Single(b => Equals(b.Content, "Türkçe özet oluştur"));
        // Use the same async handler path as the card button, with the mock transport.
        await Summarize(store.ReadNews(new(null, "", 1)).Articles[0].Url, button);
        if (fixture.RequestCount != 1 || store.ReadNews(new(null, "", 1)).Articles[0].TurkishSummary != DesktopFixture.FakeSummary
            || !((StackPanel)((Border)stories.Children[0]).Child!).Children.OfType<TextBlock>().Any(t => t.Text == DesktopFixture.FakeSummary))
            return false;
        Click(settingsButton);
        Click(disconnectGemini);
        Click(newsButton);
        return !summaries.Enabled && fixture.RequestCount == 1
            && store.ReadNews(new(null, "", 1)).Articles[0].TurkishSummary == DesktopFixture.FakeSummary
            && stories.Children.OfType<Border>().SelectMany(c => ((StackPanel)c.Child!).Children).OfType<Button>()
                .All(b => !Equals(b.Content, "Türkçe özet oluştur"));
    }
}
