using KreyolMusic.Core.Market;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Threading.RateLimiting;
using Ganss.Xss;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Email;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Quiz;
using KreyolMusic.Core.Radio;
using KreyolMusic.Core.Social;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.WebHost.ConfigureKestrel(k => k.AddServerHeader = false);

// ---- Configuration ----------------------------------------------------------------------
builder.Services.Configure<FanOptions>(config.GetSection(FanOptions.Section));
builder.Services.Configure<SocialOptions>(config.GetSection(SocialOptions.Section));
builder.Services.Configure<ResendOptions>(config.GetSection(ResendOptions.Section));
var storage = config.GetSection(StorageOptions.Section).Get<StorageOptions>() ?? new StorageOptions();
builder.Services.AddSingleton(storage);
var radio = config.GetSection(RadioOptions.Section).Get<RadioOptions>() ?? new RadioOptions();
builder.Services.AddSingleton(radio);
builder.Services.AddSingleton(config.GetSection(AdsOptions.Section).Get<AdsOptions>() ?? new AdsOptions());
builder.Services.AddSingleton(config.GetSection(ShopOptions.Section).Get<ShopOptions>() ?? new ShopOptions());
builder.Services.AddSingleton(config.GetSection(AboutOptions.Section).Get<AboutOptions>() ?? new AboutOptions());
builder.Services.AddSingleton(TimeProvider.System);

// ---- Data ---------------------------------------------------------------------------------
// One pooled data source. Use a dedicated, least-privilege database role (database/README.md).
builder.Services.AddSingleton(_ =>
{
    var cs = config.GetConnectionString("Kreyol")
             ?? throw new InvalidOperationException("ConnectionStrings:Kreyol is not set.");
    return new NpgsqlDataSourceBuilder(KreyolMusic.Core.Data.DatabasePool.Limit(cs)) { Name = "kreyolmusic-web" }.Build();
});
builder.Services.AddSingleton<IContentRepository, NpgsqlContentRepository>();
builder.Services.AddSingleton<IEventRepository, NpgsqlEventRepository>();
builder.Services.AddSingleton<IHeroRepository, NpgsqlHeroRepository>();
builder.Services.AddSingleton<IArtistRepository, NpgsqlArtistRepository>();
builder.Services.AddSingleton<IMusicRepository, NpgsqlMusicRepository>();
builder.Services.AddSingleton<ISitemapSource, NpgsqlSitemapSource>();
builder.Services.AddSingleton<Sitemaps>();
builder.Services.AddSingleton<IFanStore, NpgsqlFanStore>();
builder.Services.AddSingleton<ISocialStore, NpgsqlSocialStore>();
builder.Services.AddScoped<SocialService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CurrentFan>();
builder.Services.AddScoped<SocialBlockLoader>();
builder.Services.AddSingleton<IFanConnectionStore, NpgsqlFanConnectionStore>();
builder.Services.AddScoped<FanBell>();
builder.Services.AddSingleton<PendingPosts>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<SiteRegistry>();
builder.Services.AddSingleton<NewsCategories>();
builder.Services.AddSingleton<ReleaseCatalog>();
builder.Services.AddSingleton<SongCatalog>();
builder.Services.AddSingleton<StoryCatalog>();
builder.Services.AddSingleton<HomeStories>();
builder.Services.AddSingleton<MoreLikeThis>();
builder.Services.AddSingleton<IRadioShowRepository, NpgsqlRadioShowRepository>();
builder.Services.AddSingleton<IAboutRepository, NpgsqlAboutRepository>();
builder.Services.AddSingleton<IShowRepository, NpgsqlShowRepository>();
builder.Services.AddSingleton<IContributorRepository, NpgsqlContributorRepository>();
builder.Services.AddSingleton<ICultureRepository, NpgsqlCultureRepository>();
builder.Services.AddSingleton<IStoreRepository, NpgsqlStoreRepository>();
builder.Services.AddSingleton<ITrustStore, NpgsqlTrustStore>();
builder.Services.AddScoped<TrustEmails>();
builder.Services.AddScoped<TrustDesk>();
builder.Services.AddSingleton<BusinessCatalog>();
builder.Services.AddSingleton<KreyolMusic.Core.Follow.IFollowRepository, KreyolMusic.Core.Follow.NpgsqlFollowRepository>();
builder.Services.AddSingleton<KreyolMusic.Core.Playlists.IPlaylistStore, KreyolMusic.Core.Playlists.NpgsqlPlaylistStore>();
builder.Services.AddScoped<MarketService>();
// Map pins for businesses: found from their address with OpenStreetMap's Nominatim when saved.
// Set Geocoding:Enabled=false to turn it off (owners can still place their pin by hand).
if (config.GetValue("Geocoding:Enabled", true))
    builder.Services.AddHttpClient<IGeocoder, NominatimGeocoder>(c =>
    {
        c.BaseAddress = new Uri("https://nominatim.openstreetmap.org/");
        c.Timeout = TimeSpan.FromSeconds(6);
        c.DefaultRequestHeaders.UserAgent.ParseAdd("KreyolMusic/1.0 (+https://kreyolmusic.com)");
    });
