namespace HomeDomotic.Domain;

public static class EastWindowHeat
{
    public static bool Hold(double indoorC, bool wasHot) => indoorC >= 29 || wasHot && indoorC > 28.5;

    public static bool FacesMorningSun(DateTimeOffset at, DateTimeOffset rise, DateTimeOffset set) =>
        at >= rise && at < rise + (set - rise) / 2;

    /// <summary>Stub C3 : moitié après-midi du jour solaire (exposition ouest). Pas encore branché au moteur.</summary>
    public static bool FacesAfternoonSun(DateTimeOffset at, DateTimeOffset rise, DateTimeOffset set) =>
        at >= rise + (set - rise) / 2 && at < set;
}
