using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using CtiCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Data.Sqlite;

if (args is ["--version"])
{
    Console.WriteLine($"CTI Core preview / {RuntimeInformation.FrameworkDescription} / {RuntimeInformation.ProcessArchitecture}");
    return;
}
if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(CoreOptions.Usage);
    return;
}
var settings = CoreOptions.Parse(args);
using var transport = FeedClient.CreateTransport();
using var http = new HttpClient(transport);
var gemini = GeminiSettings.Read(Environment.GetEnvironmentVariable("CTI_GEMINI_API_KEY"),
    Environment.GetEnvironmentVariable("CTI_GEMINI_MODEL"));
using var aiHttp = new HttpClient(FeedClient.CreateTransport());
await using var app = CoreApp.Create(settings, http,
    summaryClient: gemini is not null ? new GeminiSummaryClient(aiHttp, gemini) : null, sessionTransport: aiHttp);
if (settings.OpenBrowser)
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo
            {
                FileName = $"http://127.0.0.1:{settings.Port}/",
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            app.Logger.LogWarning("Tarayıcı açılamadı. Bu penceredeki yerel CTI adresini tarayıcıya yazabilirsin.");
        }
    });
}
await app.RunAsync();

namespace CtiCore
{
    internal sealed record CoreOptions(int Port, string DataDirectory, bool OpenBrowser = false)
    {
        internal const string Usage = "Usage: [--port 8091] [--data-dir PATH] [--open-browser] | --version | --help";

