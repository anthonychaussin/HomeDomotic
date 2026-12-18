using Npgsql;
using NpgsqlTypes;
using System.Text.Json;

namespace HomeDomotic.Infrastructure;

public sealed class ConfigStore(IConfiguration config) : IConfigStore
{
    private sealed record RuleSnapshot(long Version, IReadOnlyList<(Guid Id, AutomationRule Rule)> Rules);
    private RuleSnapshot? ruleSnapshot;
    private long ruleVersion;
    private string Cs => config.GetConnectionString("Local") ?? throw new InvalidOperationException("ConnectionStrings:Local manquant.");
    public async Task InitializeAsync()
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            create table if not exists config_items(
              id uuid primary key,kind text not null,data jsonb not null,
              edited_at timestamptz not null,deleted boolean not null default false,
              origin text not null);
            create index if not exists config_items_kind_idx on config_items(kind) where not deleted;
            create table if not exists automation_runs(
              id bigint generated always as identity primary key,automation_id uuid not null,
              event_key text not null,started_at timestamptz not null default now(),
              status text not null,details jsonb not null default '{}'::jsonb,
              unique(automation_id,event_key));
            create index if not exists automation_runs_time_idx on automation_runs(started_at desc);
            create table if not exists runtime_facts(
              key text primary key,value jsonb not null,updated_at timestamptz not null default now());
            create table if not exists active_ramps(
              device_id text primary key,from_value integer not null,to_value integer not null,
              started_at timestamptz not null,duration_seconds integer not null,last_step integer not null default 0,
              automation_id uuid,event_key text);
            alter table active_ramps add column if not exists automation_id uuid;
            alter table active_ramps add column if not exists event_key text;
            alter table active_ramps add column if not exists wake boolean not null default false;
            create table if not exists decision_log(
              id bigint generated always as identity primary key,
              at timestamptz not null default now(),
              kind text not null, subject text not null, outcome text not null,
              reason text not null, details jsonb not null default '{}'::jsonb);
            create index if not exists decision_log_time_idx on decision_log(at desc);
            """, db); await cmd.ExecuteNonQueryAsync();
        await using var migrate = new NpgsqlCommand("""
            insert into config_items(id,kind,data,edited_at,deleted,origin)
            select id,'automation',jsonb_build_object(
              'schemaVersion',1,'name',name,'enabled',true,
              'trigger',jsonb_build_object('kind','device.changed','deviceId',trigger_device_id,
                'property',trigger_property,'operator',trigger_operator,'value',trigger_value),
              'conditions',jsonb_build_object('all',jsonb_build_array()),
              'actions',jsonb_build_array(jsonb_build_object('kind','device.set','deviceId',action_device_id,
                'property',action_property,'value',action_value))),
              now(),false,'legacy'
            from scenarios on conflict(id) do nothing;
            """, db); await migrate.ExecuteNonQueryAsync();
    }
    public async Task<List<ConfigItem>> ListAsync(string? kind = null, bool includeDeleted = false)
    {
        var result = new List<ConfigItem>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select id,kind,data::text,edited_at,deleted,origin from config_items where (@kind is null or kind=@kind) and (@deleted or not deleted) order by edited_at desc,id", db);
        cmd.Parameters.Add("kind", NpgsqlDbType.Text).Value = (object?)kind ?? DBNull.Value;
        cmd.Parameters.AddWithValue("deleted", includeDeleted);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) using (var doc = JsonDocument.Parse(r.GetString(2)))
            result.Add(new(r.GetGuid(0), r.GetString(1), doc.RootElement.Clone(), r.GetFieldValue<DateTimeOffset>(3), r.GetBoolean(4), r.GetString(5)));
        return result;
    }
    public async Task<IReadOnlyList<(Guid Id, AutomationRule Rule)>> RulesAsync()
    {
        while (true)
        {
            var version = Interlocked.Read(ref ruleVersion);
            var snapshot = Volatile.Read(ref ruleSnapshot);
            if (snapshot?.Version == version) return snapshot.Rules;
            var rules = (await ListAsync("automation"))
                .Select(item => (item.Id, AutomationRule.Parse(item.Data))).ToArray();
            if (version != Interlocked.Read(ref ruleVersion)) continue;
            Volatile.Write(ref ruleSnapshot, new RuleSnapshot(version, rules));
            return rules;
        }
    }
    public async Task<ConfigItem?> FindAsync(Guid id)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select kind,data::text,edited_at,deleted,origin from config_items where id=@id", db);
        cmd.Parameters.AddWithValue("id", id);
        await using var row = await cmd.ExecuteReaderAsync();
        if (!await row.ReadAsync()) return null;
        using var data = JsonDocument.Parse(row.GetString(1));
        return new(id, row.GetString(0), data.RootElement.Clone(), row.GetFieldValue<DateTimeOffset>(2), row.GetBoolean(3), row.GetString(4));
    }
    public async Task<ConfigItem> SaveLocalAsync(Guid? id, ConfigInput input)
    {
        ConfigValidator.Validate(input.Kind, input.Data);
        if (id is not null)
        {
            var current = await FindAsync(id.Value);
            if (current?.Deleted == true) throw new ArgumentException("Cet élément a été supprimé définitivement.");
            if (current is not null && current.Kind != input.Kind) throw new ArgumentException("Le type d'un élément existant ne peut pas changer.");
        }
        var item = new ConfigItem(id ?? Guid.NewGuid(), input.Kind, input.Data.Clone(), DateTimeOffset.UtcNow, false, "pi");
        await MergeAsync(item); return item;
    }
    public async Task<bool> DeleteLocalAsync(Guid id)
    {
        var old = await FindAsync(id); if (old is null || old.Deleted) return false;
        await MergeAsync(old with { Deleted = true, EditedAt = DateTimeOffset.UtcNow, Origin = "pi" });
        return true;
    }
    public async Task MergeAsync(ConfigItem item)
    {
        if (!item.Deleted) ConfigValidator.Validate(item.Kind, item.Data);
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            insert into config_items(id,kind,data,edited_at,deleted,origin)
            values(@id,@kind,@data,@edited,@deleted,@origin)
            on conflict(id) do update set kind=excluded.kind,data=excluded.data,
              edited_at=excluded.edited_at,deleted=excluded.deleted,origin=excluded.origin
            where not config_items.deleted and
              (excluded.deleted or excluded.edited_at>config_items.edited_at or
               (excluded.edited_at=config_items.edited_at and excluded.origin>config_items.origin))
            """, db);
        cmd.Parameters.AddWithValue("id", item.Id); cmd.Parameters.AddWithValue("kind", item.Kind);
        cmd.Parameters.AddWithValue("data", NpgsqlDbType.Jsonb, item.Data.GetRawText());
        cmd.Parameters.AddWithValue("edited", item.EditedAt); cmd.Parameters.AddWithValue("deleted", item.Deleted);
        cmd.Parameters.AddWithValue("origin", item.Origin);
        if (await cmd.ExecuteNonQueryAsync() > 0 && item.Kind == "automation")
            Interlocked.Increment(ref ruleVersion);
    }
    public async Task<bool> BeginRunAsync(Guid automationId, string eventKey, JsonElement details)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("insert into automation_runs(automation_id,event_key,status,details) values(@id,@key,'started',@details) on conflict do nothing", db);
        cmd.Parameters.AddWithValue("id", automationId); cmd.Parameters.AddWithValue("key", eventKey);
        cmd.Parameters.AddWithValue("details", NpgsqlDbType.Jsonb, details.GetRawText());
        return await cmd.ExecuteNonQueryAsync() > 0;
    }
    public async Task FinishRunAsync(Guid automationId, string eventKey, string status, string details)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("update automation_runs set status=@status,details=@details where automation_id=@id and event_key=@key", db);
        cmd.Parameters.AddWithValue("id", automationId); cmd.Parameters.AddWithValue("key", eventKey);
        cmd.Parameters.AddWithValue("status", status); cmd.Parameters.AddWithValue("details", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(details));
        await cmd.ExecuteNonQueryAsync();
    }
    public async Task<List<AutomationRun>> RunsAsync(int limit = 100, Guid? automationId = null)
    {
        var result = new List<AutomationRun>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select automation_id,event_key,started_at,status,details::text from automation_runs" +
            (automationId is null ? "" : " where automation_id=@id") + " order by started_at desc limit @limit", db);
        cmd.Parameters.AddWithValue("limit", limit);
        if (automationId is not null) cmd.Parameters.AddWithValue("id", automationId.Value);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) result.Add(new(r.GetGuid(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2), r.GetString(3), r.GetString(4)));
        return result;
    }
    public async Task LogDecisionAsync(string kind, string subject, string outcome, string reason, object? details = null)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "insert into decision_log(kind,subject,outcome,reason,details) values(@kind,@subject,@outcome,@reason,@details)", db);
        cmd.Parameters.AddWithValue("kind", kind);
        cmd.Parameters.AddWithValue("subject", subject);
        cmd.Parameters.AddWithValue("outcome", outcome);
        cmd.Parameters.AddWithValue("reason", reason);
        cmd.Parameters.AddWithValue("details", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(details ?? new { }));
        await cmd.ExecuteNonQueryAsync();
        await using var prune = new NpgsqlCommand(
            "delete from decision_log where id < (select id from decision_log order by id desc offset 500 limit 1)", db);
        await prune.ExecuteNonQueryAsync();
    }
    public async Task<List<DecisionLog>> DecisionsAsync(int limit = 100)
    {
        var result = new List<DecisionLog>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "select id,at,kind,subject,outcome,reason,details::text from decision_log order by at desc limit @limit", db);
        cmd.Parameters.AddWithValue("limit", Math.Clamp(limit, 1, 500));
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            result.Add(new(r.GetInt64(0), r.GetFieldValue<DateTimeOffset>(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6)));
        return result;
    }
    public async Task SetFactAsync(string key, JsonElement value)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("insert into runtime_facts(key,value) values(@key,@value) on conflict(key) do update set value=excluded.value,updated_at=now() where runtime_facts.value is distinct from excluded.value", db);
        cmd.Parameters.AddWithValue("key", key); cmd.Parameters.AddWithValue("value", NpgsqlDbType.Jsonb, value.GetRawText()); await cmd.ExecuteNonQueryAsync();
    }
    public async Task<JsonElement?> GetFactAsync(string key)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select value::text from runtime_facts where key=@key", db); cmd.Parameters.AddWithValue("key", key);
        var value = (string?)await cmd.ExecuteScalarAsync(); if (value is null) return null;
        using var doc = JsonDocument.Parse(value); return doc.RootElement.Clone();
    }
    public async Task DeleteFactAsync(string key)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("delete from runtime_facts where key=@key", db);
        cmd.Parameters.AddWithValue("key", key);
        await cmd.ExecuteNonQueryAsync();
    }
    public async Task<List<RuntimeFact>> FactsAsync()
    {
        var result = new List<RuntimeFact>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select key,value::text,updated_at from runtime_facts", db);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) result.Add(new(r.GetString(0), JsonDocument.Parse(r.GetString(1)).RootElement.Clone(), r.GetFieldValue<DateTimeOffset>(2)));
        return result;
    }
    public async Task StartRampAsync(string deviceId, int from, int to, int minutes, Guid automationId, string eventKey, bool wake = false)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync(); await using var tx = await db.BeginTransactionAsync();
        await using (var previous = new NpgsqlCommand("select automation_id,event_key from active_ramps where device_id=@id for update", db, tx))
        {
            previous.Parameters.AddWithValue("id", deviceId);
            await using var reader = await previous.ExecuteReaderAsync();
            if (await reader.ReadAsync() && !reader.IsDBNull(0) && !reader.IsDBNull(1))
            {
                var priorId = reader.GetGuid(0); var priorKey = reader.GetString(1);
                await reader.CloseAsync();
                if (priorId != automationId || priorKey != eventKey)
                {
                    await using var fail = new NpgsqlCommand("update automation_runs set status='failed',details='\"Rampe remplacée.\"'::jsonb where automation_id=@id and event_key=@key and status='started'", db, tx);
                    fail.Parameters.AddWithValue("id", priorId); fail.Parameters.AddWithValue("key", priorKey); await fail.ExecuteNonQueryAsync();
                }
            }
        }
        await using var cmd = new NpgsqlCommand("""
          insert into active_ramps(device_id,from_value,to_value,started_at,duration_seconds,last_step,automation_id,event_key,wake)
          values(@id,@from,@to,now(),@seconds,@initial,@automation,@event,@wake)
          on conflict(device_id) do update set from_value=excluded.from_value,to_value=excluded.to_value,
          started_at=excluded.started_at,duration_seconds=excluded.duration_seconds,last_step=excluded.last_step,wake=excluded.wake,
          automation_id=excluded.automation_id,event_key=excluded.event_key
          """, db, tx);
        cmd.Parameters.AddWithValue("id", deviceId); cmd.Parameters.AddWithValue("from", from);
        cmd.Parameters.AddWithValue("to", to); cmd.Parameters.AddWithValue("seconds", minutes * 60);
        cmd.Parameters.AddWithValue("wake", wake); cmd.Parameters.AddWithValue("initial", wake ? -1 : 0);
        cmd.Parameters.AddWithValue("automation", automationId); cmd.Parameters.AddWithValue("event", eventKey);
        await cmd.ExecuteNonQueryAsync(); await tx.CommitAsync();
    }
    public async Task<List<ActiveRamp>> ActiveRampsAsync()
    {
        var result = new List<ActiveRamp>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select device_id,from_value,to_value,started_at,duration_seconds,last_step,automation_id,event_key,wake from active_ramps", db);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) result.Add(new(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetFieldValue<DateTimeOffset>(3), r.GetInt32(4), r.GetInt32(5), r.IsDBNull(6) ? null : r.GetGuid(6), r.IsDBNull(7) ? null : r.GetString(7), r.GetBoolean(8)));
        return result;
    }
    public async Task MarkRampStepAsync(string id, DateTimeOffset startedAt, int step)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync(); await using var tx = await db.BeginTransactionAsync();
        await using var cmd = new NpgsqlCommand("update active_ramps set last_step=@step where device_id=@id and started_at=@started and last_step<@step returning case when wake then duration_seconds/5 else 20 end", db, tx);
        cmd.Parameters.AddWithValue("step", step); cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("started", startedAt);
        if (await cmd.ExecuteScalarAsync() is not int finalStep || step < finalStep) { await tx.CommitAsync(); return; }
        Guid? automation = null; string? eventKey = null;
        await using (var done = new NpgsqlCommand("delete from active_ramps where device_id=@id and started_at=@started returning automation_id,event_key", db, tx))
        {
            done.Parameters.AddWithValue("id", id); done.Parameters.AddWithValue("started", startedAt);
            await using var reader = await done.ExecuteReaderAsync();
            if (await reader.ReadAsync()) { automation = reader.IsDBNull(0) ? null : reader.GetGuid(0); eventKey = reader.IsDBNull(1) ? null : reader.GetString(1); }
        }
        if (automation is not null && eventKey is not null) await FinishRunIfNoRampsAsync(db, tx, automation.Value, eventKey);
        await tx.CommitAsync();
    }
    public async Task FinishRunIfNoRampsAsync(Guid automationId, string eventKey)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await FinishRunIfNoRampsAsync(db, null, automationId, eventKey);
    }
    private static async Task FinishRunIfNoRampsAsync(NpgsqlConnection db, NpgsqlTransaction? tx, Guid automationId, string eventKey)
    {
        await using var cmd = new NpgsqlCommand("""
            update automation_runs set status='done',details='"Actions publiées."'::jsonb
            where automation_id=@id and event_key=@key and status='started'
              and not exists(select 1 from active_ramps where automation_id=@id and event_key=@key)
            """, db, tx);
        cmd.Parameters.AddWithValue("id", automationId); cmd.Parameters.AddWithValue("key", eventKey);
        await cmd.ExecuteNonQueryAsync();
    }
    public async Task FailRampAsync(ActiveRamp ramp, string reason)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync(); await using var tx = await db.BeginTransactionAsync();
        await using var remove = new NpgsqlCommand("delete from active_ramps where device_id=@device and started_at=@started", db, tx);
        remove.Parameters.AddWithValue("device", ramp.DeviceId); remove.Parameters.AddWithValue("started", ramp.StartedAt);
        if (await remove.ExecuteNonQueryAsync() > 0 && ramp.AutomationId is not null && ramp.EventKey is not null)
        {
            await using var fail = new NpgsqlCommand("update automation_runs set status='failed',details=@details where automation_id=@id and event_key=@key and status='started'", db, tx);
            fail.Parameters.AddWithValue("details", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(reason));
            fail.Parameters.AddWithValue("id", ramp.AutomationId.Value); fail.Parameters.AddWithValue("key", ramp.EventKey);
            await fail.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }
}