else
    builder.Services.AddSingleton<IGeocoder, NoGeocoder>();
builder.Services.AddHttpClient<IRadioStatusSource, ShoutcastStatusSource>(c => c.Timeout = TimeSpan.FromSeconds(4));

// ---- Email --------------------------------------------------------------------------------
if (!string.IsNullOrWhiteSpace(config["Resend:ApiKey"]))
{
    builder.Services.AddHttpClient<IEmailSender, ResendEmailSender>(c =>
    {
        c.BaseAddress = new Uri("https://api.resend.com/");
        c.Timeout = TimeSpan.FromSeconds(15);
    });
}
else if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<IEmailSender, LogEmailSender>();
}
else
{
    throw new InvalidOperationException("Resend:ApiKey is required outside Development.");
}

// ---- Fan login ----------------------------------------------------------------------------
builder.Services.AddSingleton<FanTokenService>();
builder.Services.AddScoped<FanAuthService>();
builder.Services.AddSingleton<FanCookies>();
builder.Services.AddAuthentication(FanAuthenticationHandler.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, FanAuthenticationHandler>(
        FanAuthenticationHandler.SchemeName, null)
    // Admin portal (/admin): its own 8-hour session cookie, sent only to /admin.
    .AddCookie(AdminAuth.SchemeName, o =>
    {
        o.Cookie.Name = "km_admin";
        o.Cookie.Path = "/admin";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = false;
        o.LoginPath = "/admin/sign-in";
        o.AccessDeniedPath = "/admin";
        o.ReturnUrlParameter = "returnUrl";
        o.Events.OnValidatePrincipal = AdminAuth.ValidateAsync;
    })
    // Between an admin's password and their authenticator code. It opens no admin page.
    .AddCookie(AdminAuth.StepScheme, o =>
    {
        o.Cookie.Name = "km_admin_step";
        o.Cookie.Path = "/admin";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        o.ExpireTimeSpan = TimeSpan.FromMinutes(10);
        o.SlidingExpiration = false;
    });
builder.Services.AddAuthorization(o => o.AddPolicy(AdminAuth.Policy, p => p
    .AddAuthenticationSchemes(AdminAuth.SchemeName).RequireAuthenticatedUser()));

// ---- Admin portal ---------------------------------------------------------------------------
// Admins sign in with their account on the current kreyolmusic.com admin (Supabase Auth).
builder.Services.AddSingleton<KreyolMusic.Core.Admin.IAdminStore, KreyolMusic.Core.Admin.NpgsqlAdminStore>();
builder.Services.AddSingleton<KreyolMusic.Core.Admin.IArticleViews, KreyolMusic.Core.Admin.NpgsqlArticleViews>();
builder.Services.AddScoped<KreyolMusic.Core.Admin.AdminService>();
builder.Services.AddSingleton<KreyolMusic.Core.Admin.IAdminSecurityStore, KreyolMusic.Core.Admin.NpgsqlAdminSecurityStore>();
builder.Services.AddScoped<KreyolMusic.Core.Admin.AdminSecurityService>();
builder.Services.AddSingleton<KreyolMusic.Core.Admin.ICatalogAdminStore, KreyolMusic.Core.Admin.NpgsqlCatalogAdminStore>();
builder.Services.AddSingleton<KreyolMusic.Core.Admin.IProfileAdminStore, KreyolMusic.Core.Admin.NpgsqlProfileAdminStore>();
builder.Services.AddSingleton<KreyolMusic.Core.Admin.IModeratorStore, KreyolMusic.Core.Admin.NpgsqlModeratorStore>();
builder.Services.AddScoped<KreyolMusic.Core.Admin.ModeratorService>();
builder.Services.AddSingleton<KreyolMusic.Core.Admin.IFanAccountStore, KreyolMusic.Core.Admin.NpgsqlFanAccountStore>();
builder.Services.AddScoped<FanDesk>();
builder.Services.AddScoped<KreyolMusic.Core.Admin.CatalogAdminService>();
builder.Services.AddScoped<KreyolMusic.Core.Admin.ProfileAdminService>();
builder.Services.AddSingleton<KreyolMusic.Core.Fans.IMemberEventStore, KreyolMusic.Core.Fans.NpgsqlMemberEventStore>();
builder.Services.AddScoped<KreyolMusic.Core.Fans.MemberEventService>();
builder.Services.AddSingleton<IEventGoingStore, NpgsqlEventGoingStore>();
builder.Services.AddSingleton<EmailLinks>();
builder.Services.AddScoped<EventReminders>();
// Off in Development, where emails only go to the log: a reminder counted as sent there would never reach the fan.
if (config.GetValue("Reminders:Enabled", !builder.Environment.IsDevelopment()))
    builder.Services.AddHostedService<EventReminderWorker>();
// Alerts and the weekly email. The worker also notes what is new for the account page, so it runs even while an owner
// keeps the emails off at /admin/emails. Off in Development, like the reminders.
builder.Services.AddSingleton<KreyolMusic.Core.Alerts.IAlertStore, KreyolMusic.Core.Alerts.NpgsqlAlertStore>();
builder.Services.AddScoped<FanEmails>();
if (config.GetValue("FanEmails:Enabled", !builder.Environment.IsDevelopment()))
    builder.Services.AddHostedService<FanEmailWorker>();
// Contests: the worker draws the winners once a contest closes. Off in Development; opening the contest in the admin draws it too.
builder.Services.AddSingleton<IContestStore, NpgsqlContestStore>();
builder.Services.AddScoped<ContestService>();
builder.Services.AddScoped<ContestEmails>();
if (config.GetValue("Contests:DrawEnabled", !builder.Environment.IsDevelopment()))
    builder.Services.AddHostedService<ContestDrawWorker>();
// Short links for QR codes (/go/{code}), made at /admin/qr-codes.
builder.Services.AddSingleton<KreyolMusic.Core.Links.IShortLinkStore, KreyolMusic.Core.Links.NpgsqlShortLinkStore>();
builder.Services.AddScoped<KreyolMusic.Core.Links.ShortLinkService>();
builder.Services.AddSingleton<ShortLinkPages>();
builder.Services.AddScoped<CurrentAdmin>();
builder.Services.AddScoped<AdminQueue>();

// ---- Credits ------------------------------------------------------------------------------------
// Off until an owner switches them on at /admin/credits. Packs are for sale once both Stripe keys are set.
builder.Services.AddSingleton<KreyolMusic.Core.Credits.ICreditStore, KreyolMusic.Core.Credits.NpgsqlCreditStore>();
builder.Services.AddScoped<CreditRounds>();
if (config.GetValue("Credits:Enabled", !builder.Environment.IsDevelopment()))
    builder.Services.AddHostedService<CreditWorker>();
var stripe = config.GetSection(KreyolMusic.Core.Credits.StripeOptions.Section).Get<KreyolMusic.Core.Credits.StripeOptions>() ?? new();
builder.Services.AddSingleton(stripe);
if (stripe.IsSet)
    builder.Services.AddHttpClient<KreyolMusic.Core.Credits.IPackPayments, KreyolMusic.Core.Credits.StripePayments>(c =>
    {
        c.BaseAddress = new Uri("https://api.stripe.com/");
        c.Timeout = TimeSpan.FromSeconds(15);
    });
else
    builder.Services.AddSingleton<KreyolMusic.Core.Credits.IPackPayments, KreyolMusic.Core.Credits.NoPackPayments>();

// ---- Automatic translation --------------------------------------------------------------------
// Texts without a translation are sent to DeepSeek every 2 minutes, within the monthly limit set at
// /admin/translations. Off without an API key, and in Development unless Translation:Enabled is true.
builder.Services.AddSingleton<ITranslationStore, NpgsqlTranslationStore>();
builder.Services.AddSingleton<TranslationRunner>();
var deepSeek = config.GetSection(DeepSeekOptions.Section).Get<DeepSeekOptions>() ?? new DeepSeekOptions();
// The daily quiz: questions are drafted by the same service, under the same switch and limit, and approved at /admin/quiz.
builder.Services.AddSingleton<IQuizStore, NpgsqlQuizStore>();
builder.Services.AddSingleton<QuizDrafter>();
builder.Services.AddScoped<QuizDay>();
if (string.IsNullOrWhiteSpace(deepSeek.ApiKey))
{
    builder.Services.AddSingleton<ITranslator, NoTranslator>();
    builder.Services.AddSingleton<IQuizWriter, NoQuizWriter>();
}
else
{
    var deepSeekHttp = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10), AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("https://api.deepseek.com/"),
        Timeout = TimeSpan.FromMinutes(4),
    };
    builder.Services.AddSingleton<ITranslator>(_ => new DeepSeekTranslator(deepSeekHttp, deepSeek));
    builder.Services.AddSingleton<IQuizWriter>(_ => new DeepSeekQuizWriter(deepSeekHttp, deepSeek));
}
if (config.GetValue("Translation:Enabled", !builder.Environment.IsDevelopment()))
    builder.Services.AddHostedService<TranslationWorker>();
