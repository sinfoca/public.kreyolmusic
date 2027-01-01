using System.Security.Cryptography;
using KreyolMusic.Core.Email;
using KreyolMusic.Core.Radio;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace KreyolMusic.Tests.Integration;

/// <summary>Runs integration tests only when KREYOL_TEST_DB points at a disposable Postgres
/// database (see README). They never touch production.</summary>
public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(KreyolWebFactory.ConnectionString))
            Skip = "Set KREYOL_TEST_DB to a disposable Postgres database to run integration tests.";
    }
}

public sealed class CapturingEmailSender : IEmailSender
{
    public List<EmailMessage> Sent { get; } = [];

    /// <summary>Makes every send fail, like an email service that refuses the message.</summary>
    public bool Refuse { get; set; }

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (Refuse) throw new InvalidOperationException("Email could not be sent (Resend 403).");
        lock (Sent) Sent.Add(message);
        return Task.CompletedTask;
    }

    public string LastCodeFor(string email)
    {
        lock (Sent)
        {
            var msg = Sent.Last(m => m.To == email);
            return System.Text.RegularExpressions.Regex.Match(msg.Text, @"\b\d{6}\b").Value;
        }
    }
}

/// <summary>Finds places from a fixed list instead of calling OpenStreetMap; remembers what it was asked.</summary>
public sealed class FakeGeocoder : KreyolMusic.Core.Market.IGeocoder
{
    public Dictionary<string, KreyolMusic.Core.Market.GeoPoint> Places { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Asked { get; } = [];

    public Task<KreyolMusic.Core.Market.GeoPoint?> FindAsync(string? address, string? city, string countryCode,
        CancellationToken ct = default)
    {
        var key = $"{address}|{city}|{countryCode}";
        lock (Asked) Asked.Add(key);
        return Task.FromResult(Places.TryGetValue(key, out var p) ? p : null);
    }
}

/// <summary>Stands in for Supabase Auth: the seeded admin accounts and their passwords.</summary>
public sealed class FakePasswordAuth : KreyolMusic.Core.Admin.IPasswordAuth
{
    public Dictionary<string, (string Password, Guid Id)> Accounts { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["owner@example.com"] = ("owner-pass-1", Guid.Parse("00000000-0000-0000-0000-000000000001")),
        ["editor@example.com"] = ("editor-pass-1", Guid.Parse("00000000-0000-0000-0000-000000000006")),
        ["joel@example.com"] = ("joel-pass-1", Guid.Parse("00000000-0000-0000-0000-000000000002")),
    };
    public bool Down { get; set; }

    public Task<KreyolMusic.Core.Admin.AuthAccount?> CheckAsync(string email, string password, CancellationToken ct = default)
    {
        if (Down) throw new HttpRequestException("Supabase Auth answered 503.");
        return Task.FromResult(Accounts.TryGetValue(email, out var a) && a.Password == password
            ? new KreyolMusic.Core.Admin.AuthAccount(a.Id, email.ToLowerInvariant()) : null);
    }
}

/// <summary>Stands in for Supabase Storage: remembers uploaded article images.</summary>
public sealed class FakeArticleImages : KreyolMusic.Core.Admin.IArticleImageStore
{
    public List<(string Path, string Type, int Bytes)> Uploaded { get; } = [];

    public Task<string> UploadAsync(byte[] bytes, string contentType, string folder = "img", CancellationToken ct = default)
    {
        var path = $"kreyolmusic/{folder}/test-{Uploaded.Count + 1}.{(contentType == "image/png" ? "png" : "jpg")}";
        lock (Uploaded) Uploaded.Add((path, contentType, bytes.Length));
        return Task.FromResult(path);
    }

    public string PublicUrl(string path) => "https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/" + path;
}

public sealed class KreyolWebFactory : WebApplicationFactory<Program>
{
    public static string? ConnectionString => Environment.GetEnvironmentVariable("KREYOL_TEST_DB");

