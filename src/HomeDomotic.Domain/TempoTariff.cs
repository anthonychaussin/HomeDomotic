namespace HomeDomotic.Domain;

/// <summary>Lecture Tempo (mode standard Linky) : 6 registres couleur × creuses/pleines.</summary>
public static class TempoTariff
{
    public const string Bleu = "Bleu";
    public const string Blanc = "Blanc";
    public const string Rouge = "Rouge";
    public const string Creuses = "Creuses";
    public const string Pleines = "Pleines";

    /// <summary>Abonnement mensuel TTC Tempo (ex. 6 kVA) — grille Anthony août 2026.</summary>
    public const double DefaultSubscriptionMonthly = 15.80;

    /// <summary>Prix TTC €/kWh Tempo (grille Anthony, août 2026) — hors abonnement, modifiables.</summary>
    public static IReadOnlyDictionary<string, double> DefaultPrices { get; } = new Dictionary<string, double>
    {
        ["bleuHc"] = 0.1356,
        ["bleuHp"] = 0.1654,
        ["blancHc"] = 0.1536,
        ["blancHp"] = 0.1921,
        ["rougeHc"] = 0.1615,
        ["rougeHp"] = 0.7295
    };

    public static readonly (int Tier, string Color, string Period, string PriceKey)[] Registers =
    [
        (1, Bleu, Creuses, "bleuHc"),
        (2, Bleu, Pleines, "bleuHp"),
        (3, Blanc, Creuses, "blancHc"),
        (4, Blanc, Pleines, "blancHp"),
        (5, Rouge, Creuses, "rougeHc"),
        (6, Rouge, Pleines, "rougeHp")
    ];

    public static string? ColorFromCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var t = code.Trim().ToUpperInvariant();
        if (t is "----" or "-" or "NULL" or "UNKNOWN") return null;
        if (t.Contains("ROUG", StringComparison.Ordinal) || t.Contains("RED", StringComparison.Ordinal) || t.EndsWith("JR", StringComparison.Ordinal))
            return Rouge;
        if (t.Contains("BLAN", StringComparison.Ordinal) || t.Contains("WHIT", StringComparison.Ordinal) || t.EndsWith("JW", StringComparison.Ordinal))
            return Blanc;
        if (t.Contains("BLEU", StringComparison.Ordinal) || t.Contains("BLUE", StringComparison.Ordinal) || t.EndsWith("JB", StringComparison.Ordinal))
            return Bleu;
        return null;
    }

    public static string? PeriodFromCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var t = code.Trim().ToUpperInvariant();
        if (t.StartsWith("HC", StringComparison.Ordinal) || t.Contains("CREUSE", StringComparison.Ordinal)) return Creuses;
        if (t.StartsWith("HP", StringComparison.Ordinal) || t.Contains("PLEINE", StringComparison.Ordinal)) return Pleines;
        return null;
    }

    public static string? TodayColor(string? currentPrice, string? tariffPeriod, string? activeRegister) =>
        ColorFromCode(currentPrice) ?? ColorFromCode(tariffPeriod) ?? ColorFromCode(activeRegister);

    public static string? TomorrowColor(string? tomorrowColor) => ColorFromCode(tomorrowColor);

    public static string Label(int tier)
    {
        var row = Registers.FirstOrDefault(r => r.Tier == tier);
        return row.Tier == 0 ? "Registre " + tier : row.Color + " · " + row.Period;
    }

    public static string PriceKey(int tier) =>
        Registers.FirstOrDefault(r => r.Tier == tier).PriceKey ?? "";

    public static IReadOnlyDictionary<string, double> ResolvePrices(IReadOnlyDictionary<string, double>? configured)
    {
        var map = new Dictionary<string, double>(DefaultPrices);
        if (configured is null) return map;
        foreach (var (key, value) in configured)
            if (map.ContainsKey(key) && value is >= 0 and <= 10) map[key] = value;
        return map;
    }

    public static double? CostEuros(int tier, double? kwh, IReadOnlyDictionary<string, double> prices)
    {
        if (kwh is null || !double.IsFinite(kwh.Value)) return null;
        var key = PriceKey(tier);
        return key.Length == 0 || !prices.TryGetValue(key, out var rate) ? null : kwh.Value * rate;
    }

    /// <summary>Prorata d’abonnement mensuel sur une durée observée (jours, fraction OK).</summary>
    public static double SubscriptionProrata(double monthlyEuros, double periodDays)
    {
        if (!double.IsFinite(monthlyEuros) || monthlyEuros < 0 || !double.IsFinite(periodDays) || periodDays <= 0)
            return 0;
        return monthlyEuros * (periodDays / 30.436875);
    }

    public static double ResolveSubscription(double? configured) =>
        configured is >= 0 and <= 200 && double.IsFinite(configured.Value)
            ? configured.Value
            : DefaultSubscriptionMonthly;
}
