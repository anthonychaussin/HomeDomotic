using System.Globalization;

namespace HomeDomotic.Infrastructure;

/// <summary>
/// Démarrage courant du Pi, sans dépendre de l’heure : après une coupure, l’horloge reste fausse
/// jusqu’au retour d’Internet.
/// </summary>
public static class HostBoot
{
    public static string Id() => File.ReadAllText("/proc/sys/kernel/random/boot_id").Trim();

    public static TimeSpan Uptime() => TimeSpan.FromSeconds(
        double.Parse(File.ReadAllText("/proc/uptime").Split(' ')[0], CultureInfo.InvariantCulture));
}
