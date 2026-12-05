namespace HomeDomotic.Domain;

public sealed record LuxAdjustment(DateTimeOffset At, double Lux, int Target, int Direction, string Lamps);

public static class LuxControl
{
    public static int Step(double lux, int target, DateTimeOffset now, string lamps, LuxAdjustment? prior)
    {
        if (!double.IsFinite(lux) || lux < 0 || target <= 0) return 0;
        var error = target - lux;
        var direction = Math.Sign(error);
        var continuing = prior is not null && prior.Target == target && prior.Lamps == lamps && prior.Direction == direction;
        if (Math.Abs(error) <= target * (continuing ? 0.05 : 0.10)) return 0;
        if (prior is not null && now - prior.At < TimeSpan.FromSeconds(45)) return 0;
        // Attendre une réponse mesurable ; une ombre ou un capteur mal placé ne doit pas entraîner une suite de commandes.
        if (continuing && direction * (lux - prior!.Lux) < 4 && Math.Abs(lux - prior.Lux) < target * 0.15) return 0;
        return direction * Math.Clamp((int)Math.Ceiling(Math.Abs(error) / target * 12), 3, 12);
    }
}