    // Every test class starts its own copy of the site, and each copy watches its files with inotify.
    // Linux allows 128 inotify instances per user by default, which the suite can run past
    // ("The configured user limit (128) on the number of inotify instances has been reached").
    // Polling uses none, and tests never edit files while running.
    static KreyolWebFactory() => Environment.SetEnvironmentVariable("DOTNET_USE_POLLING_FILE_WATCHER", "true");

    public CapturingEmailSender Email { get; } = new();
    public FakeGeocoder Geocoder { get; } = new();
    public FakePasswordAuth Passwords { get; } = new();
    public FakeArticleImages ArticleImages { get; } = new();
    public FakeRadioStatus Radio { get; } = new();
    public FakeTranslator Translator { get; } = new();
    public FakeQuizWriter QuizWriter { get; } = new();
    public FakeStripe Stripe { get; } = new();
    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Kreyol", ConnectionString);
        builder.UseSetting("Fans:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        builder.UseSetting("Fans:CodePepper", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        builder.UseSetting("Fans:AuthRequestsPerMinute", "1000");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<IEmailSender>(Email);
            s.AddSingleton<KreyolMusic.Core.Market.IGeocoder>(Geocoder);
            s.AddSingleton<KreyolMusic.Core.Admin.IPasswordAuth>(Passwords);
            s.AddSingleton<KreyolMusic.Core.Admin.IArticleImageStore>(ArticleImages);
            s.AddSingleton<TimeProvider>(Time);
            s.AddSingleton<IRadioStatusSource>(Radio);
            s.AddSingleton<KreyolMusic.Core.Translation.ITranslator>(Translator);
            s.AddSingleton<KreyolMusic.Core.Quiz.IQuizWriter>(QuizWriter);
            s.AddSingleton<KreyolMusic.Core.Credits.IPackPayments>(Stripe.Payments);
        });
    }

    /// <summary>Recreates the test tables and seed rows.</summary>
    public static async Task ResetDatabaseAsync()
    {
        var root = AppContext.BaseDirectory;
        var sql = string.Join("\n",
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "test_public_schema.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "001_public_functions.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "002_search_functions.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "003_radio_functions.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "004_about_functions.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "005_show_functions.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "006_contributor_functions.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "007_culture_functions.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "008_music_search_functions.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "009_hero_functions.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "010_hero_filler.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "001_fans_schema.sql")),
            // 039 gives this one more column, which 003 can't take back.
            "drop function if exists fans.fn_public_social_moderation_list(text, integer); drop table if exists fans.member_action;",
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "002_social.sql")),
            // 041 adds these, and gives the three functions one more column, which 029 can't take back.
            "drop trigger if exists comment_changed on fans.comment; drop trigger if exists thread_changed on fans.thread; drop trigger if exists reaction_added on fans.reaction;",
            "drop table if exists fans.fan_report, fans.notification, fans.fan_page, fans.fan_block, fans.fan_follow;",
            "drop function if exists fans.fn_public_email_pref_get(uuid), fans.fn_public_email_pref_by_key(uuid), fans.fn_public_email_setting_get(timestamptz);",
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "003_functions.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "004_market.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "005_follow.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "006_business.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "007_business_city.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "008_business_map.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "009_member_location.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "010_member_profile.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "011_member_business.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "012_admin.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "013_admin_articles.sql")),
            // 034 gives these more columns, which 014, 016 and 020 can't take back.
            "drop function if exists fans.fn_public_admin_article_item(bigint, text); drop function if exists fans.fn_public_admin_event_item(bigint, text);",
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "014_admin_article_editor.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "015_admin_dashboard.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "016_admin_events.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "017_admin_event_health.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "018_admin_music.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "019_admin_profile.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "020_member_events.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "021_ways_to_buy.sql")),
            "drop table if exists fans.weekly_question; drop table if exists fans.topic cascade; alter table fans.thread drop column if exists topic_key;",
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "022_thread_topics.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "023_playlists.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "024_event_place_going.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "025_polls.sql")),
            "drop table if exists fans.credit_promotion, fans.credit_plan, fans.credit_entry, fans.credit_order, fans.credit_account, fans.credit_pack, fans.credit_service, fans.credit_setting cascade;",
            "drop view if exists fans.contest_full cascade; drop table if exists fans.contest_delivery, fans.contest_winner, fans.contest_entry, fans.contest_prize, fans.contest, fans.contest_image cascade;",
            "drop table if exists fans.email_setting, fans.email_sent, fans.email_consent, fans.email_pref, fans.alert_item, fans.site_follow cascade;",
            "drop table if exists fans.quiz_source, fans.quiz_answer, fans.quiz_question cascade;",
            "drop table if exists fans.store_private_file, fans.store_trust_event, fans.store_notice, fans.store_report, fans.store_review, fans.store_badge_request, fans.store_badge cascade; drop trigger if exists store_badge_pause on fans.store;",
            "truncate fans.poll_vote, fans.poll_option, fans.playlist_track, fans.playlist, fans.event_going, fans.event_place, fans.member_event, fans.member_photo, fans.store_photo, fans.business_price, fans.artist_follow, fans.store_click, fans.store, fans.reaction, fans.comment, fans.thread, fans.audit_log, fans.refresh_token, fans.login_code, fans.member, fans.article_view restart identity;",
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "test_seed.sql")),
            // After the seed: it looks up the food articles' subcategories.
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "026_related_question.sql")),
            "drop table if exists fans.translation, fans.translation_spend, fans.translation_setting cascade;",
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "027_translation.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "028_admin_moderators.sql")),
            // After the seed: what is there already isn't new.
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "029_alerts.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "030_credits.sql")),
            // Comments and reactions on playlists.
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "031_playlist_comments.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "032_playlist_copy.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "033_contests.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "034_admin_hero_end.sql")),
            "drop table if exists fans.short_link_day, fans.short_link;",
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "035_short_links.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "036_quiz.sql")),
            "drop table if exists fans.admin_link, fans.admin_security;",
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "037_admin_security.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "038_business_trust.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "039_fan_moderation.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "040_contest_extra_rules.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "041_fan_connections.sql")),
            await File.ReadAllTextAsync(Path.Combine(root, "Database", "042_poll_translation.sql")));
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = true,
        BaseAddress = new Uri("http://localhost"),
    });
}

