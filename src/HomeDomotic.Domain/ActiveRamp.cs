namespace HomeDomotic.Domain;

public record ActiveRamp(string DeviceId, int From, int To, DateTimeOffset StartedAt, int DurationSeconds, int LastStep, Guid? AutomationId, string? EventKey, bool Wake = false)
{
    public int Steps => Wake ? DurationSeconds / 5 : 20;

    public int BrightnessAt(int step) => (int)Math.Round(From + (To - From) * (double)step / Steps);

    public string WakeColorAt(int step)
    {
        var fraction = (double)step / Steps;
        var green = (int)Math.Round(120 + 114 * fraction);
        var blue = (int)Math.Round(48 + 151 * fraction);
        return $"#FF{green:X2}{blue:X2}";
    }
}

