using Xunit;

namespace HomeDomotic.Tests;

/// <summary>
/// Garde-fou documentaire : la logique de distance thermique vit dans
/// <c>web/src/lib/thermalDistance.ts</c> (récupérée du Pi). Ce test assure
/// que les assets critiques du plan thermique restent présents dans le dépôt.
/// </summary>
public sealed class ThermalDistanceParityNoteTests
{
    [Fact]
    public void ThermalPlan_sources_are_tracked()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var files = new[]
        {
            Path.Combine(root, "web", "src", "lib", "thermalDistance.ts"),
            Path.Combine(root, "web", "src", "pages", "ThermalPlan.tsx"),
            Path.Combine(root, "web", "src", "assets", "maison.svg"),
        };
        foreach (var f in files)
            Assert.True(File.Exists(f), $"Manquant : {f}");
    }
}