if (!string.IsNullOrWhiteSpace(config["Supabase:Url"]) && !string.IsNullOrWhiteSpace(config["Supabase:PublishableKey"]))
    builder.Services.AddHttpClient<KreyolMusic.Core.Admin.IPasswordAuth, SupabasePasswordAuth>(c =>
    {
        c.BaseAddress = new Uri(config["Supabase:Url"]!.TrimEnd('/') + "/");
        c.Timeout = TimeSpan.FromSeconds(8);
        c.DefaultRequestHeaders.Add("apikey", config["Supabase:PublishableKey"]);
    });
else
    builder.Services.AddSingleton<KreyolMusic.Core.Admin.IPasswordAuth, NoPasswordAuth>();
builder.Services.AddSingleton<KreyolMusic.Core.Admin.ArticleHtml>();
if (!string.IsNullOrWhiteSpace(config["Supabase:Url"]) && !string.IsNullOrWhiteSpace(config["Supabase:PublishableKey"]))
    builder.Services.AddHttpClient<KreyolMusic.Core.Admin.IArticleImageStore, SupabaseArticleImageStore>(c =>
    {
        c.BaseAddress = new Uri(config["Supabase:Url"]!.TrimEnd('/') + "/");
        c.Timeout = TimeSpan.FromSeconds(30);
        c.DefaultRequestHeaders.Add("apikey", config["Supabase:PublishableKey"]);
    });
