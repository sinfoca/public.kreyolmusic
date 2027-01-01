using System.Text.Json;
using KreyolMusic.Core.Content;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Tests.Unit;

public class RecipeTests
{
    private static string Html(string ingredients, string preparation, string facts = "") =>
        $"<h2>About</h2><p>A dish.</p>{facts}<h2>{ingredients}</h2><ul><li>500&nbsp;ml&nbsp;milk</li><li><b>3</b> eggs</li></ul>"
        + $"<h2>{preparation}</h2><ol><li>Whisk.</li><li>Cool.</li></ol><h2>Tips</h2><ul><li>Not a step</li></ul>";

    [Theory]
    [InlineData("Ingredients", "Preparation")]
    [InlineData("Ingrédients", "Préparation")]
    [InlineData("Ingredientes", "Preparación")]
    [InlineData("Ingredientes", "Modo de preparo")]
    [InlineData("Engredyan yo", "Preparasyon")]
    [InlineData("食材", "制作方法")]
    [InlineData("配料", "做法")]
    [InlineData("材料", "作り方")]
    public void Reads_ingredients_and_steps_in_every_language(string ingredients, string preparation)
    {
        var r = RecipeReader.Read(Html(ingredients, preparation))!;
        Assert.Equal(["500 ml milk", "3 eggs"], r.Ingredients);
        Assert.Equal(["Whisk.", "Cool."], r.Steps);
        Assert.Null(r.Yield);
        Assert.Null(r.PrepTime);
    }

    [Theory]
    [InlineData("Servings: 4", "4", null, null)]
    [InlineData("Yield: Approximately 4 servings or one small batch.", "Approximately 4 servings or one small batch", null, null)]
    [InlineData("Servings:&nbsp;4&nbsp;|&nbsp;Active&nbsp;preparation:&nbsp;20&nbsp;minutes&nbsp;|&nbsp;Approximate&nbsp;cooking:&nbsp;45&nbsp;minutes. Allow additional time for chilling.", "4", 20, 45)]
    [InlineData("Yield and time: 6 servings; 25 min prep, 1 hr 45 min cook.", "6 servings", 25, 105)]
    [InlineData("Rendement et durée : 6 portions ; 25 min de préparation, 1 h 45 min de cuisson.", "6 portions", 25, 105)]
    [InlineData("Rendimiento y tiempo: 16 piezas; 15 min de preparación, 20 min de cocción.", "16 piezas", 15, 20)]
    [InlineData("Rendimento e tempo: 16 cocadas; 10 min de preparo, 18 min de forno.", "16 cocadas", 10, 18)]
    [InlineData("Kantite ak tan: 6 pòsyon; 25 min pou prepare, 1 è 45 min pou kwit.", "6 pòsyon", 25, 105)]
    [InlineData("份量与时间：6 人份；准备 25 分钟，烹煮 1 小时 45 分钟。", "6 人份", 25, 105)]
    [InlineData("分量と時間：4人分、下準備15分、調理1時間5分。", "4人分", 15, 65)]
    // Unclear times are left out rather than guessed.
    [InlineData("Yield and time: 8–10 servings; 20 min prep plus overnight marinate, 4–5 hr roast.", "8–10 servings", null, null)]
    [InlineData("Yield and time: 2 small loaves; 20 min prep plus 2 hr rise, 25 min bake.", "2 small loaves", null, null)]
    [InlineData("Yield: one batch", null, null, null)]
    public void Reads_servings_and_times(string line, string? yield, int? prep, int? cook)
    {
        var r = RecipeReader.Read(Html("Ingredients", "Preparation", $"<p><strong>{line.Replace(":", ":</strong>")}</p>"))!;
        Assert.Equal(yield, r.Yield);
        Assert.Equal(prep, (int?)r.PrepTime?.TotalMinutes);
        Assert.Equal(cook, (int?)r.CookTime?.TotalMinutes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("<p><strong>Ingredients:</strong> rice — oil</p><p><strong>Preparation:</strong> Boil.</p>")]
    [InlineData("<h1>What Is Creole Cuisine?</h1><ul><li>Gumbo</li></ul>")]
    [InlineData("<h2>Ingredients</h2><ul><li>Okra</li></ul><p>came from Africa.</p>")]
    public void Other_articles_are_not_recipes(string? html) => Assert.Null(RecipeReader.Read(html));

    [Fact]
    public void Json_has_what_google_asks_for_and_nothing_made_up()
    {
        var a = new Article { NewsId = 745, SiteId = 19, Lang = "en", OriginalLang = "en", Title = "Rumpopo", TitlesByLang = new Dictionary<string, string>() };
        using var doc = JsonDocument.Parse(JsonLd.Recipe(a, new(["milk </script>"], ["Whisk."], "4", TimeSpan.FromMinutes(75), null),
            "Belize", "https://kreyolmusic.com/en/news/745/rumpopo", "https://x/y.jpg", null));
        var r = doc.RootElement;
        Assert.Equal("Recipe", r.GetProperty("@type").GetString());
        Assert.Equal("https://x/y.jpg", r.GetProperty("image")[0].GetString());
        Assert.Equal("PT1H15M", r.GetProperty("prepTime").GetString());
        Assert.Equal("Whisk.", r.GetProperty("recipeInstructions")[0].GetProperty("text").GetString());
        Assert.Equal("Kreyol Music", r.GetProperty("author").GetProperty("name").GetString());
        Assert.False(r.TryGetProperty("cookTime", out _));
        Assert.False(r.TryGetProperty("description", out _));
        Assert.DoesNotContain("</script>", r.GetRawText());
    }

    [Fact]
    public void Neighbours_follow_the_article_and_go_round_at_the_end()
    {
        var list = Enumerable.Range(1, 5).Select(i => new ArticleSummary(i, 1, "en", "t" + i, null, null, null, "s")).ToList();
        long[] Next(long id, int count) => MoreLikeThis.Neighbours(list, id, count).Select(x => x.NewsId).ToArray();
        Assert.Equal([2, 3], Next(1, 2));
        Assert.Equal([5, 1, 2], Next(4, 3));
        Assert.Equal([4, 5, 1, 2], Next(3, 9)); // never itself, never twice
        Assert.Equal([3, 4], Next(12, 2));      // not in the list
        Assert.Empty(MoreLikeThis.Neighbours([], 1, 3));
    }
}
