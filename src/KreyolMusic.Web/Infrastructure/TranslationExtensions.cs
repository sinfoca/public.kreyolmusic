using KreyolMusic.Core.Content;
using KreyolMusic.Core.Social;
using KreyolMusic.Core.Translation;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Puts automatic translations next to fans' threads and contributors' bios.</summary>
public static class TranslationExtensions
{
    public static async Task<IReadOnlyList<CommunityThread>> InLanguageAsync(this ITranslationStore store,
        IReadOnlyList<CommunityThread> threads, string lang, CancellationToken ct)
    {
        var texts = await store.GetTextsAsync(TranslationKind.Thread,
            threads.Where(t => t.IsActive).Select(t => t.ThreadId.ToString()).ToList(), lang, ct);
        return texts.Count == 0 ? threads : threads.Select(t => texts.TryGetValue(t.ThreadId.ToString(), out var x)
            ? t with { Translation = new ThreadTranslation(lang, x.Title ?? t.Title, x.Body) } : t).ToList();
    }

    public static async Task<IReadOnlyList<Contributor>> InLanguageAsync(this ITranslationStore store,
        IReadOnlyList<Contributor> contributors, string lang, CancellationToken ct)
    {
        var texts = await store.GetTextsAsync(TranslationKind.Contributor,
            contributors.Where(c => c.Bio is not null).Select(c => c.ProfileId.ToString()).ToList(), lang, ct);
        return texts.Count == 0 ? contributors : contributors.Select(c => texts.TryGetValue(c.ProfileId.ToString(), out var x)
            ? c with { TranslatedBio = x.Body } : c).ToList();
    }
}