else
    builder.Services.AddSingleton<KreyolMusic.Core.Admin.IArticleImageStore, NoArticleImageStore>();

var authRequestsPerMinute = config.GetValue("Fans:AuthRequestsPerMinute", 20);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("fan-auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authRequestsPerMinute, Window = TimeSpan.FromMinutes(1) }));
    // Comment and reaction posts, per IP (the database also caps posts per fan).
    o.AddPolicy("fan-write", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("Social:WritesPerMinute", 60), Window = TimeSpan.FromMinutes(1) }));
    // The live feed is polled every 20 seconds per open page.
    o.AddPolicy("feed", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("Social:FeedRequestsPerMinute", 120), Window = TimeSpan.FromMinutes(1) }));
});

// Keys for antiforgery and TempData must survive restarts and be shared by every instance.
// On Azure App Service, /home is persistent storage shared by every instance.
var onAppService = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"));
var keysPath = config["DataProtection:KeysPath"];
if (string.IsNullOrWhiteSpace(keysPath) && onAppService)
    keysPath = Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? "/home", "data", "keys");
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("kreyolmusic-web");
if (!string.IsNullOrWhiteSpace(keysPath)) dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));

// ---- Web ----------------------------------------------------------------------------------
builder.Services.Configure<RouteOptions>(o =>
{
    o.LowercaseUrls = true;
    o.ConstraintMap[LangRouteConstraint.Name] = typeof(LangRouteConstraint);
});
// Emit accented and non-Latin text as-is (é, ò, 中文) instead of &#xE9; entities.
builder.Services.AddSingleton(HtmlEncoder.Create(UnicodeRanges.All));

