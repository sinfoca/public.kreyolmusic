using System.Globalization;
using KreyolMusic.Core.Alerts;
using KreyolMusic.Core.Fans;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/contests/new and /admin/contests/{id}/edit (owners only): write a contest. Once published it can't change.</summary>
[RequestFormLimits(MultipartBodyLengthLimit = MaxUpload)]
[RequestSizeLimit(MaxUpload)]
public sealed class ContestEditModel(CurrentAdmin current, IContestStore contests, ContestService service, IAlertStore alerts,
    TimeProvider time) : AdminPageModel(current)
{
    private const int MaxUpload = 25 * 1024 * 1024;
    private const int MaxImage = 5 * 1024 * 1024;
    public const int MaxPrizes = 8;

    protected override bool RequiresOwner => true;

    /// <summary>One row of the prize list, as typed.</summary>
    public sealed class PrizeRow
    {
        public string? NameEn { get; set; }
        public string? NameFr { get; set; }
        public string Kind { get; set; } = ContestPrize.Product;
        public string? Quantity { get; set; } = "1";
        public string? Value { get; set; }
        public bool NeedsSize { get; set; }
        public string? PartnerName { get; set; }
        public string? PartnerUrl { get; set; }
        public Guid? PartnerLogo { get; set; }
        public bool RemoveLogo { get; set; }
        public bool PartnerShips { get; set; }

        public bool IsEmpty => new[] { NameEn, NameFr, Value, PartnerName, PartnerUrl }.All(string.IsNullOrWhiteSpace) && PartnerLogo is null;
    }

    [BindProperty(SupportsGet = true, Name = "id")] public long? Id { get; set; }
    [BindProperty] public string? TitleEn { get; set; }
    [BindProperty] public string? TitleFr { get; set; }
    [BindProperty] public string? IntroEn { get; set; }
    [BindProperty] public string? IntroFr { get; set; }
    [BindProperty] public string? ExtraRulesEn { get; set; }
    [BindProperty] public string? ExtraRulesFr { get; set; }
    [BindProperty] public string? Sponsor { get; set; }
    /// <summary>Montréal time.</summary>
    [BindProperty] public DateTime? Opens { get; set; }
    [BindProperty] public DateTime? Closes { get; set; }
    [BindProperty] public List<string> Countries { get; set; } = [];
    [BindProperty] public List<PrizeRow> Prizes { get; set; } = [];
    [BindProperty] public Guid? ImageId { get; set; }
    [BindProperty] public bool RemoveImage { get; set; }
    [BindProperty] public IFormFile? Image { get; set; }

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Title = Id is null ? "New contest" : "Edit contest";
        if (Id is { } id)
        {
            if (await contests.AdminGetAsync(Admin.UserId, id, ct) is not { } c) return NotFound();
            if (c.Status != "draft") return Redirect($"/admin/contests/{id}");
            (TitleEn, TitleFr, IntroEn, IntroFr, Sponsor, ImageId) = (c.TitleEn, c.TitleFr, c.IntroEn, c.IntroFr, c.Sponsor, c.ImageId);
            (ExtraRulesEn, ExtraRulesFr) = (c.ExtraRulesEn, c.ExtraRulesFr);
            (Opens, Closes, Countries) = (ContestText.Local(c.OpensAt), ContestText.Local(c.ClosesAt), [.. c.Countries]);
            Prizes = c.Prizes.Select(p => new PrizeRow
            {
                NameEn = p.NameEn, NameFr = p.NameFr, Kind = p.Kind, Quantity = p.Quantity.ToString(CultureInfo.InvariantCulture),
                Value = p.ValueUsd.ToString("0.##", CultureInfo.InvariantCulture), NeedsSize = p.NeedsSize, PartnerName = p.PartnerName,
                PartnerUrl = p.PartnerUrl, PartnerLogo = p.PartnerLogo, PartnerShips = p.PartnerShips,
            }).ToList();
        }
        else
        {
            var today = ContestText.Local(time.GetUtcNow()).Date;
            (Opens, Closes, Countries) = (today.AddDays(1).AddHours(9), today.AddDays(28).AddHours(23).AddMinutes(59), [.. ContestForm.AllowedCountries]);
            // The same organizer as last time, or the address already given for emails.
            Sponsor = (await contests.AdminListAsync(Admin.UserId, ct)).FirstOrDefault()?.Sponsor
                ?? ((await alerts.GetSettingsAsync(time.GetUtcNow(), ct)).MailingAddress is { } a
                    ? string.Join(", ", a.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) : null);
        }
        FillRows();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        Title = Id is null ? "New contest" : "Edit contest";
        if (Id is { } existing && await contests.AdminGetAsync(Admin.UserId, existing, ct) is null) return NotFound();
        if (RemoveImage) ImageId = null;
        if (Image is { Length: > 0 }) ImageId = await UploadAsync(Image, 1600, 1600, png: false, ct) ?? ImageId;
        var prizes = new List<ContestPrize>();
        for (var i = 0; i < Prizes.Count; i++)
        {
            var row = Prizes[i];
            if (row.RemoveLogo) row.PartnerLogo = null;
            if (Request.Form.Files[$"Prizes[{i}].Logo"] is { Length: > 0 } logo) row.PartnerLogo = await UploadAsync(logo, 400, 400, png: true, ct) ?? row.PartnerLogo;
            if (row.IsEmpty) continue;
            prizes.Add(new ContestPrize(row.Kind == ContestPrize.Other ? ContestPrize.Other : ContestPrize.Product, row.NameEn?.Trim() ?? "", row.NameFr?.Trim() ?? "",
                int.TryParse(row.Quantity, out var q) ? q : 0,
                decimal.TryParse(row.Value?.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var v) ? decimal.Round(v, 2) : 0,
                row.Kind == ContestPrize.Product && row.NeedsSize, Blank(row.PartnerName), Blank(row.PartnerUrl), row.PartnerLogo,
                row.Kind == ContestPrize.Product && row.PartnerShips));
        }
        if (Error is null)
        {
            var (id, outcome, problem) = await service.SaveAsync(Admin, Id, new ContestForm
            {
                TitleEn = TitleEn, TitleFr = TitleFr, IntroEn = IntroEn, IntroFr = IntroFr, Sponsor = Sponsor,
                OpensAt = Opens is { } o ? ContestText.FromLocal(o) : null, ClosesAt = Closes is { } c ? ContestText.FromLocal(c) : null,
                Countries = Countries, Prizes = prizes, ImageId = ImageId,
                // Browsers send line breaks as two characters, but count one.
                ExtraRulesEn = ExtraRulesEn?.ReplaceLineEndings("\n"), ExtraRulesFr = ExtraRulesFr?.ReplaceLineEndings("\n"),
            }, HttpContext.ClientIp(), ct);
            if (outcome == "ok")
            {
                SetFlash("Saved as a draft. Read the rules below, then publish.");
                return Redirect($"/admin/contests/{id}");
            }
            Error = problem;
        }
        // The page shows the ids kept above, not the ones that were posted.
        ModelState.Clear();
        FillRows();
        return Page();
    }

    private async Task<Guid?> UploadAsync(IFormFile file, int maxWidth, int maxHeight, bool png, CancellationToken ct)
    {
        if (file.Length <= MaxImage)
        {
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            if (ContestPicture.Clean(ms.ToArray(), maxWidth, maxHeight, png) is { } image)
                return await contests.AddImageAsync(Admin.UserId, image.Bytes, image.Type, time.GetUtcNow(), ct);
        }
        Error = "Not saved: a picture must be a JPEG, PNG or WebP of 5 MB at most.";
        return null;
    }

    private void FillRows()
    {
        while (Prizes.Count < MaxPrizes) Prizes.Add(new PrizeRow());
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