/// <summary>Stands in for the Shoutcast status page (tests never reach the network).</summary>
public sealed class FakeRadioStatus : IRadioStatusSource
{
    public RadioStatus Status { get; set; } = new(true, "Djet-X - Te Extrano", 3);
    public int Calls { get; private set; }

    public Task<RadioStatus> GetAsync(CancellationToken ct = default)
    {
        Calls++;
        return Task.FromResult(Status);
    }
}

/// <summary>Stands in for Stripe's API (tests never reach the network): the real client, talking to this.</summary>
public sealed class FakeStripe : HttpMessageHandler
{
    public const string WebhookSecret = "whsec_test";
    public List<(string Path, string Body)> Asked { get; } = [];
    public string CheckoutJson { get; set; } = "{}";
    public bool Down { get; set; }
    public KreyolMusic.Core.Credits.StripePayments Payments { get; }

    public FakeStripe() => Payments = new(new HttpClient(this) { BaseAddress = new Uri("https://stripe.test/") },
        new() { SecretKey = "sk_test_fake", WebhookSecret = WebhookSecret });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Asked.Add((request.RequestUri!.AbsolutePath, request.Content is null ? "" : Uri.UnescapeDataString(await request.Content.ReadAsStringAsync(ct))));
        if (Down) return new(System.Net.HttpStatusCode.InternalServerError) { Content = new StringContent("{\"error\":{\"type\":\"api_error\"}}") };
        return new(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(request.Method == HttpMethod.Post ? "{\"url\":\"https://checkout.stripe.com/c/pay/cs_test_1\"}" : CheckoutJson),
        };
    }
}