builder.Services.AddRazorPages(o =>
{
    o.Conventions.AuthorizeFolder("/Admin", AdminAuth.Policy);
    foreach (var open in new[] { "SignIn", "SignInCode", "TwoFactorSetUp", "ForgotPassword", "ResetPassword", "Invitation" })
        o.Conventions.AllowAnonymousToPage("/Admin/" + open);
    o.Conventions.AddPageRoute("/Admin/ArticleEdit", "admin/articles/{id:long}");
    o.Conventions.AddPageRoute("/Admin/EventEdit", "admin/events/{id:long}");
    o.Conventions.AddPageRoute("/Admin/ContestEdit", "admin/contests/{id:long}/edit");
    o.Conventions.AddPageRoute("/Admin/QrCodeEdit", "admin/qr-codes/{code:regex(^[a-z0-9]{{4,20}}$)}/edit");
    o.Conventions.AddPageRoute("/Admin/ArtistEdit", "admin/artists/{id:int}");
    o.Conventions.AddPageRoute("/Admin/ReleaseEdit", "admin/music/{id:long}");
    o.Conventions.AddPageRoute("/Admin/QuizEdit", "admin/quiz/{id:long}");
    // Legacy article links (/news/1372) land on the article page, which redirects to the canonical URL.
    o.Conventions.AddPageRoute("/News/Article", "news/{id:long}");
    o.Conventions.AddPageRoute("/Events/Event", "events/{id:long}");
    // A culture's events: /{siteId}/{lang}/events
    o.Conventions.AddPageRoute("/Events/Index", "{siteId:int:min(1)}/{lang:lang}/events");
    // The business directory inside a culture: same page, the culture's businesses plus the all-cultures ones.
    o.Conventions.AddPageRoute("/Market/Index", "{siteId:int:min(1)}/{lang:lang}/businesses/{category:regex(^[a-z][a-z0-9-]*$)?}/{subcategory:regex(^[a-z][a-z0-9-]*$)?}");
    o.Conventions.AddPageRoute("/Market/Store", "{siteId:int:min(1)}/{lang:lang}/businesses/{id:long}/{slug?}");
    // News lists: every culture, or one; narrowed by category, then subcategory.
    // Old /music?label=&release=&track= links.
    o.Conventions.AddPageRoute("/Music/Index", "music");
    // Artists: legacy /artists and /artists/{id}, one culture, and by type.
    o.Conventions.AddPageRoute("/Artists/Index", "artists");
    o.Conventions.AddPageRoute("/Artists/Profile", "artists/{id:int}");
    o.Conventions.AddPageRoute("/Artists/Index", "{siteId:int:min(1)}/{lang:lang}/artists");
    o.Conventions.AddPageRoute("/Artists/Index", "{lang:lang}/artists/type/{roleId:int}");
    o.Conventions.AddPageRoute("/Artists/Index", "{siteId:int:min(1)}/{lang:lang}/artists/type/{roleId:int}");
    // /search?q= without a language (the live site's old search link).
    o.Conventions.AddPageRoute("/Search/Index", "search");
    o.Conventions.AddPageRoute("/Radio/Index", "radio");
    // Shows: one culture's list, and the live site's /show, /show/{id} and /podcasters.
    o.Conventions.AddPageRoute("/Shows/Index", "{siteId:int:min(1)}/{lang:lang}/shows");
    o.Conventions.AddPageRoute("/Shows/Index", "show");
    o.Conventions.AddPageRoute("/Shows/Index", "podcasters");
    o.Conventions.AddPageRoute("/Shows/Show", "show/{id:int}");
    // The live site's culture directory.
    o.Conventions.AddPageRoute("/Cultures/Index", "cultures");
    // Contributors: the live site's /contributors and /contributors/{id}.
    o.Conventions.AddPageRoute("/Contributors/Index", "contributors");
    o.Conventions.AddPageRoute("/Contributors/Profile", "contributors/{id:guid}");
    // The live site's About page is /connect.
    o.Conventions.AddPageRoute("/About/Index", "about");
    o.Conventions.AddPageRoute("/About/Index", "connect");
    o.Conventions.AddPageRoute("/Legal/Privacy", "privacy-policy"); // without a language, to the visitor's
    // Terms of use, user agreements and community guidelines share a page; without a language, the live site's addresses.
    o.Conventions.AddPageRoute("/Legal/Index", "{lang:lang}/user-agreements");
    o.Conventions.AddPageRoute("/Legal/Index", "{lang:lang}/community-guidelines");
    o.Conventions.AddPageRoute("/Legal/Index", "terms-of-use");
    o.Conventions.AddPageRoute("/Legal/Index", "user-agreements");
    o.Conventions.AddPageRoute("/Links/Index", "links");
    // (/{lang}/news itself is the page's own @page route.)
    o.Conventions.AddPageRoute("/News/Index", "{siteId:int:min(1)}/{lang:lang}/news");
    foreach (var prefix in new[] { "{lang:lang}/news", "{siteId:int:min(1)}/{lang:lang}/news" })
    {
        o.Conventions.AddPageRoute("/News/Index", prefix + "/category/{categoryId:int}");
        o.Conventions.AddPageRoute("/News/Index", prefix + "/category/{categoryId:int}/subcategory/{subcategoryId:int}");
    }
});
builder.Services.AddSingleton(_ =>
{
    var s = new HtmlSanitizer();
    s.AllowedAttributes.Add("class");
    s.PostProcessNode += (_, e) =>
    {
        if (e.Node is AngleSharp.Html.Dom.IHtmlAnchorElement a && a.GetAttribute("href")?.StartsWith("http") == true)
        {
            a.SetAttribute("rel", "noopener noreferrer");
            a.SetAttribute("target", "_blank");
        }
    };
    return s;
});
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    if (onAppService)
    {
        // App Service's front end is the only way in and its addresses are not fixed. It appends the
        // caller's address last, and ForwardLimit = 1 reads only that last entry, so a visitor cannot
        // spoof their IP by sending their own X-Forwarded-For.
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
        o.ForwardLimit = 1;
    }
    else
    {
        // A reverse proxy (nginx) on the same host.
        o.KnownProxies.Add(System.Net.IPAddress.Loopback);
        o.KnownProxies.Add(System.Net.IPAddress.IPv6Loopback);
    }
});
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error");
    app.UseHsts();
}
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<MainAddressMiddleware>();
app.UseStatusCodePagesWithReExecute("/not-found");
app.UseStaticFiles();
app.UseMiddleware<UrlNormalizationMiddleware>();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
// The admin pages that open without a session (sign-in, emailed links) treat everyone as signed out. A form's anti-forgery
// token names who was signed in when the page was shown, and browsers leave the admin's cookie out when a link is opened from
// another site, such as a webmail, but send it with the form: the two would differ and the form be refused (error 400).
app.Use((ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/admin") && ctx.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is not null)
        ctx.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity());
    return next(ctx);
});

