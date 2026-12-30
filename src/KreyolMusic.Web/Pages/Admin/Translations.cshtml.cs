using System.Globalization;
using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/translations (owners only): switches automatic translation on or off, sets the month's spending limit
/// and what to translate, and shows what was spent and what is left to do.</summary>
public sealed class TranslationsModel(CurrentAdmin current, ITranslationStore store, ITranslator translator, IAdminStore admins,
    TimeProvider time) : AdminPageModel(current)
{
    public const decimal MaxCap = 1000;

    protected override bool RequiresOwner => true;

    public TranslationSettings Settings { get; private set; } = null!;
    public IReadOnlyList<TranslationProgress> Progress { get; private set; } = [];
    public bool HasKey => translator.IsConfigured;
    public string Model => translator.Model;

    /// <summary>What the waiting texts may cost, from this month's average. Null before there is enough to go by.</summary>
    public decimal? EstimateUsd => Settings.MonthRequests >= 20
        ? Settings.MonthUsd / Settings.MonthRequests * Progress.Where(p => Settings.Kinds.Contains(p.Kind)).Sum(p => p.Waiting) : null;

    public static string Usd(decimal amount) => "$" + amount.ToString(amount is > 0 and < 0.01m ? "0.0000" : "0.00", CultureInfo.InvariantCulture);

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Translations";
        Settings = await store.GetSettingsAsync(time.GetUtcNow(), ct);
        Progress = await store.GetProgressAsync(ct);
    }

    public async Task<IActionResult> OnPostAsync(bool enabled, string? cap, string[]? kinds, CancellationToken ct)
    {
        if (!decimal.TryParse(cap?.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var usd) || usd > MaxCap)
        {
            SetFlash("Not saved: the monthly limit must be a number from 0 to 1000, such as 10 or 7.50.");
            return Redirect("/admin/translations");
        }
        usd = Math.Round(usd, 2, MidpointRounding.ToZero);
        var chosen = TranslationKind.All.Where(k => kinds?.Contains(k) == true).ToList();
        var now = time.GetUtcNow();
        var ok = await store.SaveSettingsAsync(Admin.UserId, enabled, usd, chosen, now, ct) == "ok";
        if (ok)
            await admins.LogAsync(Admin.UserId, Admin.Email, "translation.settings",
                $"{(enabled ? "on" : "off")}, {Usd(usd)} a month: {string.Join(",", chosen)}", HttpContext.ClientIp(), now, ct);
        SetFlash(ok ? enabled ? "Saved. Automatic translation is on." : "Saved. Automatic translation is off." : "Not saved.");
        return Redirect("/admin/translations");
    }

    public async Task<IActionResult> OnPostRetryAsync(CancellationToken ct)
    {
        var ok = await store.RetryFailedAsync(Admin.UserId, ct) == "ok";
        if (ok) await admins.LogAsync(Admin.UserId, Admin.Email, "translation.retry", null, HttpContext.ClientIp(), time.GetUtcNow(), ct);
        SetFlash(ok ? "They will be tried again." : "Not allowed.");
        return Redirect("/admin/translations");
    }
}