        internal static CoreOptions Parse(string[] args)
        {
            const int defaultPort = 8091;
            int port = defaultPort;
            string? data = null;
            bool openBrowser = false;
            for (int i = 0; i < args.Length; i++)
            {
                string option = args[i];
                if (option == "--open-browser")
                {
                    openBrowser = true;
                    continue;
                }
                if (i + 1 == args.Length)
                    throw new ArgumentException(Usage);
                string value = args[++i];
                if (option == "--port" && int.TryParse(value, out var parsedPort) && parsedPort is >= 1024 and <= 65535)
                    port = parsedPort;
                else if (option == "--data-dir" && !string.IsNullOrWhiteSpace(value) && !value.StartsWith("--", StringComparison.Ordinal))
                    data = Path.GetFullPath(value);
                else
                    throw new ArgumentException(Usage);
            }
            if (data is null)
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrWhiteSpace(local))
                    throw new InvalidOperationException("Specify --data-dir for this account.");
                data = Path.Combine(local, "Emecworks", "CTI-Core");
            }
            return new CoreOptions(port, data, openBrowser);
        }
    }

    internal static class CoreApp
    {
        private const string LegacyAntiforgeryCookie = "Emecworks.CtiCore.Antiforgery";

        public static WebApplication Create(CoreOptions options, HttpClient publisher,
            TimeProvider? clock = null, TimeSpan? pollInterval = null, GeminiSummaryClient? summaryClient = null,
            HttpClient? sessionTransport = null)
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
            // Search terms belong to the local UI, not routine request-start logs.
            builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
            builder.WebHost.ConfigureKestrel(k =>
            {
                k.AddServerHeader = false;
                k.Limits.MaxRequestBodySize = 8192;
                k.Listen(IPAddress.Loopback, options.Port);
            });
            // Keys are process-local. A previous process's cookie must not be handed to its successor for decryption.
            string cookiePrefix = $"{LegacyAntiforgeryCookie}.{options.Port}.";
            string cookieName = cookiePrefix + Guid.NewGuid().ToString("N");
            builder.Services.AddAntiforgery(o =>
            {
                o.Cookie.Name = cookieName;
                o.Cookie.Path = "/";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.IsEssential = true;
                o.Cookie.SecurePolicy = CookieSecurePolicy.None; // This preview uses loopback HTTP only.
            });
            builder.Services.AddDataProtection().AddKeyManagementOptions(o => o.XmlRepository = new MemoryKeyRepository());
            builder.Services.AddSingleton(new ArticleStore(options.DataDirectory));
            builder.Services.AddSingleton(new FeedClient(publisher));
            builder.Services.AddSingleton(clock ?? TimeProvider.System);
            builder.Services.AddSingleton<CollectionCoordinator>();
            builder.Services.AddSingleton(sp => new SummaryCoordinator(sp.GetRequiredService<ArticleStore>(),
                summaryClient, sp.GetRequiredService<TimeProvider>(), sessionTransport));
            builder.Services.AddHostedService(sp => new AutomaticCollector(
                sp.GetRequiredService<CollectionCoordinator>(), pollInterval ?? TimeSpan.FromMinutes(1)));
            var app = builder.Build();

            app.Use(async (ctx, next) =>
            {
                string expected = Origin(ctx);
                if (!string.Equals(ctx.Request.Host.Value, expected["http://".Length..], StringComparison.Ordinal)
                    || !IPAddress.Loopback.Equals(ctx.Connection.RemoteIpAddress))
                {
                    ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }
                ctx.Response.Headers["Cache-Control"] = "no-cache, no-store";
                ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
                ctx.Response.Headers["Referrer-Policy"] = "same-origin";
                ctx.Response.Headers["Content-Security-Policy"] =
                    "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'";
                await next(ctx);
            });

            app.MapGet("/", (HttpContext ctx, IAntiforgery antiforgery, ArticleStore store, SummaryCoordinator summaries) =>
            {
                var values = ctx.Request.Query;
                var chosenView = values["view"];
                if (!NewsQuery.TryRead(values["filter"], values["q"], values["page"], values["category"], out var query)
                    || chosenView.Count > 1 || (chosenView.Count == 1 && chosenView[0] is not ("news" or "sources" or "settings")))
                    return Results.BadRequest();
                foreach (var name in ctx.Request.Cookies.Keys)
                {
                    if (name == LegacyAntiforgeryCookie || (name != cookieName
                        && name.StartsWith(cookiePrefix, StringComparison.Ordinal)
                        && Guid.TryParseExact(name.AsSpan(cookiePrefix.Length), "N", out _)))
                        ctx.Response.Cookies.Delete(name, new CookieOptions { Path = "/", SameSite = SameSiteMode.Strict, HttpOnly = true });
                }
                var token = antiforgery.GetAndStoreTokens(ctx);
                var status = ctx.Request.Query["status"].ToString();
                var message = status switch
                {
                    "busy" => "Bu kaynağın haberleri zaten getiriliyor. Biraz sonra tekrar dene.",
                    "failed" => "Kaynak şu anda okunamadı. Kayıtlı haberlerin duruyor.",
                    "storage" => "Değişiklik kaydedilemedi. Biraz sonra tekrar dene.",
                    "saved" => "Toplama ayarları kaydedildi.",
                    "disabled" => "Kaynak kapalı. Haber getirmek için önce kaynağı aç.",
                    "changed" => "Toplama sırasında ayarlar değişti. Bu denemenin sonucu kaydedilmedi.",
                    _ => int.TryParse(status, out int n) && n is >= 0 and <= FeedClient.MaximumItems
                        ? n == 0 ? "Yeni haber yok. Aynı haberler tekrar eklenmedi." : $"{n} yeni haber eklendi."
                        : null
                };
                try
                {
                    var notice = FeedSource.Find(ctx.Request.Query["source"].ToString());
                    if (notice is not null && !NewsCategories.Includes(query.Category, notice.Category)) notice = null;
                    var sources = FeedSource.Catalog.Where(source => NewsCategories.Includes(query.Category, source.Category))
                        .Select(source => (source, store.ReadSource(source))).ToArray();
                    string view = chosenView.Count == 1 ? chosenView[0]! : notice is not null ? "sources" : "news";
                    var appearanceMessage = values["appearance"].ToString() switch
                    {
                        "saved" => "Menü tercihi kaydedildi.",
                        "reset" => "Varsayılan yazı geri yüklendi.",
                        "storage" => "Görünüm tercihi kaydedilemedi. Tekrar dene.",
                        _ => null
                    };
                    var summaryMessage = values["ai"].ToString() switch
                    {
                        "saved" => "Türkçe AI özeti yerel olarak kaydedildi.",
                        "disabled" => "AI özeti kapalı. Haber toplama ve arama çalışmaya devam eder.",
                        "unavailable" => "Bu haber için özetlenecek bir RSS açıklaması bulunamadı.",
                        "limited" => "Gemini kullanım sınırına ulaşıldı. Daha sonra tekrar dene.",
                        "key" => "Gemini erişimi reddedildi. API anahtarının ve proje izinlerinin geçerli olduğundan emin ol.",
                        "busy" => "Bir AI özeti zaten hazırlanıyor. Biraz sonra tekrar dene.",
                        "storage" => "AI özeti yerel veritabanına kaydedilemedi.",
                        "reset" => "Veriler sıfırlandığı için bu özet kaydedilmedi.",
                        "failed" => "Gemini’den kullanılabilir bir özet alınamadı. Haber kaydı değişmedi.",
                        _ => null
                    };
                    var aiSettingsMessage = values["ai-settings"].ToString() switch
                    {
                        "configured" => "Anahtar bu oturum için ayarlandı. Google’a henüz istek gönderilmedi.",
                        "disconnected" => "Bu oturumda AI kapatıldı. Önceki özetlerin duruyor.",
                        "invalid" => "API anahtarının biçimi geçersiz. Önceki ayar değişmedi.",
                        "external" => "Bu bağlantı Ayarlar’dan değiştirilemiyor.",
                        _ => null
                    };
                    return Results.Content(Dashboard.Render(store.ReadNews(query), sources, token, notice, message, query,
                        summaries.Enabled, summaryMessage, view, store.ReadAppearance(), appearanceMessage,
                        summaries.CanConfigure, aiSettingsMessage, values["reset"].ToString() switch
                        {
                            "done" => "Yerel veriler silindi ve varsayılan ayarlar geri yüklendi.",
                            "busy" => "Bir AI özeti hazırlanıyor. Bitince yeniden dene; veri silinmedi.",
                            "storage" => "Sıfırlama tamamlanamadı. Veri silinmedi.",
                            _ => null
                        }),
                        "text/html; charset=utf-8");
                }
                catch (SqliteException)
                {
                    return Results.Text("Kayıtlı haberler şu anda okunamadı.", statusCode: 503);
                }
            });

            app.MapPost("/refresh", async (HttpContext ctx, IAntiforgery antiforgery, CollectionCoordinator collection) =>
            {
                if (await ReadSourceForm(ctx, antiforgery) is not { } submitted)
                    return Results.BadRequest();
                return SeeOther(ctx, submitted.Source, submitted.Query,
                    await collection.Refresh(submitted.Source, automatic: false, ctx.RequestAborted));
            });

            app.MapPost("/settings/source", async (HttpContext ctx, IAntiforgery antiforgery, ArticleStore store) =>
            {
                if (await ReadSourceForm(ctx, antiforgery) is not { } submitted
                    || !ReadCheckbox(submitted.Form, "enabled", out var enabled)
                    || !ReadCheckbox(submitted.Form, "automatic", out var automatic))
                    return Results.BadRequest();
                try
                {
                    store.SetCollectionPolicy(submitted.Source, enabled, automatic);
                    return SeeOther(ctx, submitted.Source, submitted.Query, "saved");
                }
                catch (SqliteException)
                {
                    app.Logger.LogWarning("Could not save local CTI collection settings.");
                    return SeeOther(ctx, submitted.Source, submitted.Query, "storage");
                }
            });
            app.MapPost("/settings/appearance", async (HttpContext ctx, IAntiforgery antiforgery, ArticleStore store) =>
            {
                var form = await ReadProtectedForm(ctx, antiforgery);
                if (form is null || form["mode"].Count != 1 || form["mode"][0] is not ("save" or "reset")
                    || !NewsQuery.TryRead(form["filter"], form["q"], form["page"], form["category"], out var query))
                    return Results.BadRequest();

                string status = form["mode"][0] == "reset" ? "reset" : "saved";
                var appearance = AppearanceSettings.Default;
                if (status == "saved")
                {
                    if (!ReadCheckbox(form, "visible", out bool visible) || form["label"].Count != 1
                        || !AppearanceSettings.TryNormalize(form["label"].ToString(), out string label))
                        return Results.BadRequest();
                    appearance = new(visible, label);
                }
                try { store.SaveAppearance(appearance); }
                catch (SqliteException)
                {
                    app.Logger.LogWarning("Could not save local CTI appearance settings.");
                    status = "storage";
                }
                KeyValuePair<string, string?>[] notice = [new("view", "settings"), new("appearance", status)];
                ctx.Response.Headers.Location = "/" + QueryString.Create(notice.Concat(query.Parameters())) + "#settings-heading";
                return Results.StatusCode(StatusCodes.Status303SeeOther);
            });
            app.MapPost("/settings/ai", async (HttpContext ctx, IAntiforgery antiforgery, SummaryCoordinator summaries) =>
            {
                var form = await ReadProtectedForm(ctx, antiforgery);
                if (form is null || form["mode"].Count != 1 || form["mode"][0] is not ("connect" or "disconnect")
                    || !NewsQuery.TryRead(form["filter"], form["q"], form["page"], form["category"], out var query))
                    return Results.BadRequest();
                var mode = form["mode"][0]!;
                var keys = form["apiKey"];
                if ((mode == "connect" && (keys.Count != 1 || keys[0] is not { Length: <= GeminiSettings.MaximumApiKeyLength }))
                    || (mode == "disconnect" && keys.Count != 0))
                    return Results.BadRequest();
                string status = summaries.Configure(mode, keys.Count == 1 ? keys[0] : null);
                KeyValuePair<string, string?>[] notice = [new("view", "settings"), new("ai-settings", status)];
                ctx.Response.Headers.Location = "/" + QueryString.Create(notice.Concat(query.Parameters())) + "#ai-settings-heading";
                return Results.StatusCode(StatusCodes.Status303SeeOther);
            });
            app.MapPost("/settings/reset", async (HttpContext ctx, IAntiforgery antiforgery, SummaryCoordinator summaries) =>
            {
                var form = await ReadProtectedForm(ctx, antiforgery);
                if (form is null || form["confirm"].Count != 1 || form["confirm"][0] != "SIFIRLA")
                    return Results.BadRequest();
                ctx.Response.Headers.Location = "/?view=settings&reset=" + summaries.ResetLocalData() + "#reset-heading";
                return Results.StatusCode(StatusCodes.Status303SeeOther);
            });
            app.MapPost("/summary", async (HttpContext ctx, IAntiforgery antiforgery, SummaryCoordinator summaries) =>
            {
                var form = await ReadProtectedForm(ctx, antiforgery);
                if (form is null || form["article"].Count != 1
                    || form["article"][0] is not { Length: > 0 and <= 2048 } url || url.Any(char.IsControl)
                    || !NewsQuery.TryRead(form["filter"], form["q"], form["page"], form["category"], out var query))
                    return Results.BadRequest();
                string status = await summaries.Create(url, ctx.RequestAborted);
                KeyValuePair<string, string?>[] notice = [new("ai", status)];
                string target = status == "saved" ? Dashboard.ArticleAnchor(url) : "articles-heading";
                ctx.Response.Headers.Location = "/" + QueryString.Create(notice.Concat(query.Parameters())) + "#" + target;
                return Results.StatusCode(StatusCodes.Status303SeeOther);
            });
            return app;
        }

        private static async Task<(FeedSource Source, IFormCollection Form, NewsQuery Query)?> ReadSourceForm(
            HttpContext ctx, IAntiforgery antiforgery)
        {
            var form = await ReadProtectedForm(ctx, antiforgery);
            return form is not null && form["source"].Count == 1 && FeedSource.Find(form["source"][0]) is { } source
                && NewsQuery.TryRead(form["filter"], form["q"], form["page"], form["category"], out var query)
                && NewsCategories.Includes(query.Category, source.Category) ? (source, form, query) : null;
        }

        private static async Task<IFormCollection?> ReadProtectedForm(HttpContext ctx, IAntiforgery antiforgery)
        {
            if (!string.Equals(ctx.Request.Headers.Origin.ToString(), Origin(ctx), StringComparison.Ordinal)
                || ctx.Request.ContentType?.Split(';')[0] != "application/x-www-form-urlencoded")
                return null;
            try
            {
                await antiforgery.ValidateRequestAsync(ctx);
                return await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            }
            catch (AntiforgeryValidationException) { return null; }
            catch (InvalidDataException) { return null; }
        }

        private static bool ReadCheckbox(IFormCollection form, string name, out bool value)
        {
            var values = form[name];
            value = values.Count == 1 && values[0] == "on";
            return values.Count == 0 || value;
        }

        private static string Origin(HttpContext ctx) => $"http://127.0.0.1:{ctx.Connection.LocalPort}";

        private static IResult SeeOther(HttpContext ctx, FeedSource source, NewsQuery query, string status)
        {
            string id = Uri.EscapeDataString(source.Id);
            KeyValuePair<string, string?>[] notice = [new("source", source.Id), new("status", status)];
            ctx.Response.Headers.Location = "/" + QueryString.Create(notice.Concat(query.Parameters())) + "#source-" + id;
            return Results.StatusCode(StatusCodes.Status303SeeOther);
        }

        // Forms expire when the preview process restarts; no keys go into a shared user profile.
        private sealed class MemoryKeyRepository : IXmlRepository
        {
            private readonly List<XElement> keys = [];
            public IReadOnlyCollection<XElement> GetAllElements()
            {
                lock (keys) return keys.Select(key => new XElement(key)).ToArray();
            }

            public void StoreElement(XElement element, string friendlyName)
            {
                lock (keys) keys.Add(new XElement(element));
            }
        }
    }
}