app.MapHealthChecks("/health");
// Which commit is running, so a deployment can tell the new version from the old one, which answers until it is replaced.
var commit = typeof(Program).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
    .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+').Last() ?? "";
app.MapGet("/version", (HttpContext ctx) =>
{
    ctx.Response.Headers.CacheControl = "no-store";
    return Results.Text(commit);
});
app.MapGet("/robots.txt", (StorageOptions s) => Results.Text(
    $"User-agent: *\nAllow: /\nDisallow: /admin\nDisallow: /*/account\nDisallow: /*/join\nDisallow: /*/sign-in\nDisallow: /*/email/\nDisallow: /*/moderation\nDisallow: /*/social/\nDisallow: /*/report/\nDisallow: /*/marketplace/*/visit\nDisallow: /api/\nDisallow: /go/\n\nSitemap: {s.SiteBaseUrl.TrimEnd('/')}/sitemap.xml\n",
    "text/plain"));
// Says that Google may sell ads here for our AdSense account, and proves to AdSense that the site is ours.
app.MapMethods("/ads.txt", ["GET", "HEAD"], (AdsOptions ads) => ads.PublisherId.Length == 0 ? Results.NotFound()
    : Results.Text($"google.com, {ads.PublisherId}, DIRECT, f08c47fec0942fa0\n", "text/plain"));
// Sitemaps: an index, section files (split every 10,000 URLs) and the Google News sitemap.
const string XmlType = "application/xml; charset=utf-8";
app.MapGet("/sitemap.xml", async (Sitemaps maps, CancellationToken ct) =>
    Results.Text(await maps.IndexAsync(ct), XmlType));
app.MapGet("/sitemaps/{section:regex(^[a-z]+$)}-{part:int}.xml", async (string section, int part, Sitemaps maps, CancellationToken ct) =>
    await maps.SectionAsync(section, part, ct) is { } xml ? Results.Text(xml, XmlType) : Results.NotFound());
app.MapGet("/news-sitemap.xml", async (Sitemaps maps, CancellationToken ct) =>
    Results.Text(await maps.NewsAsync(ct), XmlType));
app.MapGet("/error", () => Results.Problem(statusCode: 500));

// Stripe says a pack was paid. Anyone can call this address, so only messages signed with the secret count.
app.MapPost("/api/stripe/webhook", async (HttpContext ctx, KreyolMusic.Core.Credits.IPackPayments payments,
    KreyolMusic.Core.Credits.ICreditStore credits, TimeProvider time, ILogger<Program> log, CancellationToken ct) =>
{
    if (!payments.IsReady) return Results.NotFound();
    if (ctx.Request.ContentLength is null or > 256 * 1024) return Results.BadRequest();
    using var reader = new StreamReader(ctx.Request.Body);
    var body = await reader.ReadToEndAsync(ct);
    if (!payments.TryReadMessage(body, ctx.Request.Headers["Stripe-Signature"], time.GetUtcNow(), out var paid)) return Results.BadRequest();
    if (paid is not null)
    {
        var outcome = await credits.OrderPaidAsync(paid.OrderId, paid.AmountCents, paid.Currency, paid.Reference, time.GetUtcNow(), ct);
        if (outcome is not ("ok" or "already"))
            log.LogError("Payment {Reference} for order {OrderId} gave no credits: {Outcome}", paid.Reference, paid.OrderId, outcome);
    }
    return Results.Ok();
});

