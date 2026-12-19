using Npgsql;

namespace HomeDomotic.Infrastructure;

public sealed class LinkyStatistics(IConfiguration config)
{
    public sealed record SeriesPoint(DateTimeOffset Hour, string Property, DateTimeOffset Start, DateTimeOffset End,
        double First, double Last, double Minimum, double Maximum, double Average, long Samples, bool Daily);

    public async Task<List<SeriesPoint>> ReadAsync(string deviceId, DateTimeOffset since, CancellationToken token)
    {
        await using var db = new NpgsqlConnection(config.GetConnectionString("Local"));
        await db.OpenAsync(token);
        await using var cmd = new NpgsqlCommand("""
            with measurements as (
                select date_trunc('hour',recorded_at) as hour, recorded_at,id,field.key,
                       (field.value::text)::double precision as value
                from linky_reports cross join lateral jsonb_each(payload) field
                where device_id=@id and recorded_at>=@since and jsonb_typeof(field.value)='number'
                    and (field.key in ('apparent_power','current_summ_delivered','rms_current')
                         or field.key ~ '^current_tier[0-9]+_summ_delivered$')
            )
            select hour,key,min(recorded_at),max(recorded_at),
                   (array_agg(value order by recorded_at,id))[1],(array_agg(value order by recorded_at desc,id desc))[1],
                   min(value),max(value),avg(value),count(*),false
            from measurements group by hour,key
            union all
            -- Jours regroupés (plus de 30 jours) : un seul point, placé à minuit heure locale.
            select day::timestamp at time zone 'Europe/Berlin',property,first_at,last_at,first_value,last_value,
                   first_value,last_value,(first_value+last_value)/2,samples,true
            from linky_daily where device_id=@id and day::timestamp at time zone 'Europe/Berlin'>=@since
            order by 1,2
            """, db);
        cmd.Parameters.AddWithValue("id", deviceId);
        cmd.Parameters.AddWithValue("since", since.ToUniversalTime());
        var points = new List<SeriesPoint>();
        await using var reader = await cmd.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
            points.Add(new(reader.GetFieldValue<DateTimeOffset>(0), reader.GetString(1),
                reader.GetFieldValue<DateTimeOffset>(2), reader.GetFieldValue<DateTimeOffset>(3),
                reader.GetDouble(4), reader.GetDouble(5), reader.GetDouble(6), reader.GetDouble(7),
                reader.GetDouble(8), reader.GetInt64(9), reader.GetBoolean(10)));
        return points;
    }
}
