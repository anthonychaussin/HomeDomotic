using Npgsql;
using NpgsqlTypes;
using System.Text.Json;
namespace HomeDomotic.Infrastructure;

public sealed class Store(IConfiguration config) : IDeviceStore
{
    private static readonly HashSet<string> Metrics =
    [
        "temperature", "humidity", "illuminance", "battery", "occupancy", "presence", "tamper", "battery_low",
        "contact",
        "position", "brightness", "color_temp",
        "power", "energy", "current", "voltage"
    ];
    private string Cs => config.GetConnectionString("Local") ?? throw new InvalidOperationException("ConnectionStrings:Local manquant.");
    public async Task InitializeAsync()
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            create table if not exists devices(id text primary key,name text not null,state jsonb not null default '{}'::jsonb,updated_at timestamptz not null default now());
            alter table devices add column if not exists zigbee_model text;
            create table if not exists linky_reports(
                id bigint generated always as identity primary key,device_id text not null references devices(id) on delete cascade,
                recorded_at timestamptz not null default now(),payload jsonb not null);
            create index if not exists linky_reports_time_idx on linky_reports(recorded_at);
            create table if not exists linky_daily(
                device_id text not null references devices(id) on delete cascade,day date not null,property text not null,
                first_at timestamptz not null,last_at timestamptz not null,
                first_value double precision not null,last_value double precision not null,samples bigint not null,
                primary key(device_id,day,property));
            alter table devices add column if not exists reported_power text;
            alter table devices add column if not exists power_reported_at timestamptz;
            alter table devices add column if not exists availability text not null default 'unknown';
            alter table devices add column if not exists state_fresh boolean not null default true;
            alter table devices add column if not exists custom_name text;
            alter table devices add column if not exists capabilities jsonb not null default '[]'::jsonb;
            alter table devices add column if not exists ieee_address text;
            alter table devices add column if not exists mqtt_name text;
            alter table devices add column if not exists discovered_type text;
            alter table devices add column if not exists needs_review boolean not null default false;
            create unique index if not exists devices_ieee_address_uidx on devices(ieee_address) where ieee_address is not null;
            create index if not exists devices_mqtt_name_idx on devices(mqtt_name);
            create table if not exists device_deletions(id text primary key, deleted_at timestamptz not null default now());
            create table if not exists scenarios(id uuid primary key,name text not null,trigger_device_id text not null,trigger_property text not null,trigger_value jsonb not null,action_device_id text not null,action_property text not null,action_value jsonb not null);
            alter table scenarios add column if not exists trigger_operator text not null default 'eq';
            create table if not exists metric_events(
                id bigint generated always as identity primary key,device_id text not null references devices(id) on delete cascade,
                property text not null,value jsonb not null,recorded_at timestamptz not null default now());
            create index if not exists metric_events_device_time_idx on metric_events(device_id,recorded_at desc);
            create index if not exists metric_events_time_idx on metric_events(recorded_at);
            create table if not exists metric_hourly(
                device_id text not null references devices(id) on delete cascade,property text not null,bucket_start timestamptz not null,
                change_count bigint not null default 0,min_value double precision,max_value double precision,last_value double precision,
                activation_count bigint not null default 0,updated_at timestamptz not null default now(),
                primary key(device_id,property,bucket_start));
            alter table metric_hourly add column if not exists remote_synced_at timestamptz;
            create index if not exists metric_hourly_time_idx on metric_hourly(bucket_start);
            create index if not exists metric_hourly_updated_idx on metric_hourly(updated_at);
            create table if not exists learning_events(
                id bigint generated always as identity primary key,
                device_id text not null references devices(id) on delete cascade,
                kind text not null,value text not null,recorded_at timestamptz not null default now());
            create index if not exists learning_events_time_idx on learning_events(recorded_at);
            """, db); await cmd.ExecuteNonQueryAsync();
    }
    /// <summary>
    /// Mémorise l’état des lampes au premier lancement du serveur après un redémarrage du Pi, avant toute
    /// réception Zigbee. Une lampe déjà coupée au mur est ignorée : son prochain allumage doit rester libre.
    /// </summary>
    public async Task PrepareLightRecoveryAsync(string? bootId = null)
    {
        if (bootId is null && !OperatingSystem.IsLinux()) return;
        await using var db = new NpgsqlConnection(Cs);
        await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            insert into runtime_facts(key,value)
            select 'local:boot-power:' || d.id, jsonb_build_object('boot', @boot, 'state',
              case when i.issued > coalesce(d.power_reported_at,d.updated_at) or coalesce(d.reported_power,d.state->>'state') is null
                   then i.power else coalesce(d.reported_power,d.state->>'state') end,
              'intent', (select value->>'issued' from runtime_facts where key='local:power-intent:' || d.id))
            from devices d
            left join lateral (
              select (value->>'issued')::timestamptz issued, value->'payload'->>'state' power
              from runtime_facts where key in ('local:power-intent:' || d.id,'local:intent:' || d.id)
              and value->>'status'='published' and value->'payload'->>'state' in ('ON','OFF')
              order by issued desc limit 1
            ) i on true
            where d.availability <> 'offline'
              and exists(select 1 from config_items c where c.kind='assignment' and not c.deleted
                         and c.data->>'deviceId'=d.id and c.data->>'role'='light')
            on conflict(key) do update set value=excluded.value,updated_at=now()
            where runtime_facts.value->>'boot' is distinct from @boot
            """, db);
        cmd.Parameters.AddWithValue("boot", bootId ?? HostBoot.Id());
        await cmd.ExecuteNonQueryAsync();
    }
    public async Task<List<Device>> GetDevicesAsync()
    {
        var result = new List<Device>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            select d.id,coalesce(d.custom_name,d.name),d.state::text,
              greatest(d.updated_at,coalesce((select max(c.edited_at) from config_items c where c.kind='assignment' and c.data->>'deviceId'=d.id),d.updated_at)),
              d.availability,d.state_fresh,
              exists(select 1 from config_items c where c.kind='assignment' and not c.deleted
                and c.data->>'deviceId'=d.id and c.data->>'role'='light'),d.capabilities::text,
              d.ieee_address,d.mqtt_name,d.discovered_type,d.needs_review
            from devices d order by coalesce(d.custom_name,d.name)
            """, db);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var availability = r.GetString(4); var fresh = r.GetBoolean(5);
            var state = DeviceStatePolicy.EffectiveState(r.GetString(2), r.GetBoolean(6) ? "light" : null, availability, fresh);
            result.Add(new(r.GetString(0), r.GetString(1), state, r.GetFieldValue<DateTimeOffset>(3), availability, fresh,
                DeviceStatePolicy.PowerProbablyCut(r.GetBoolean(6) ? "light" : null, availability),
                System.Text.Json.JsonSerializer.Deserialize<List<DeviceCapability>>(r.GetString(7),
                    System.Text.Json.JsonSerializerOptions.Web) ?? [],
                r.IsDBNull(8) ? null : r.GetString(8),
                r.IsDBNull(9) ? null : r.GetString(9),
                r.IsDBNull(10) ? null : r.GetString(10),
                !r.IsDBNull(11) && r.GetBoolean(11)));
        }
        return result;
    }
    public async Task<bool> DeviceExistsAsync(string id)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync(); await using var cmd = new NpgsqlCommand("select exists(select 1 from devices where id=@id)", db);
        cmd.Parameters.AddWithValue("id", id); return (bool)(await cmd.ExecuteScalarAsync())!;
    }
    public async Task<bool> DeleteDeviceAsync(string id)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        await using var delete = new NpgsqlCommand("delete from devices where id=@id", db, tx);
        delete.Parameters.AddWithValue("id", id);
        if (await delete.ExecuteNonQueryAsync() == 0) return false;
        await using var pending = new NpgsqlCommand("insert into device_deletions(id) values(@id) on conflict(id) do update set deleted_at=now()", db, tx);
        pending.Parameters.AddWithValue("id", id); await pending.ExecuteNonQueryAsync();
        await tx.CommitAsync(); return true;
    }
    public async Task<List<string>> PendingDeviceDeletionsAsync()
    {
        var ids = new List<string>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select id from device_deletions order by deleted_at", db);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) ids.Add(reader.GetString(0));
        return ids;
    }
    public async Task MarkDeviceDeletionSyncedAsync(string id)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("delete from device_deletions where id=@id", db);
        cmd.Parameters.AddWithValue("id", id); await cmd.ExecuteNonQueryAsync();
    }
    public async Task UpsertDeviceAsync(string id, string name, string? model = null)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync(); await using var cmd = new NpgsqlCommand("insert into devices(id,name,zigbee_model) values(@id,@name,@model) on conflict(id) do update set name=excluded.name,zigbee_model=coalesce(excluded.zigbee_model,devices.zigbee_model),updated_at=now() where devices.name is distinct from excluded.name or (excluded.zigbee_model is not null and devices.zigbee_model is distinct from excluded.zigbee_model)", db);
        cmd.Parameters.AddWithValue("model", NpgsqlDbType.Text, (object?)model ?? DBNull.Value);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("name", name); await cmd.ExecuteNonQueryAsync();
        await using var clear = new NpgsqlCommand("delete from device_deletions where id=@id", db);
        clear.Parameters.AddWithValue("id", id); await clear.ExecuteNonQueryAsync();
    }

    public async Task UpsertDiscoveredDeviceAsync(DeviceUpsertIntent intent)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            insert into devices(id,name,zigbee_model,ieee_address,mqtt_name,discovered_type,needs_review,capabilities)
            values(@id,@name,@model,@ieee,@mqtt,@dtype,@review,@caps::jsonb)
            on conflict(id) do update set
              name=case when devices.custom_name is null then excluded.name else devices.name end,
              zigbee_model=coalesce(excluded.zigbee_model,devices.zigbee_model),
              ieee_address=coalesce(excluded.ieee_address,devices.ieee_address),
              mqtt_name=excluded.mqtt_name,
              discovered_type=excluded.discovered_type,
              needs_review=excluded.needs_review,
              capabilities=excluded.capabilities,
              updated_at=now()
            """, db);
        cmd.Parameters.AddWithValue("id", intent.Id);
        cmd.Parameters.AddWithValue("name", intent.DisplayName);
        cmd.Parameters.AddWithValue("model", NpgsqlDbType.Text, (object?)intent.ModelId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ieee", intent.IeeeAddress);
        cmd.Parameters.AddWithValue("mqtt", intent.MqttName);
        cmd.Parameters.AddWithValue("dtype", intent.DiscoveredTypeId);
        cmd.Parameters.AddWithValue("review", intent.NeedsReview);
        cmd.Parameters.AddWithValue("caps", System.Text.Json.JsonSerializer.Serialize(intent.Capabilities, System.Text.Json.JsonSerializerOptions.Web));
        await cmd.ExecuteNonQueryAsync();
        await using var clear = new NpgsqlCommand("delete from device_deletions where id=@id", db);
        clear.Parameters.AddWithValue("id", intent.Id); await clear.ExecuteNonQueryAsync();
    }

    public async Task<IReadOnlyList<KnownDeviceKey>> ListKnownDeviceKeysAsync()
    {
        var list = new List<KnownDeviceKey>();
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select id,ieee_address,mqtt_name from devices", db);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            list.Add(new KnownDeviceKey(
                r.GetString(0),
                r.IsDBNull(1) ? null : r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2)));
        return list;
    }

    public async Task<string?> GetMqttNameAsync(string id)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select coalesce(mqtt_name,id) from devices where id=@id", db);
        cmd.Parameters.AddWithValue("id", id);
        return await cmd.ExecuteScalarAsync() as string;
    }

    public async Task SetDeviceCapabilitiesAsync(string id, IReadOnlyList<DeviceCapability> capabilities)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("update devices set capabilities=@capabilities,updated_at=now() where id=@id and capabilities<>@capabilities", db);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.Add("capabilities", NpgsqlDbType.Jsonb).Value = System.Text.Json.JsonSerializer.Serialize(
            capabilities, System.Text.Json.JsonSerializerOptions.Web);
        await cmd.ExecuteNonQueryAsync();
    }
    public async Task<bool> RenameDeviceAsync(string id, string name)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("update devices set custom_name=@name,updated_at=now() where id=@id", db);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("name", name);
        return await cmd.ExecuteNonQueryAsync() > 0;
    }
    public async Task<StateChange?> ApplyStateAsync(string id, JsonElement state, bool retained = false)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync(); await using var tx = await db.BeginTransactionAsync();
        string? oldJson = null; string availability = "unknown"; bool fresh = true; bool light = false; bool plug = false; bool linky = false;
        await using (var read = new NpgsqlCommand("""
            select d.state::text,d.availability,d.state_fresh,
              exists(select 1 from config_items c where c.kind='assignment' and not c.deleted
                and c.data->>'deviceId'=d.id and c.data->>'role'='light'),
              exists(select 1 from config_items c where c.kind='assignment' and not c.deleted
                and c.data->>'deviceId'=d.id and c.data->>'role'='plug'),
              coalesce(d.zigbee_model='ZLinky_TIC',false)
            from devices d where d.id=@id for update
            """, db, tx))
        {
            read.Parameters.AddWithValue("id", id);
            await using var row = await read.ExecuteReaderAsync();
            if (await row.ReadAsync())
            {
                oldJson = row.GetString(0); availability = row.GetString(1); fresh = row.GetBoolean(2);
                light = row.GetBoolean(3); plug = row.GetBoolean(4); linky = row.GetBoolean(5);
            }
        }
        if (oldJson is null) return null;
        if (linky && !retained)
        {
            await using var archive = new NpgsqlCommand("insert into linky_reports(device_id,payload) values(@id,@payload)", db, tx);
            archive.Parameters.AddWithValue("id", id);
            archive.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, state.GetRawText());
            await archive.ExecuteNonQueryAsync();
        }
        if (!retained && light && state.TryGetProperty("state", out var power) && power.ValueKind == JsonValueKind.String &&
            power.GetString() is "ON" or "OFF")
        {
            await using var report = new NpgsqlCommand("update devices set power_reported_at=now(),reported_power=@power where id=@id", db, tx);
            report.Parameters.AddWithValue("id", id);
            report.Parameters.AddWithValue("power", power.GetString()!);
            await report.ExecuteNonQueryAsync();
        }
        var previousState = DeviceStatePolicy.EffectiveState(oldJson, light ? "light" : null, availability, fresh);
        using var old = JsonDocument.Parse(oldJson);
        var changed = false;
        foreach (var p in state.EnumerateObject())
        {
            if (old.RootElement.TryGetProperty(p.Name, out var before) && JsonElement.DeepEquals(before, p.Value))
            {
                // Ces mesures sont exclues du cache MQTT : leur présence correspond
                // à un relevé reçu, même si la valeur est identique.
                if ((p.Name is "temperature" or "humidity") && p.Value.ValueKind == JsonValueKind.Number)
                {
                    await using var sample = new NpgsqlCommand("""
                        insert into metric_hourly(device_id,property,bucket_start,change_count,min_value,max_value,last_value,activation_count)
                        values(@id,@property,date_trunc('hour',now()),0,@value,@value,@value,0)
                        on conflict(device_id,property,bucket_start) do nothing
                        """, db, tx);
                    sample.Parameters.AddWithValue("id", id);
                    sample.Parameters.AddWithValue("property", p.Name);
                    sample.Parameters.AddWithValue("value", p.Value.GetDouble());
                    await sample.ExecuteNonQueryAsync();
                }
                continue;
            }
            changed = true;
            // Lumières / prises : ON/OFF (1/0) ; brightness / color_temp / power / energy / current / voltage
            // et volets position passent par Metrics (nombres).
            if ((light || plug) && p.Name == "state" && p.Value.ValueKind == JsonValueKind.String &&
                p.Value.GetString() is { } powerState && powerState is "ON" or "OFF")
            {
                var on = powerState == "ON";
                var metricJson = on ? "true" : "false";
                await using (var ev = new NpgsqlCommand("insert into metric_events(device_id,property,value) values(@id,@property,@value)", db, tx))
                {
                    ev.Parameters.AddWithValue("id", id);
                    ev.Parameters.AddWithValue("property", "state");
                    ev.Parameters.AddWithValue("value", NpgsqlDbType.Jsonb, metricJson);
                    await ev.ExecuteNonQueryAsync();
                }
                long switchActivation = on && (!old.RootElement.TryGetProperty("state", out var prevPower) ||
                    prevPower.ValueKind != JsonValueKind.String || prevPower.GetString() != "ON") ? 1 : 0;
                await using var hourSwitch = new NpgsqlCommand("""
                    insert into metric_hourly(device_id,property,bucket_start,change_count,min_value,max_value,last_value,activation_count)
                    values(@id,'state',date_trunc('hour',now()),1,@value,@value,@value,@activation)
                    on conflict(device_id,property,bucket_start) do update set
                    change_count=metric_hourly.change_count+1,min_value=least(metric_hourly.min_value,excluded.min_value),
                    max_value=greatest(metric_hourly.max_value,excluded.max_value),last_value=excluded.last_value,
                    activation_count=metric_hourly.activation_count+excluded.activation_count,updated_at=now()
                    """, db, tx);
                hourSwitch.Parameters.AddWithValue("id", id);
                hourSwitch.Parameters.AddWithValue("value", on ? 1.0 : 0.0);
                hourSwitch.Parameters.AddWithValue("activation", switchActivation);
                await hourSwitch.ExecuteNonQueryAsync();
                continue;
            }
            if ((!linky && !Metrics.Contains(p.Name)) || p.Value.ValueKind is not (JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)) continue;
            await using (var ev = new NpgsqlCommand("insert into metric_events(device_id,property,value) values(@id,@property,@value)", db, tx))
            {
                ev.Parameters.AddWithValue("id", id); ev.Parameters.AddWithValue("property", p.Name); ev.Parameters.AddWithValue("value", NpgsqlDbType.Jsonb, p.Value.GetRawText()); await ev.ExecuteNonQueryAsync();
            }
            double value = p.Value.ValueKind == JsonValueKind.Number ? p.Value.GetDouble() : p.Value.ValueKind == JsonValueKind.True ? 1 : 0;
            long activation = p.Value.ValueKind == JsonValueKind.True && (!old.RootElement.TryGetProperty(p.Name, out var previous) || previous.ValueKind != JsonValueKind.True) ? 1 : 0;
            await using var hourMetric = new NpgsqlCommand("""
                insert into metric_hourly(device_id,property,bucket_start,change_count,min_value,max_value,last_value,activation_count)
                values(@id,@property,date_trunc('hour',now()),1,@value,@value,@value,@activation)
                on conflict(device_id,property,bucket_start) do update set
                change_count=metric_hourly.change_count+1,min_value=least(metric_hourly.min_value,excluded.min_value),
                max_value=greatest(metric_hourly.max_value,excluded.max_value),last_value=excluded.last_value,
                activation_count=metric_hourly.activation_count+excluded.activation_count,updated_at=now()
                """, db, tx);
            hourMetric.Parameters.AddWithValue("id", id); hourMetric.Parameters.AddWithValue("property", p.Name);
            hourMetric.Parameters.AddWithValue("value", value); hourMetric.Parameters.AddWithValue("activation", activation); await hourMetric.ExecuteNonQueryAsync();
        }
        if (changed || availability != "online" || !fresh)
        {
            await using var update = new NpgsqlCommand("update devices set state=state || @state,availability='online',state_fresh=true,updated_at=now() where id=@id returning state::text", db, tx);
            update.Parameters.AddWithValue("id", id); update.Parameters.AddWithValue("state", NpgsqlDbType.Jsonb, state.GetRawText());
            var current = (string)(await update.ExecuteScalarAsync())!;
            if (availability != "online") await InsertLearningAsync(db, tx, id, "availability", "online");
            if (light || plug)
            {
                using var beforeDoc = JsonDocument.Parse(previousState);
                using var afterDoc = JsonDocument.Parse(current);
                var beforeValue = beforeDoc.RootElement.TryGetProperty("state", out var b) ? b.GetString() : null;
                var afterValue = afterDoc.RootElement.TryGetProperty("state", out var a) ? a.GetString() : null;
                if (afterValue is "ON" or "OFF" && beforeValue != afterValue)
                    await InsertLearningAsync(db, tx, id, "state", afterValue);
            }
            await tx.CommitAsync();
            var change = DeviceStatePolicy.Change(previousState, current);
            return change is null ? null : change with {
                ReportedLightOn = DeviceStatePolicy.ReportedPlainLightOn(old.RootElement, state)
            };
        }
        await tx.CommitAsync(); return null;
    }
    public async Task<StateChange?> ApplyAvailabilityAsync(string id, string availability)
    {
        if (availability is not ("online" or "offline")) throw new ArgumentException("Disponibilité invalide.");
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        string? raw = null; string beforeAvailability = "unknown"; bool fresh = true; bool light = false;
        await using (var read = new NpgsqlCommand("""
            select d.state::text,d.availability,d.state_fresh,
              exists(select 1 from config_items c where c.kind='assignment' and not c.deleted
                and c.data->>'deviceId'=d.id and c.data->>'role'='light')
            from devices d where d.id=@id for update
            """, db, tx))
        {
            read.Parameters.AddWithValue("id", id);
            await using var row = await read.ExecuteReaderAsync();
            if (await row.ReadAsync()) { raw = row.GetString(0); beforeAvailability = row.GetString(1); fresh = row.GetBoolean(2); light = row.GetBoolean(3); }
        }
        if (raw is null || beforeAvailability == availability) return null;
        var role = light ? "light" : null;
        var previous = DeviceStatePolicy.EffectiveState(raw, role, beforeAvailability, fresh);
        var afterFresh = availability == "offline" ? false : fresh;
        await using (var update = new NpgsqlCommand("update devices set availability=@availability,state_fresh=@fresh,updated_at=now() where id=@id", db, tx))
        {
            update.Parameters.AddWithValue("id", id); update.Parameters.AddWithValue("availability", availability);
            update.Parameters.AddWithValue("fresh", afterFresh); await update.ExecuteNonQueryAsync();
        }
        if (light) await InsertLearningAsync(db, tx, id, "availability", availability);
        await tx.CommitAsync();
        return DeviceStatePolicy.Change(previous, DeviceStatePolicy.EffectiveState(raw, role, availability, afterFresh));
    }
    public async Task<List<MetricHour>> GetMetricHoursAsync(string? deviceId = null, int hours = 48)
    {
        var result = new List<MetricHour>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select device_id,property,bucket_start,change_count,min_value,max_value,last_value,activation_count,updated_at from metric_hourly where bucket_start>=now()-@hours*interval '1 hour' and (@id is null or device_id=@id) order by bucket_start desc,device_id,property", db);
        cmd.Parameters.AddWithValue("hours", hours); cmd.Parameters.Add("id", NpgsqlDbType.Text).Value = (object?)deviceId ?? DBNull.Value;
        await using var r = await cmd.ExecuteReaderAsync(); while (await r.ReadAsync()) result.Add(new(r.GetString(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2), r.GetInt64(3), r.IsDBNull(4) ? null : r.GetDouble(4), r.IsDBNull(5) ? null : r.GetDouble(5), r.IsDBNull(6) ? null : r.GetDouble(6), r.GetInt64(7), r.GetFieldValue<DateTimeOffset>(8))); return result;
    }
    public async Task<List<MetricHour>> GetMetricHoursUpdatedSinceAsync(DateTimeOffset since)
    {
        var result = new List<MetricHour>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select device_id,property,bucket_start,change_count,min_value,max_value,last_value,activation_count,updated_at from metric_hourly where updated_at>@since order by updated_at,device_id,property,bucket_start", db);
        cmd.Parameters.AddWithValue("since", since);
        await using var r = await cmd.ExecuteReaderAsync(); while (await r.ReadAsync()) result.Add(new(r.GetString(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2), r.GetInt64(3), r.IsDBNull(4) ? null : r.GetDouble(4), r.IsDBNull(5) ? null : r.GetDouble(5), r.IsDBNull(6) ? null : r.GetDouble(6), r.GetInt64(7), r.GetFieldValue<DateTimeOffset>(8))); return result;
    }
    public async Task<List<MetricHour>> GetClosedEnvironmentHoursPendingSyncAsync()
    {
        var result = new List<MetricHour>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            select device_id,property,bucket_start,change_count,min_value,max_value,last_value,activation_count,updated_at
            from metric_hourly
            where property in ('temperature','humidity') and change_count>0
              and bucket_start<date_trunc('hour',now()) and remote_synced_at is null
            order by bucket_start,device_id,property limit 100
            """, db);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) result.Add(new(r.GetString(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2), r.GetInt64(3), r.IsDBNull(4) ? null : r.GetDouble(4), r.IsDBNull(5) ? null : r.GetDouble(5), r.IsDBNull(6) ? null : r.GetDouble(6), r.GetInt64(7), r.GetFieldValue<DateTimeOffset>(8)));
        return result;
    }
    public async Task MarkEnvironmentHoursSyncedAsync(IReadOnlyList<MetricHour> hours)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        foreach (var hour in hours)
        {
            await using var cmd = new NpgsqlCommand("""
                update metric_hourly set remote_synced_at=now()
                where device_id=@id and property=@property and bucket_start=@bucket
                  and updated_at=@updated and remote_synced_at is null
                """, db);
            cmd.Parameters.AddWithValue("id", hour.DeviceId);
            cmd.Parameters.AddWithValue("property", hour.Property);
            cmd.Parameters.AddWithValue("bucket", hour.BucketStart);
            cmd.Parameters.AddWithValue("updated", hour.UpdatedAt);
            await cmd.ExecuteNonQueryAsync();
        }
    }
    public async Task<List<MetricEvent>> GetMetricEventsAsync(string id, int limit = 100)
    {
        var result = new List<MetricEvent>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select property,value::text,recorded_at from metric_events where device_id=@id order by recorded_at desc,id desc limit @limit", db);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(); while (await r.ReadAsync()) result.Add(new(r.GetString(0), JsonDocument.Parse(r.GetString(1)).RootElement.Clone(), r.GetFieldValue<DateTimeOffset>(2))); return result;
    }
    public async Task<MetricEventsPage> GetMetricEventsInRangeAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        IReadOnlyList<string> properties,
        int limit = 50000,
        IReadOnlyList<string>? powerDeviceIds = null)
    {
        var result = new List<MetricEventRow>();
        var truncated = new List<string>();
        if (properties.Count == 0 || from >= to) return new MetricEventsPage(result, truncated, new Dictionary<string, int>());
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        // Sparse (T/HR/contact…) budget large ; power sous-échantillonné à 1 point / appareil / minute.
        // powerDeviceIds non null → restreindre power à ces ids (vide = aucun power).
        var capped = Math.Clamp(limit, 1, 100_000);
        var wantsPower = properties.Contains("power") && (powerDeviceIds is null || powerDeviceIds.Count > 0);
        var sparse = properties.Where(p => p != "power").ToArray();
        var sparseLimit = wantsPower ? Math.Max(capped - 20_000, 20_000) : capped;
        var powerLimit = wantsPower ? 20_000 : 0;

        if (sparse.Length > 0)
        {
            var before = result.Count;
            await AppendMetricEventsAsync(db, result, from, to, sparse, sparseLimit, downsampleMinute: false, deviceIds: null);
            if (result.Count - before >= sparseLimit) truncated.Add("sparse");
        }
        if (powerLimit > 0)
        {
            var before = result.Count;
            await AppendMetricEventsAsync(db, result, from, to, ["power"], powerLimit, downsampleMinute: true, deviceIds: powerDeviceIds);
            if (result.Count - before >= powerLimit) truncated.Add("power");
        }

        result.Sort((a, b) =>
        {
            var c = a.RecordedAt.CompareTo(b.RecordedAt);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.DeviceId, b.DeviceId);
            return c != 0 ? c : string.CompareOrdinal(a.Property, b.Property);
        });
        var counts = result.GroupBy(r => r.Property).ToDictionary(g => g.Key, g => g.Count());
        return new MetricEventsPage(result, truncated, counts);
    }

    private static async Task AppendMetricEventsAsync(
        NpgsqlConnection db,
        List<MetricEventRow> result,
        DateTimeOffset from,
        DateTimeOffset to,
        string[] properties,
        int limit,
        bool downsampleMinute,
        IReadOnlyList<string>? deviceIds)
    {
        var filterDevices = deviceIds is { Count: > 0 };
        var deviceClause = filterDevices ? " and device_id = any(@ids)" : "";
        var sql = downsampleMinute
            ? $"""
            select device_id, property, value::text, recorded_at from (
              select distinct on (device_id, date_trunc('minute', recorded_at))
                device_id, property, value::text, recorded_at
              from metric_events
              where recorded_at >= @from and recorded_at <= @to
                and property = any(@props){deviceClause}
              order by device_id, date_trunc('minute', recorded_at), recorded_at desc
            ) d
            order by recorded_at, device_id, property
            limit @limit
            """
            : $"""
            select device_id, property, value::text, recorded_at
            from metric_events
            where recorded_at >= @from and recorded_at <= @to
              and property = any(@props){deviceClause}
            order by recorded_at, device_id, property
            limit @limit
            """;
        await using var cmd = new NpgsqlCommand(sql, db);
        cmd.Parameters.AddWithValue("from", from);
        cmd.Parameters.AddWithValue("to", to);
        cmd.Parameters.Add(new NpgsqlParameter("props", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = properties });
        if (filterDevices)
            cmd.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = deviceIds!.ToArray() });
        cmd.Parameters.AddWithValue("limit", limit);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            double? num = null;
            try
            {
                using var doc = JsonDocument.Parse(r.GetString(2));
                var el = doc.RootElement;
                if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var d)) num = d;
                else if (el.ValueKind == JsonValueKind.True) num = 1;
                else if (el.ValueKind == JsonValueKind.False) num = 0;
                else if (el.ValueKind == JsonValueKind.String && el.GetString() is { } s)
                {
                    if (s is "ON" or "true" or "True") num = 1;
                    else if (s is "OFF" or "false" or "False") num = 0;
                    else if (double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed)) num = parsed;
                }
            }
            catch { /* valeur non numérique */ }
            result.Add(new(r.GetString(0), r.GetString(1), num, r.GetFieldValue<DateTimeOffset>(3)));
        }
    }
    public async Task PruneHistoryAsync()
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        // Au-delà de 30 jours, le compteur ne garde qu'une consommation par jour (index de début et de fin).
        // Seuls des jours locaux entiers sont regroupés, dans la même transaction que leur effacement.
        await using var tx = await db.BeginTransactionAsync();
        await using (var linky = new NpgsqlCommand("""
            with removed as (
                delete from linky_reports
                where recorded_at<date_trunc('day',(now()-interval '30 days') at time zone 'Europe/Berlin') at time zone 'Europe/Berlin'
                returning id,device_id,recorded_at,payload
            ), measurements as (
                select device_id,(recorded_at at time zone 'Europe/Berlin')::date as day,field.key,recorded_at,id,
                       (field.value::text)::double precision as value
                from removed cross join lateral jsonb_each(payload) field
                where jsonb_typeof(field.value)='number' and field.key ~ '^current_(tier[0-9]+_)?summ_delivered$'
            )
            insert into linky_daily(device_id,day,property,first_at,last_at,first_value,last_value,samples)
            select device_id,day,key,min(recorded_at),max(recorded_at),
                   (array_agg(value order by recorded_at,id))[1],(array_agg(value order by recorded_at desc,id desc))[1],count(*)
            from measurements group by device_id,day,key
            on conflict(device_id,day,property) do update set
                first_value=case when excluded.first_at<linky_daily.first_at then excluded.first_value else linky_daily.first_value end,
                last_value=case when excluded.last_at>linky_daily.last_at then excluded.last_value else linky_daily.last_value end,
                first_at=least(linky_daily.first_at,excluded.first_at),last_at=greatest(linky_daily.last_at,excluded.last_at),
                samples=linky_daily.samples+excluded.samples
            """, db, tx)) await linky.ExecuteNonQueryAsync();
        await using var cmd = new NpgsqlCommand("delete from metric_events where recorded_at<now()-interval '30 days';delete from learning_events where recorded_at<now()-interval '30 days';delete from metric_hourly where bucket_start<now()-interval '2 years'", db, tx); await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
    }
    private static async Task InsertLearningAsync(NpgsqlConnection db, NpgsqlTransaction tx, string id, string kind, string value)
    {
        await using var cmd = new NpgsqlCommand("insert into learning_events(device_id,kind,value) values(@id,@kind,@value)", db, tx);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("kind", kind);
        cmd.Parameters.AddWithValue("value", value); await cmd.ExecuteNonQueryAsync();
    }
    public async Task RecordCommandAsync(string deviceId, string source, DateTimeOffset at)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("insert into learning_events(device_id,kind,value,recorded_at) values(@id,'command',@source,@at)", db);
        cmd.Parameters.AddWithValue("id", deviceId); cmd.Parameters.AddWithValue("source", source);
        cmd.Parameters.AddWithValue("at", at); await cmd.ExecuteNonQueryAsync();
    }
    public async Task<List<LearningObservation>> GetLearningObservationsAsync(DateTimeOffset since)
    {
        var result = new List<LearningObservation>();
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            select device_id,kind,value,recorded_at from learning_events where recorded_at>=@since
            union all
            select device_id,property,value::text,recorded_at from metric_events
              where recorded_at>=@since and property in ('occupancy','presence','illuminance')
            order by recorded_at
            """, db);
        cmd.Parameters.AddWithValue("since", since);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) result.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetFieldValue<DateTimeOffset>(3)));
        return result;
    }
    public async Task<bool> WasLightTurnedOnSinceAsync(string deviceId, DateTimeOffset since)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select exists(select 1 from learning_events where device_id=@id and kind='state' and value='ON' and recorded_at>@since)", db);
        cmd.Parameters.AddWithValue("id", deviceId); cmd.Parameters.AddWithValue("since", since);
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task<bool> CoverOverriddenSinceAsync(string deviceId, DateTimeOffset since)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            select exists(select 1 from learning_events where device_id=@id and kind='command'
                and value in ('manual','android') and recorded_at>=@since)
                or exists(select 1 from metric_events e where e.device_id=@id and e.property='position'
                  and e.recorded_at>=@since and jsonb_typeof(e.value)='number' and e.value >
                      (select prev.value from metric_events prev where prev.device_id=e.device_id and prev.property='position'
                       and jsonb_typeof(prev.value)='number' and (prev.recorded_at,prev.id)<(e.recorded_at,e.id)
                       order by prev.recorded_at desc,prev.id desc limit 1))
            """, db);
        cmd.Parameters.AddWithValue("id", deviceId); cmd.Parameters.AddWithValue("since", since);
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task<bool> SensorChangedSinceAsync(string deviceId, DateTimeOffset since)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            select exists(select 1 from metric_events where device_id=@id and property in ('occupancy','presence') and recorded_at>=@since)
                or exists(select 1 from learning_events where device_id=@id and kind='availability' and recorded_at>=@since)
            """, db);
        cmd.Parameters.AddWithValue("id", deviceId); cmd.Parameters.AddWithValue("since", since);
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task<bool> WasOccupiedSinceAsync(string deviceId, DateTimeOffset since, DateTimeOffset? until = null)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            select exists(select 1 from metric_events where device_id=@id and property in ('occupancy','presence')
              and value='true'::jsonb and recorded_at>=@since and recorded_at<=@until)
            """, db);
        cmd.Parameters.AddWithValue("id", deviceId); cmd.Parameters.AddWithValue("since", since); cmd.Parameters.AddWithValue("until", until ?? DateTimeOffset.UtcNow);
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task<DateTimeOffset?> LastPresenceClearAtAsync(string deviceId)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            select max(recorded_at) from metric_events
              where device_id=@id and property in ('occupancy','presence') and value='false'::jsonb
            """, db);
        cmd.Parameters.AddWithValue("id", deviceId);
        var value = await cmd.ExecuteScalarAsync();
        return value is DateTimeOffset at ? at : value is DateTime dt ? new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc)) : null;
    }
    public async Task<List<Scenario>> GetScenariosAsync()
    {
        var result = new List<Scenario>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select id,name,trigger_device_id,trigger_property,trigger_value::text,action_device_id,action_property,action_value::text,trigger_operator from scenarios order by name", db);
        await using var r = await cmd.ExecuteReaderAsync(); while (await r.ReadAsync()) result.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), JsonDocument.Parse(r.GetString(4)).RootElement.Clone(), r.GetString(5), r.GetString(6), JsonDocument.Parse(r.GetString(7)).RootElement.Clone(), r.GetString(8))); return result;
    }
    public async Task<Scenario> AddScenarioAsync(ScenarioRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 100 || !Validation.ValidId(request.TriggerDeviceId) || !Validation.ValidProperty(request.TriggerProperty) || !Validation.ValidId(request.ActionDeviceId) || !Validation.ValidProperty(request.ActionProperty) || !ScenarioEvaluator.ValidOperator(request.TriggerOperator) || request.TriggerValue.ValueKind is JsonValueKind.Undefined or JsonValueKind.Object or JsonValueKind.Array || request.TriggerOperator != "eq" && request.TriggerValue.ValueKind != JsonValueKind.Number || !Validation.ValidActionValue(request.ActionProperty, request.ActionValue)) throw new ArgumentException("Scénario invalide. Pour un seuil, utiliser une valeur numérique JSON.");
        if (request.TriggerDeviceId == request.ActionDeviceId && request.TriggerProperty == request.ActionProperty) throw new ArgumentException("Un scénario ne peut pas commander sa propre propriété de déclenchement.");
        var s = new Scenario(Guid.NewGuid(), request.Name.Trim(), request.TriggerDeviceId, request.TriggerProperty, request.TriggerValue.Clone(), request.ActionDeviceId, request.ActionProperty, request.ActionValue.Clone(), request.TriggerOperator);
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync(); await using var cmd = new NpgsqlCommand("insert into scenarios(id,name,trigger_device_id,trigger_property,trigger_value,action_device_id,action_property,action_value,trigger_operator) values(@id,@name,@td,@tp,@tv,@ad,@ap,@av,@op)", db);
        cmd.Parameters.AddWithValue("id", s.Id); cmd.Parameters.AddWithValue("name", s.Name); cmd.Parameters.AddWithValue("td", s.TriggerDeviceId); cmd.Parameters.AddWithValue("tp", s.TriggerProperty); cmd.Parameters.AddWithValue("tv", NpgsqlDbType.Jsonb, s.TriggerValue.GetRawText()); cmd.Parameters.AddWithValue("ad", s.ActionDeviceId); cmd.Parameters.AddWithValue("ap", s.ActionProperty); cmd.Parameters.AddWithValue("av", NpgsqlDbType.Jsonb, s.ActionValue.GetRawText()); cmd.Parameters.AddWithValue("op", s.TriggerOperator); await cmd.ExecuteNonQueryAsync(); return s;
    }
    public async Task<bool> DeleteScenarioAsync(Guid id) { await using var db = new NpgsqlConnection(Cs); await db.OpenAsync(); await using var cmd = new NpgsqlCommand("delete from scenarios where id=@id", db); cmd.Parameters.AddWithValue("id", id); return await cmd.ExecuteNonQueryAsync() > 0; }
}