// Live updates: approved comments and reaction counts for one article, event, thread or playlist.
app.MapGet("/api/social/{type}/{id:long}", async (string type, long id, ISocialStore store, SocialService social,
    IFanConnectionStore connections, CurrentFan current, HttpContext ctx, CancellationToken ct) =>
{
    if (!TargetType.IsValid(type)) return Results.NotFound();
    var me = await current.GetAsync(ct);
    if (type == TargetType.Thread && await social.GetVisibleThreadAsync(id, me, ct) is null) return Results.NotFound();
    if (type == TargetType.Playlist && !await social.IsPlaylistOpenAsync(id, me, ct)) return Results.NotFound();
    var comments = await store.GetCommentsAsync(type, id, viewer: null, ct: ct); // active only
    var reactions = await store.GetReactionsAsync(type, id, me?.MemberId, ct);
    var open = await connections.OpenPagesAsync(comments.Select(c => c.MemberId), ct);
    ctx.Response.Headers.CacheControl = "no-store";
    return Results.Json(new
    {
        comments = comments.Select(c => new { id = c.CommentId, author = c.AuthorName, fan = c.MemberId.ToString("N"), page = open.Contains(c.MemberId),
            mine = c.MemberId == me?.MemberId, avatar = KreyolMusic.Core.Routing.SiteUrls.Avatar(c.MemberId), body = c.Body, createdAt = c.CreatedAt }),
        counts = reactions.Counts,
        mine = reactions.Mine,
    });
}).RequireRateLimiting("feed");
// The picture apps show when a community thread is shared: its question and, for a poll, the answers.
app.MapGet("/community/{id:long}/share.png", async (long id, ISocialStore store, IMemoryCache cache, HttpContext ctx,
    CancellationToken ct) =>
{
    if (await store.GetThreadAsync(id, ct) is not { IsActive: true } thread) return Results.NotFound();
    var poll = (await store.GetPollsAsync([id], null, ct)).GetValueOrDefault(id);
    var topic = thread.TopicKey is null ? null : (await store.ListTopicsAsync(ct)).FirstOrDefault(t => t.Key == thread.TopicKey);
    if (ThreadPicture.For(thread, poll, topic) is not { } picture) return Results.NotFound();
    var png = cache.GetOrCreate($"thread-picture:{id}:{picture.Version}", e =>
    {
        e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
        return picture.ToPng();
    })!;
    ctx.Response.Headers.CacheControl = "public, max-age=86400";
    return Results.Bytes(png, "image/png");
}).RequireRateLimiting("feed");
// A contest's photo or a partner's logo: the address holds an id nobody can guess, and what it shows never changes.
app.MapGet("/contests/images/{id:guid}", async (Guid id, IContestStore contests, HttpContext ctx, CancellationToken ct) =>
{
    if (await contests.ImageAsync(id, ct) is not { } image) return Results.NotFound();
    ctx.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
    return Results.Bytes(image.Bytes, image.Type);
});
// The picture to post for a published contest, also shown when its link is shared.
app.MapGet("/contests/{id:long}/{lang:regex(^(en|fr)$)}-{shape:regex(^(square|wide)$)}.png", async (long id, string lang, string shape,
    IContestStore contests, IMemoryCache cache, HttpContext ctx, CancellationToken ct) =>
{
    if (await contests.GetAsync(id, ct) is not { } contest) return Results.NotFound();
    var png = await cache.GetOrCreateAsync($"contest-picture:{id}:{lang}:{shape}:{contest.UpdatedAt.Ticks}", e =>
    {
        e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
        return ContestPicture.CreateAsync(contests, contest, lang, shape, ct);
    });
    ctx.Response.Headers.CacheControl = "public, max-age=86400";
    return Results.Bytes(png!, "image/png");
}).RequireRateLimiting("feed");
// What the radio is playing, polled by the radio page and player. Cached so the stream host sees
// at most one request every 15 seconds however many people are listening.
app.MapGet("/api/radio/now-playing", async (IRadioStatusSource source, IMemoryCache cache, HttpContext ctx,
    CancellationToken ct) =>
{
    var status = await cache.GetOrCreateAsync("radio-status", e =>
    {
        e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(15);
        return source.GetAsync(CancellationToken.None);
    }) ?? RadioStatus.Unknown;
    ctx.Response.Headers.CacheControl = "public, max-age=15";
    return Results.Json(new { onAir = status.OnAir, nowPlaying = status.NowPlaying, listeners = status.Listeners });
}).RequireRateLimiting("feed");
// The radio app: opens the App Store or Google Play depending on the phone; anything else gets the radio page.
app.MapGet(AppLink.Path, (HttpContext ctx) =>
{
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["X-Robots-Tag"] = "noindex";
    var lang = KreyolMusic.Core.Routing.Languages.Negotiate(ctx.Request.Cookies[HttpContextExtensions.LangCookie], ctx.Request.Headers.AcceptLanguage);
    return Results.Redirect(AppLink.StoreFor(ctx.Request.Headers.UserAgent, radio) ?? KreyolMusic.Core.Routing.SiteUrls.Radio(lang));
});
// A QR code's short link: counts the scan, then opens the page in the visitor's language. Not permanent and never kept, so
// every scan is counted and an owner can change where a printed code leads. An unknown code opens the home page.
app.MapGet("/go/{code}", async (string code, KreyolMusic.Core.Links.IShortLinkStore links, ShortLinkPages pages, TimeProvider time,
    HttpContext ctx, CancellationToken ct) =>
{
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["X-Robots-Tag"] = "noindex";
    var lang = ctx.CurrentLang();
    var target = KreyolMusic.Core.Links.ShortLinkService.IsCode(code) ? await links.OpenAsync(code, count: true, time.GetUtcNow(), ct) : null;
    return Results.Redirect(target is null ? KreyolMusic.Core.Routing.SiteUrls.Home(lang) : await pages.PathAsync(target, lang, ct));
});
// Marketplace: a store's logo (stored in the database), and the tracked "Visit store" link.
app.MapGet("/market/logo/{id:long}", async (long id, IStoreRepository stores, HttpContext ctx, CancellationToken ct) =>
{
    if (await stores.LogoAsync(id, ct) is not { } logo) return Results.NotFound();
    ctx.Response.Headers.CacheControl = "public, max-age=86400";
    return Results.Bytes(logo.Bytes, logo.ContentType, lastModified: logo.UpdatedAt);
});
// A business's gallery photo: public while the business is listed, always for its owner and admins.
app.MapGet("/market/photo/{id:long}", async (long id, IStoreRepository stores, CurrentFan current, TimeProvider time,
    HttpContext ctx, CancellationToken ct) =>
{
    var me = ctx.User.MemberId() is null ? null : await current.GetAsync(ct);
    if (await stores.PhotoImageAsync(id, me?.MemberId, me?.CanModerate == true, time.GetUtcNow(), ct) is not { } photo)
        return Results.NotFound();
    ctx.Response.Headers.CacheControl = "private, max-age=3600";
    return Results.Bytes(photo.Bytes, photo.ContentType, lastModified: photo.UpdatedAt);
});
// The papers and photos members send about a business: only for admins with the Business section, never kept by the browser.
app.MapGet("/admin/business/files/{id:guid}", async (Guid id, CurrentAdmin current, ITrustStore trust, HttpContext ctx, CancellationToken ct) =>
{
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["X-Robots-Tag"] = "noindex";
    if (await current.GetAsync(ct) is not { } admin || await trust.FileAsync(admin.UserId, id, ct) is not { } file) return Results.NotFound();
    // A PDF is saved to the admin's computer, not opened on the site.
    return Results.File(file.Content, file.FileType, file.FileType == "application/pdf" ? "document.pdf" : null);
}).RequireAuthorization(AdminAuth.Policy);
// A fan's avatar (comments, threads, account): their photo, or a coloured circle with their initial.
app.MapGet("/fans/avatar/{id:guid}", async (Guid id, IFanStore fans, HttpContext ctx, CancellationToken ct) =>
{
    var avatar = await fans.GetAvatarAsync(id, ct);
    // Short caching, so a new photo or name shows within minutes.
    ctx.Response.Headers.CacheControl = "public, max-age=600";
    if (avatar is { Image: { } image, ImageType: { } type })
        return Results.Bytes(image, type, lastModified: avatar.UpdatedAt);
    ctx.Response.Headers.CacheControl = "public, max-age=60";
    var name = avatar?.DisplayName?.Trim();
    var letter = string.IsNullOrEmpty(name) ? "?" : System.Globalization.StringInfo.GetNextTextElement(name).ToUpperInvariant();
    string[] colors = ["#1f3a93", "#b3261e", "#0b7a75", "#7b3fa0", "#c25e00", "#2e7d32", "#ad1457", "#455a64"];
    var color = colors[(id.GetHashCode() & 0x7fffffff) % colors.Length];
    var svg = $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 64 64\"><circle cx=\"32\" cy=\"32\" r=\"32\" fill=\"{color}\"/>"
        + $"<text x=\"32\" y=\"42\" font-family=\"Arial,sans-serif\" font-size=\"30\" font-weight=\"700\" fill=\"#fff\" text-anchor=\"middle\">"
        + $"{System.Security.SecurityElement.Escape(letter)}</text></svg>";
    return Results.Text(svg, "image/svg+xml; charset=utf-8");
});
// Contact buttons of a business (website, booking, menu, WhatsApp, directions): count the visitor, then
// send them on. The older /visit address is the website button.
app.MapGet("/{lang:lang}/marketplace/{id:long}/visit", (string lang, long id, IStoreRepository stores, TimeProvider time,
    HttpContext ctx, CancellationToken ct) => BusinessGo(lang, id, BusinessField.Website, stores, time, ctx, ct));
app.MapGet("/{lang:lang}/marketplace/{id:long}/go/{field}", (string lang, long id, string field, IStoreRepository stores,
    TimeProvider time, HttpContext ctx, CancellationToken ct) => BusinessGo(lang, id, field, stores, time, ctx, ct));

static async Task<IResult> BusinessGo(string lang, long id, string field, IStoreRepository stores, TimeProvider time,
    HttpContext ctx, CancellationToken ct)
{
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["X-Robots-Tag"] = "noindex";
    if (!BusinessField.IsValid(field) || await stores.GoAsync(id, field, lang, time.GetUtcNow(), ct) is not { } value)
        return Results.NotFound();
    return BusinessLinks.Target(field, value) is { } url ? Results.Redirect(url) : Results.NotFound();
}

app.MapRazorPages();

app.Run();

/// <summary>Exposed for integration tests (WebApplicationFactory).</summary>
public partial class Program;
