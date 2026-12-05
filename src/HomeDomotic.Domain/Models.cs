using System.Text.Json;
namespace HomeDomotic.Domain;

public static partial class Validation
{
    public static bool ValidId(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 100 && !s.Contains('/') && !s.Contains('#') && !s.Contains('+');
    public static bool ValidProperty(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 50 && MyRegex.IsMatch(s);
    public static bool ValidActionValue(string property, JsonElement value)
    {
        if (property == "color")
        {
            if (value.ValueKind != JsonValueKind.Object) return false;
            var entries = value.EnumerateObject().ToArray();
            return entries.Length == 1 && entries[0].Name == "hex" &&
                entries[0].Value.ValueKind == JsonValueKind.String &&
                MyRegex1.IsMatch(entries[0].Value.GetString() ?? "");
        }
        // Sirène : mode string ou objet warning Z2M.
        if (property == "warning")
            return value.ValueKind is JsonValueKind.String or JsonValueKind.Object or JsonValueKind.Null;
        return value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null;
    }

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*$")]
    private static partial System.Text.RegularExpressions.Regex MyRegex { get; }

    [System.Text.RegularExpressions.GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial System.Text.RegularExpressions.Regex MyRegex1 { get; }
}

