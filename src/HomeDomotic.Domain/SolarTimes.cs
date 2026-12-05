namespace HomeDomotic.Domain;

public static class SolarTimes
{
    public static (DateTimeOffset Sunrise, DateTimeOffset Sunset)? ForDate(DateOnly date, double latitude, double longitude)
    {
        if (latitude is < -90 or > 90 || longitude is < -180 or > 180) return null;
        DateTimeOffset? Calculate(bool sunrise)
        {
            const double radians = Math.PI / 180;
            var day = date.DayNumber - new DateOnly(date.Year, 1, 1).DayNumber + 1;
            var longitudeHour = longitude / 15;
            var approximate = day + ((sunrise ? 6 : 18) - longitudeHour) / 24;
            var meanAnomaly = .9856 * approximate - 3.289;
            var trueLongitude = Normalize(meanAnomaly + 1.916 * Math.Sin(meanAnomaly * radians)
                + .020 * Math.Sin(2 * meanAnomaly * radians) + 282.634);
            var ascension = Normalize(Math.Atan(.91764 * Math.Tan(trueLongitude * radians)) / radians);
            ascension += Math.Floor(trueLongitude / 90) * 90 - Math.Floor(ascension / 90) * 90;
            ascension /= 15;
            var sinDeclination = .39782 * Math.Sin(trueLongitude * radians);
            var cosDeclination = Math.Cos(Math.Asin(sinDeclination));
            var cosineHour = (Math.Cos(90.833 * radians) - sinDeclination * Math.Sin(latitude * radians)) /
                (cosDeclination * Math.Cos(latitude * radians));
            if (cosineHour is < -1 or > 1 || double.IsNaN(cosineHour)) return null;
            var hour = (sunrise ? 360 - Math.Acos(cosineHour) / radians : Math.Acos(cosineHour) / radians) / 15;
            var utcHour = hour + ascension - .06571 * approximate - 6.622 - longitudeHour;
            utcHour = (utcHour % 24 + 24) % 24;
            return new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddHours(utcHour);
        }
        var rise = Calculate(true); var set = Calculate(false);
        return rise is not null && set is not null ? (rise.Value, set.Value) : null;
    }

    private static double Normalize(double degrees) => (degrees % 360 + 360) % 360;
}
