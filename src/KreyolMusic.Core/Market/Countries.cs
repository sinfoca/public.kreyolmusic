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
        new("HT", "Haiti", "Haïti", "Haití", "Haiti", "Ayiti", "海地", "ハイチ")
        {
            Cities = ["Port-au-Prince", "Pétion-Ville", "Delmas", "Carrefour", "Tabarre", "Croix-des-Bouquets", "Cap-Haïtien", "Gonaïves", "Les Cayes", "Jacmel", "Saint-Marc", "Jérémie", "Hinche", "Port-de-Paix", "Fort-Liberté", "Miragoâne", "Léogâne", "Petit-Goâve", "Mirebalais", "Ouanaminthe", "Limbé", "Kenscoff", "Arcahaie", "Aquin"],
        },
        new("US", "United States", "États-Unis", "Estados Unidos", "Estados Unidos", "Etazini", "美国", "アメリカ")
        {
            Cities = ["Miami", "North Miami", "Miami Gardens", "Fort Lauderdale", "Fort Myers", "Orlando", "West Palm Beach", "Delray Beach", "Boca Raton", "Tampa", "Jacksonville", "New York", "Brooklyn", "Queens", "Spring Valley", "Newark", "Irvington", "Elizabeth", "Boston", "Brockton", "Cambridge", "Philadelphia", "Atlanta", "Chicago", "Washington", "Houston", "Los Angeles", "New Orleans", "Lafayette", "Baton Rouge", "Lake Charles", "Stamford", "Norwalk"],
        },
        new("CA", "Canada", "Canada", "Canadá", "Canadá", "Kanada", "加拿大", "カナダ")
        {
            Cities = ["Montréal", "Laval", "Longueuil", "Québec", "Gatineau", "Terrebonne", "Repentigny", "Brossard", "Sherbrooke", "Ottawa", "Toronto", "Mississauga", "Brampton", "Calgary", "Edmonton", "Vancouver", "Winnipeg", "Halifax"],
        },
        new("FR", "France", "France", "Francia", "França", "Lafrans", "法国", "フランス")
        {
            Cities = ["Paris", "Saint-Denis", "Montreuil", "Créteil", "Sarcelles", "Évry-Courcouronnes", "Lyon", "Marseille", "Bordeaux", "Toulouse", "Lille", "Nantes", "Strasbourg", "Nice", "Montpellier", "Rennes", "Le Havre", "Rouen"],
        },
        new("GP", "Guadeloupe", "Guadeloupe", "Guadalupe", "Guadalupe", "Gwadloup", "瓜德罗普", "グアドループ")
        {
            Cities = ["Pointe-à-Pitre", "Les Abymes", "Baie-Mahault", "Le Gosier", "Sainte-Anne", "Saint-François", "Le Moule", "Petit-Bourg", "Sainte-Rose", "Capesterre-Belle-Eau", "Basse-Terre", "Lamentin", "Morne-à-l'Eau", "Marie-Galante", "Deshaies", "Bouillante", "Trois-Rivières"],
        },
        new("MQ", "Martinique", "Martinique", "Martinica", "Martinica", "Matinik", "马提尼克", "マルティニーク")
        {
            Cities = ["Fort-de-France", "Le Lamentin", "Schœlcher", "Le Robert", "Le François", "Ducos", "Sainte-Marie", "Le Marin", "Rivière-Pilote", "La Trinité", "Saint-Pierre", "Les Trois-Îlets", "Sainte-Luce", "Le Vauclin", "Saint-Esprit", "Le Diamant"],
        },
        new("GF", "French Guiana", "Guyane", "Guayana Francesa", "Guiana Francesa", "Giyàn", "法属圭亚那", "フランス領ギアナ")
        {
            Cities = ["Cayenne", "Saint-Laurent-du-Maroni", "Matoury", "Kourou", "Rémire-Montjoly", "Macouria", "Mana", "Maripasoula", "Saint-Georges", "Sinnamary"],
        },
        new("RE", "Réunion", "La Réunion", "Reunión", "Reunião", "Larenyon", "留尼汪", "レユニオン")
        {
            Cities = ["Saint-Denis", "Saint-Paul", "Saint-Pierre", "Le Tampon", "Saint-André", "Saint-Louis", "Le Port", "Saint-Benoît", "Saint-Joseph", "Sainte-Marie", "Saint-Leu", "La Possession", "Sainte-Suzanne", "Saint-Gilles-les-Bains", "Cilaos"],
        },
        new("MU", "Mauritius", "Maurice", "Mauricio", "Maurícia", "Moris", "毛里求斯", "モーリシャス")
        {
            Cities = ["Port Louis", "Curepipe", "Quatre Bornes", "Vacoas-Phoenix", "Rose-Hill", "Beau-Bassin", "Mahébourg", "Grand Baie", "Flic en Flac", "Goodlands", "Triolet", "Centre de Flacq", "Rodrigues"],
        },
        new("SC", "Seychelles", "Seychelles", "Seychelles", "Seicheles", "Sechèl", "塞舌尔", "セーシェル")
        {
            Cities = ["Victoria", "Anse Boileau", "Beau Vallon", "Anse Royale", "Takamaka", "Baie Lazare", "Praslin", "La Digue", "Cascade", "Glacis"],
        },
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
        new("DM", "Dominica", "Dominique", "Dominica", "Dominica", "Dominik", "多米尼克", "ドミニカ国")
        {
            Cities = ["Roseau", "Portsmouth", "Marigot", "Grand Bay", "Mahaut", "Canefield", "Castle Bruce", "Salisbury", "La Plaine", "Soufrière", "Wesley"],
        },
        new("LC", "Saint Lucia", "Sainte-Lucie", "Santa Lucía", "Santa Lúcia", "Sent Lisi", "圣卢西亚", "セントルシア")
        {
            Cities = ["Castries", "Gros Islet", "Rodney Bay", "Vieux Fort", "Soufrière", "Micoud", "Dennery", "Anse La Raye", "Laborie", "Choiseul", "Canaries", "Marigot Bay"],
        },
        new("DO", "Dominican Republic", "République dominicaine", "República Dominicana", "República Dominicana", "Repiblik Dominikèn", "多米尼加共和国", "ドミニカ共和国")
        {
            Cities = ["Santo Domingo", "Santiago de los Caballeros", "Puerto Plata", "Punta Cana", "La Romana", "San Pedro de Macorís", "Higüey", "San Francisco de Macorís", "Dajabón", "Barahona", "Bávaro", "Sosúa", "Cabarete"],
        },
        new("CU", "Cuba", "Cuba", "Cuba", "Cuba", "Kiba", "古巴", "キューバ")
        {
            Cities = ["Havana", "Santiago de Cuba", "Camagüey", "Holguín", "Guantánamo", "Santa Clara", "Matanzas", "Cienfuegos", "Pinar del Río", "Las Tunas", "Bayamo"],
        },
        new("JM", "Jamaica", "Jamaïque", "Jamaica", "Jamaica", "Jamayik", "牙买加", "ジャマイカ")
        {
            Cities = ["Kingston", "Montego Bay", "Spanish Town", "Portmore", "Ocho Rios", "Mandeville", "Negril", "May Pen", "Port Antonio", "Savanna-la-Mar"],
        },
        new("BS", "Bahamas", "Bahamas", "Bahamas", "Bahamas", "Bayamas", "巴哈马", "バハマ")
        {
            Cities = ["Nassau", "Freeport", "Marsh Harbour", "George Town", "West End", "Andros Town", "Spanish Wells"],
        },
        new("TC", "Turks and Caicos", "Îles Turques-et-Caïques", "Islas Turcas y Caicos", "Turcas e Caicos", "Zile Tik ak Kayik", "特克斯和凯科斯群岛", "タークス・カイコス諸島")
        {
            Cities = ["Providenciales", "Cockburn Town", "Grace Bay", "Five Cays", "Blue Hills", "Bottle Creek"],
        },
        new("TT", "Trinidad and Tobago", "Trinité-et-Tobago", "Trinidad y Tobago", "Trinidad e Tobago", "Trinidad ak Tobago", "特立尼达和多巴哥", "トリニダード・トバゴ")
        {
            Cities = ["Port of Spain", "San Fernando", "Chaguanas", "Arima", "Point Fortin", "Scarborough", "Couva", "Sangre Grande", "Tunapuna"],
        },
        new("GD", "Grenada", "Grenade", "Granada", "Granada", "Grenad", "格林纳达", "グレナダ")
        {
            Cities = ["St. George's", "Grenville", "Gouyave", "Victoria", "Sauteurs", "Hillsborough", "Grand Anse"],
        },
        new("BB", "Barbados", "Barbade", "Barbados", "Barbados", "Babad", "巴巴多斯", "バルバドス")
        {
            Cities = ["Bridgetown", "Speightstown", "Oistins", "Holetown", "Bathsheba", "St. Lawrence Gap"],
        },
        new("SR", "Suriname", "Suriname", "Surinam", "Suriname", "Sirinam", "苏里南", "スリナム")
        {
            Cities = ["Paramaribo", "Lelydorp", "Nieuw Nickerie", "Moengo", "Albina", "Wageningen"],
        },
        new("BR", "Brazil", "Brésil", "Brasil", "Brasil", "Brezil", "巴西", "ブラジル")
        {
            Cities = ["São Paulo", "Rio de Janeiro", "Brasília", "Manaus", "Porto Alegre", "Curitiba", "Florianópolis", "Belo Horizonte", "Salvador", "Recife", "Fortaleza", "Cuiabá", "Chapecó"],
        },
        new("CL", "Chile", "Chili", "Chile", "Chile", "Chili", "智利", "チリ")
        {
            Cities = ["Santiago", "Valparaíso", "Viña del Mar", "Concepción", "Antofagasta", "Rancagua", "Talca", "Temuco", "Iquique", "Arica"],
        },
        new("MX", "Mexico", "Mexique", "México", "México", "Meksik", "墨西哥", "メキシコ")
        {
            Cities = ["Mexico City", "Tijuana", "Guadalajara", "Monterrey", "Cancún", "Tapachula", "Puebla", "Mérida", "Mexicali"],
        },
        new("CV", "Cape Verde", "Cap-Vert", "Cabo Verde", "Cabo Verde", "Kap Vè", "佛得角", "カーボベルデ")
        {
            Cities = ["Praia", "Mindelo", "Santa Maria", "Assomada", "Espargos", "Sal Rei", "Porto Novo", "São Filipe"],
        },
        new("BE", "Belgium", "Belgique", "Bélgica", "Bélgica", "Bèljik", "比利时", "ベルギー")
        {
            Cities = ["Brussels", "Antwerp", "Liège", "Ghent", "Charleroi", "Namur", "Mons", "Leuven"],
        },
        new("CH", "Switzerland", "Suisse", "Suiza", "Suíça", "Swis", "瑞士", "スイス")
        {
            Cities = ["Geneva", "Zurich", "Lausanne", "Bern", "Basel", "Fribourg", "Neuchâtel", "Lugano"],
        },
        new("GB", "United Kingdom", "Royaume-Uni", "Reino Unido", "Reino Unido", "Wayòm Ini", "英国", "イギリス")
        {
            Cities = ["London", "Birmingham", "Manchester", "Leeds", "Liverpool", "Bristol", "Nottingham", "Leicester", "Glasgow", "Edinburgh"],
        },
        new("ES", "Spain", "Espagne", "España", "Espanha", "Espay", "西班牙", "スペイン")
        {
            Cities = ["Madrid", "Barcelona", "Valencia", "Seville", "Málaga", "Bilbao", "Palma", "Las Palmas", "Zaragoza"],
        },
        new("PT", "Portugal", "Portugal", "Portugal", "Portugal", "Pòtigal", "葡萄牙", "ポルトガル")
        {
            Cities = ["Lisbon", "Porto", "Amadora", "Sintra", "Setúbal", "Faro", "Coimbra", "Braga", "Funchal"],
        },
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
