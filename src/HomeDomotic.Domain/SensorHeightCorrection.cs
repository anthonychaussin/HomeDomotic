namespace HomeDomotic.Domain;

/// <summary>
/// Correction verticale des mesures T/HR pour la carte thermique.
/// T_corr = T + G × (h_ref − h_capteur) ; HR via point de rosée Magnus (a=17.62, b=243.12).
/// </summary>
public static class SensorHeightCorrection
{
    public const double DefaultReferenceHeightM = 1.1;
    public const double DefaultGradientCPerM = 1.0;
    public const double MagnusA = 17.62;
    public const double MagnusB = 243.12;

    public static double CorrectTemperature(double tempC, double heightM, double referenceHeightM = DefaultReferenceHeightM, double gradientCPerM = DefaultGradientCPerM)
        => tempC + gradientCPerM * (referenceHeightM - heightM);

    public static double DewPointMagnus(double tempC, double rhPercent, double a = MagnusA, double b = MagnusB)
    {
        var rh = Math.Clamp(rhPercent, 1e-6, 100);
        var alpha = Math.Log(rh / 100) + a * tempC / (b + tempC);
        return b * alpha / (a - alpha);
    }

    public static double RelativeHumidityAt(double tempC, double dewPointC, double a = MagnusA, double b = MagnusB)
    {
        var expTd = Math.Exp(a * dewPointC / (b + dewPointC));
        var expT = Math.Exp(a * tempC / (b + tempC));
        return Math.Clamp(100 * (expTd / expT), 0, 100);
    }

    public static (double TempC, double? Humidity) Correct(
        double tempC,
        double? humidity,
        double heightM,
        double referenceHeightM = DefaultReferenceHeightM,
        double gradientCPerM = DefaultGradientCPerM)
    {
        var tCorr = CorrectTemperature(tempC, heightM, referenceHeightM, gradientCPerM);
        if (humidity is null) return (tCorr, null);
        var td = DewPointMagnus(tempC, humidity.Value);
        return (tCorr, RelativeHumidityAt(tCorr, td));
    }
}
