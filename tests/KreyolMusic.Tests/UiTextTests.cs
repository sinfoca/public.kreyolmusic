using System.Text.RegularExpressions;
using System.Xml.Linq;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Tests;

public class UiTextTests
{
    private static string ResourcesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "KreyolMusic.Web", "Resources"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "KreyolMusic.Web", "Resources");
    }

    private static Dictionary<string, string> Read(string file) =>
        XDocument.Load(Path.Combine(ResourcesDir(), file)).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    public static TheoryData<string> Translations() =>
        new(Directory.GetFiles(ResourcesDir(), "UiText.*.resx").Select(Path.GetFileName)!);

    [Fact]
    public void Reads_english_and_french_from_the_resource_files()
    {
        Assert.Equal("Sign in", UiText.Get("en", "nav.signin"));
        Assert.NotEqual("Sign in", UiText.Get("fr", "nav.signin"));
        Assert.Equal("By Ana", UiText.Format("en", "article.by", "Ana"));
        Assert.Equal("Iniciar sesión", UiText.Get("es", "nav.signin"));
        Assert.Equal("Konekte", UiText.Get("ht", "nav.signin"));
        Assert.Equal("Entrar", UiText.Get("pt", "nav.signin"));
        Assert.Equal("登录", UiText.Get("zh", "nav.signin"));
        Assert.Equal("ログイン", UiText.Get("ja", "nav.signin"));
    }

    [Fact]
    public void Empty_or_missing_labels_fall_back_to_english()
    {
        Assert.Equal("Sign in", UiText.Get("de", "nav.signin")); // no file for this language
        Assert.Equal("Sign in", UiText.Get("xx", "nav.signin")); // not a real language
        Assert.Equal("no.such.key", UiText.Get("fr", "no.such.key"));
    }

    [Theory, MemberData(nameof(Translations))]
    public void Translation_files_only_use_english_keys_and_keep_placeholders(string file)
    {
        var en = Read("UiText.resx");
        foreach (var (key, value) in Read(file))
        {
            Assert.True(en.ContainsKey(key), $"{file}: '{key}' is not in UiText.resx");
            if (value.Length == 0) continue;
            static string Holes(string s) => string.Join(",", Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).Order());
            Assert.True(Holes(en[key]) == Holes(value), $"{file}: '{key}' must keep the placeholders of the English text");
        }
    }
}
