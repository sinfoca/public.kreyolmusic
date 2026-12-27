namespace KreyolMusic.Core.Market;

/// <summary>The countries a business can be in, with their names in the site's languages. The list
/// covers the Kreyol-speaking countries and their main diaspora; add a line to add a country.</summary>
public static class Countries
{
    private sealed record Country(string Code, string En, string Fr, string Es, string Pt, string Ht, string Zh, string Ja)
    {
        /// <summary>Towns and districts suggested in the city field (any other name can still be typed).</summary>
        public string[] Cities { get; init; } = [];
    }

    private static readonly Country[] List =
    [
        new("HT", "Haiti", "Haïti", "Haití", "Haiti", "Ayiti", "海地", "ハイチ"),
        new("US", "United States", "États-Unis", "Estados Unidos", "Estados Unidos", "Etazini", "美国", "アメリカ"),
        new("CA", "Canada", "Canada", "Canadá", "Canadá", "Kanada", "加拿大", "カナダ"),
        new("FR", "France", "France", "Francia", "França", "Lafrans", "法国", "フランス"),
        new("GP", "Guadeloupe", "Guadeloupe", "Guadalupe", "Guadalupe", "Gwadloup", "瓜德罗普", "グアドループ"),
        new("MQ", "Martinique", "Martinique", "Martinica", "Martinica", "Matinik", "马提尼克", "マルティニーク"),
        new("GF", "French Guiana", "Guyane", "Guayana Francesa", "Guiana Francesa", "Giyàn", "法属圭亚那", "フランス領ギアナ"),
        new("RE", "Réunion", "La Réunion", "Reunión", "Reunião", "Larenyon", "留尼汪", "レユニオン"),
        new("MU", "Mauritius", "Maurice", "Mauricio", "Maurícia", "Moris", "毛里求斯", "モーリシャス"),
        new("SC", "Seychelles", "Seychelles", "Seychelles", "Seicheles", "Sechèl", "塞舌尔", "セーシェル"),
        new("MF", "Saint-Martin (French side)", "Saint-Martin (partie française)", "San Martín (parte francesa)", "São Martinho (parte francesa)", "Sen Maten (bò fransè)", "法属圣马丁", "サン・マルタン（フランス領）")
        {
            Cities = ["Marigot", "Grand-Case", "Quartier-d'Orléans (French Quarter)", "Sandy Ground", "Baie-Nettlé",
                "Concordia", "Saint-James", "Agrément", "Cul-de-Sac", "Orient Bay (Baie Orientale)", "Oyster Pond",
                "Anse Marcel", "Friar's Bay", "Colombier", "Rambaud", "Bellevue", "Terres-Basses", "Mont Vernon"],
        },
        new("SX", "Sint Maarten (Dutch side)", "Sint Maarten (partie néerlandaise)", "Sint Maarten (parte neerlandesa)", "São Martinho (parte neerlandesa)", "Sen Maten (bò olandè)", "荷属圣马丁", "シント・マールテン（オランダ領）")
        {
            Cities = ["Philipsburg", "Simpson Bay", "Cole Bay", "Cupecoy", "Maho", "Lowlands", "Dutch Quarter",
                "Middle Region", "Little Bay", "Cay Hill", "South Reward", "Sentry Hill", "St. Peters", "Belvedere",
                "Madame Estate", "Ebenezer", "Oyster Pond", "Pointe Blanche", "Upper Prince's Quarter",
                "Lower Prince's Quarter"],
        },
        new("DM", "Dominica", "Dominique", "Dominica", "Dominica", "Dominik", "多米尼克", "ドミニカ国"),
        new("LC", "Saint Lucia", "Sainte-Lucie", "Santa Lucía", "Santa Lúcia", "Sent Lisi", "圣卢西亚", "セントルシア"),
        new("DO", "Dominican Republic", "République dominicaine", "República Dominicana", "República Dominicana", "Repiblik Dominikèn", "多米尼加共和国", "ドミニカ共和国"),
        new("CU", "Cuba", "Cuba", "Cuba", "Cuba", "Kiba", "古巴", "キューバ"),
        new("JM", "Jamaica", "Jamaïque", "Jamaica", "Jamaica", "Jamayik", "牙买加", "ジャマイカ"),
        new("BS", "Bahamas", "Bahamas", "Bahamas", "Bahamas", "Bayamas", "巴哈马", "バハマ"),
        new("TC", "Turks and Caicos", "Îles Turques-et-Caïques", "Islas Turcas y Caicos", "Turcas e Caicos", "Zile Tik ak Kayik", "特克斯和凯科斯群岛", "タークス・カイコス諸島"),
        new("TT", "Trinidad and Tobago", "Trinité-et-Tobago", "Trinidad y Tobago", "Trinidad e Tobago", "Trinidad ak Tobago", "特立尼达和多巴哥", "トリニダード・トバゴ"),
        new("GD", "Grenada", "Grenade", "Granada", "Granada", "Grenad", "格林纳达", "グレナダ"),
        new("BB", "Barbados", "Barbade", "Barbados", "Barbados", "Babad", "巴巴多斯", "バルバドス"),
        new("SR", "Suriname", "Suriname", "Surinam", "Suriname", "Sirinam", "苏里南", "スリナム"),
        new("BR", "Brazil", "Brésil", "Brasil", "Brasil", "Brezil", "巴西", "ブラジル"),
        new("CL", "Chile", "Chili", "Chile", "Chile", "Chili", "智利", "チリ"),
        new("MX", "Mexico", "Mexique", "México", "México", "Meksik", "墨西哥", "メキシコ"),
        new("CV", "Cape Verde", "Cap-Vert", "Cabo Verde", "Cabo Verde", "Kap Vè", "佛得角", "カーボベルデ"),
        new("BE", "Belgium", "Belgique", "Bélgica", "Bélgica", "Bèljik", "比利时", "ベルギー"),
        new("CH", "Switzerland", "Suisse", "Suiza", "Suíça", "Swis", "瑞士", "スイス"),
        new("GB", "United Kingdom", "Royaume-Uni", "Reino Unido", "Reino Unido", "Wayòm Ini", "英国", "イギリス"),
        new("ES", "Spain", "Espagne", "España", "Espanha", "Espay", "西班牙", "スペイン"),
        new("PT", "Portugal", "Portugal", "Portugal", "Portugal", "Pòtigal", "葡萄牙", "ポルトガル"),
    ];

    /// <summary>Countries that have suggested towns, with them.</summary>
    public static IReadOnlyList<(string Code, string[] Cities)> WithCities() =>
        List.Where(c => c.Cities.Length > 0).Select(c => (c.Code, c.Cities.Distinct().ToArray())).ToArray();

    public static bool IsKnown(string? code) => code is not null && List.Any(c => c.Code == code);

    public static string Name(string code, string lang) =>
        List.FirstOrDefault(c => c.Code == code) is { } c
            ? lang switch { "fr" => c.Fr, "es" => c.Es, "pt" => c.Pt, "ht" => c.Ht, "zh" => c.Zh, "ja" => c.Ja, _ => c.En }
            : code;

    /// <summary>Every country as (code, name in that language), sorted by name.</summary>
    public static IReadOnlyList<(string Code, string Name)> All(string lang) =>
        List.Select(c => (c.Code, Name(c.Code, lang))).OrderBy(c => c.Item2, StringComparer.Create(
            System.Globalization.CultureInfo.InvariantCulture, true)).ToArray();
}
