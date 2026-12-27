namespace KreyolMusic.Core.Market;

/// <summary>States, provinces, departments and similar divisions of the countries in <see cref="Countries"/>
/// that use them in addresses, by their usual local names. Countries left out have none to choose.</summary>
public static class Regions
{
    private static readonly Dictionary<string, string[]> ByCountry = new()
    {
        ["HT"] = ["Artibonite", "Centre", "Grand'Anse", "Nippes", "Nord", "Nord-Est", "Nord-Ouest", "Ouest", "Sud", "Sud-Est"],
        ["US"] = ["Alabama", "Alaska", "Arizona", "Arkansas", "California", "Colorado", "Connecticut", "Delaware",
            "District of Columbia", "Florida", "Georgia", "Hawaii", "Idaho", "Illinois", "Indiana", "Iowa", "Kansas",
            "Kentucky", "Louisiana", "Maine", "Maryland", "Massachusetts", "Michigan", "Minnesota", "Mississippi",
            "Missouri", "Montana", "Nebraska", "Nevada", "New Hampshire", "New Jersey", "New Mexico", "New York",
            "North Carolina", "North Dakota", "Ohio", "Oklahoma", "Oregon", "Pennsylvania", "Puerto Rico", "Rhode Island",
            "South Carolina", "South Dakota", "Tennessee", "Texas", "U.S. Virgin Islands", "Utah", "Vermont", "Virginia",
            "Washington", "West Virginia", "Wisconsin", "Wyoming"],
        ["CA"] = ["Alberta", "British Columbia", "Manitoba", "New Brunswick", "Newfoundland and Labrador",
            "Northwest Territories", "Nova Scotia", "Nunavut", "Ontario", "Prince Edward Island", "Québec",
            "Saskatchewan", "Yukon"],
        ["FR"] = ["Auvergne-Rhône-Alpes", "Bourgogne-Franche-Comté", "Bretagne", "Centre-Val de Loire", "Corse",
            "Grand Est", "Hauts-de-France", "Île-de-France", "Normandie", "Nouvelle-Aquitaine", "Occitanie",
            "Pays de la Loire", "Provence-Alpes-Côte d'Azur"],
        ["DO"] = ["Azua", "Bahoruco", "Barahona", "Dajabón", "Distrito Nacional", "Duarte", "El Seibo", "Elías Piña",
            "Espaillat", "Hato Mayor", "Hermanas Mirabal", "Independencia", "La Altagracia", "La Romana", "La Vega",
            "María Trinidad Sánchez", "Monseñor Nouel", "Monte Cristi", "Monte Plata", "Pedernales", "Peravia",
            "Puerto Plata", "Samaná", "San Cristóbal", "San José de Ocoa", "San Juan", "San Pedro de Macorís",
            "Sánchez Ramírez", "Santiago", "Santiago Rodríguez", "Santo Domingo", "Valverde"],
        ["CU"] = ["Artemisa", "Camagüey", "Ciego de Ávila", "Cienfuegos", "Granma", "Guantánamo", "Holguín",
            "Isla de la Juventud", "La Habana", "Las Tunas", "Matanzas", "Mayabeque", "Pinar del Río", "Sancti Spíritus",
            "Santiago de Cuba", "Villa Clara"],
        ["JM"] = ["Clarendon", "Hanover", "Kingston", "Manchester", "Portland", "St. Andrew", "St. Ann", "St. Catherine",
            "St. Elizabeth", "St. James", "St. Mary", "St. Thomas", "Trelawny", "Westmoreland"],
        ["DM"] = ["Saint Andrew", "Saint David", "Saint George", "Saint John", "Saint Joseph", "Saint Luke", "Saint Mark",
            "Saint Patrick", "Saint Paul", "Saint Peter"],
        ["LC"] = ["Anse la Raye", "Canaries", "Castries", "Choiseul", "Dennery", "Gros Islet", "Laborie", "Micoud",
            "Soufrière", "Vieux Fort"],
        ["GD"] = ["Carriacou and Petite Martinique", "Saint Andrew", "Saint David", "Saint George", "Saint John",
            "Saint Mark", "Saint Patrick"],
        ["BR"] = ["Acre", "Alagoas", "Amapá", "Amazonas", "Bahia", "Ceará", "Distrito Federal", "Espírito Santo", "Goiás",
            "Maranhão", "Mato Grosso", "Mato Grosso do Sul", "Minas Gerais", "Pará", "Paraíba", "Paraná", "Pernambuco",
            "Piauí", "Rio de Janeiro", "Rio Grande do Norte", "Rio Grande do Sul", "Rondônia", "Roraima",
            "Santa Catarina", "São Paulo", "Sergipe", "Tocantins"],
        ["CL"] = ["Antofagasta", "Arica y Parinacota", "Atacama", "Aysén", "Biobío", "Coquimbo", "La Araucanía",
            "Los Lagos", "Los Ríos", "Magallanes", "Maule", "Metropolitana de Santiago", "Ñuble", "O'Higgins",
            "Tarapacá", "Valparaíso"],
        ["MX"] = ["Aguascalientes", "Baja California", "Baja California Sur", "Campeche", "Chiapas", "Chihuahua",
            "Ciudad de México", "Coahuila", "Colima", "Durango", "Estado de México", "Guanajuato", "Guerrero", "Hidalgo",
            "Jalisco", "Michoacán", "Morelos", "Nayarit", "Nuevo León", "Oaxaca", "Puebla", "Querétaro", "Quintana Roo",
            "San Luis Potosí", "Sinaloa", "Sonora", "Tabasco", "Tamaulipas", "Tlaxcala", "Veracruz", "Yucatán", "Zacatecas"],
        ["CV"] = ["Boa Vista", "Brava", "Fogo", "Maio", "Sal", "Santiago", "Santo Antão", "São Nicolau", "São Vicente"],
        ["BE"] = ["Bruxelles-Capitale / Brussels", "Vlaanderen", "Wallonie"],
        ["CH"] = ["Aargau", "Appenzell Ausserrhoden", "Appenzell Innerrhoden", "Basel-Landschaft", "Basel-Stadt", "Bern",
            "Fribourg", "Genève", "Glarus", "Graubünden", "Jura", "Luzern", "Neuchâtel", "Nidwalden", "Obwalden",
            "Schaffhausen", "Schwyz", "Solothurn", "St. Gallen", "Thurgau", "Ticino", "Uri", "Valais", "Vaud", "Zug", "Zürich"],
        ["GB"] = ["England", "Northern Ireland", "Scotland", "Wales"],
        ["ES"] = ["Andalucía", "Aragón", "Asturias", "Canarias", "Cantabria", "Castilla y León", "Castilla-La Mancha",
            "Cataluña", "Ceuta", "Comunidad de Madrid", "Comunidad Valenciana", "Extremadura", "Galicia", "Illes Balears",
            "La Rioja", "Melilla", "Murcia", "Navarra", "País Vasco"],
        ["PT"] = ["Açores", "Aveiro", "Beja", "Braga", "Bragança", "Castelo Branco", "Coimbra", "Évora", "Faro", "Guarda",
            "Leiria", "Lisboa", "Madeira", "Portalegre", "Porto", "Santarém", "Setúbal", "Viana do Castelo", "Vila Real", "Viseu"],
        ["TT"] = ["Arima", "Chaguanas", "Couva–Tabaquite–Talparo", "Diego Martin", "Mayaro–Rio Claro", "Penal–Debe",
            "Point Fortin", "Port of Spain", "Princes Town", "San Fernando", "San Juan–Laventille", "Sangre Grande",
            "Siparia", "Tobago", "Tunapuna–Piarco"],
    };

    /// <summary>The country's divisions, or none.</summary>
    public static IReadOnlyList<string> Of(string? countryCode) =>
        countryCode is not null && ByCountry.TryGetValue(countryCode, out var list) ? list : [];

    /// <summary>Countries that have divisions to choose from.</summary>
    public static IEnumerable<(string Code, IReadOnlyList<string> Regions)> All() =>
        ByCountry.Select(kv => (kv.Key, (IReadOnlyList<string>)kv.Value));

    /// <summary>The division as listed (any case), or null when the country has none of that name.</summary>
    public static string? Clean(string? countryCode, string? region)
    {
        if (string.IsNullOrWhiteSpace(region)) return null;
        var r = region.Trim();
        return Of(countryCode).FirstOrDefault(x => string.Equals(x, r, StringComparison.OrdinalIgnoreCase));
    }
}
