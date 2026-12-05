using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using Npgsql;

namespace HomeDomotic.Infrastructure;

public sealed class LocalAccessStore(IConfiguration config)
{
    private readonly object gate = new();
    private string? pairingHash;
    private DateTimeOffset pairingUntil;
    private int pairingAttempts;
    private string Cs => config.GetConnectionString("Local") ?? throw new InvalidOperationException("Base locale manquante.");

    public async Task InitializeAsync()
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            create table if not exists local_clients(
              id uuid primary key,token_hash text not null unique,created_at timestamptz not null default now(),
              last_used_at timestamptz,revoked_at timestamptz);
            create table if not exists local_identity(id integer primary key check(id=1),home_id uuid not null);
            """, db);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<Guid> HomeIdAsync()
    {
        if (Guid.TryParse(config["SUPABASE_HOME_ID"], out var configured)) return configured;
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("insert into local_identity(id,home_id) values(1,@id) on conflict(id) do update set home_id=local_identity.home_id returning home_id", db);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        return (Guid)(await cmd.ExecuteScalarAsync())!;
    }

    public string OpenPairing()
    {
        var code = RandomNumberGenerator.GetInt32(0, 100_000_000).ToString("D8");
        lock (gate) { pairingHash = Hash(code); pairingUntil = DateTimeOffset.UtcNow.AddMinutes(5); pairingAttempts = 0; }
        return code;
    }

    public async Task<string?> ClaimAsync(string code, IPAddress? remote)
    {
        if (!IsDirectLocalPeer(remote)) return null;
        lock (gate)
        {
            if (pairingHash is null || DateTimeOffset.UtcNow > pairingUntil || ++pairingAttempts > 10 ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(pairingHash), Convert.FromHexString(Hash(code)))) return null;
            pairingHash = null;
        }
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("insert into local_clients(id,token_hash) values(@id,@hash)", db);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid()); cmd.Parameters.AddWithValue("hash", Hash(token));
        await cmd.ExecuteNonQueryAsync();
        return token;
    }

    public async Task<bool> ValidAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length != 64 || !token.All(Uri.IsHexDigit)) return false;
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            update local_clients set last_used_at=now() where token_hash=@hash and revoked_at is null returning id
            """, db);
        cmd.Parameters.AddWithValue("hash", Hash(token));
        return await cmd.ExecuteScalarAsync() is not null;
    }

    public async Task<List<object>> ClientsAsync()
    {
        var rows = new List<object>(); await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("select id,created_at,last_used_at from local_clients where revoked_at is null order by created_at", db);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) rows.Add(new { id = reader.GetGuid(0), createdAt = reader.GetFieldValue<DateTimeOffset>(1),
            lastUsedAt = reader.IsDBNull(2) ? (DateTimeOffset?)null : reader.GetFieldValue<DateTimeOffset>(2) });
        return rows;
    }

    public async Task RevokeAsync(Guid id)
    {
        await using var db = new NpgsqlConnection(Cs); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand("update local_clients set revoked_at=now() where id=@id", db);
        cmd.Parameters.AddWithValue("id", id); await cmd.ExecuteNonQueryAsync();
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));

    public static bool IsDirectLocalPeer(IPAddress? remote)
    {
        if (remote is null) return false;
        if (IPAddress.IsLoopback(remote)) return true;
        if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        if (remote.IsIPv6LinkLocal) return true;
        if (remote.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var peer6 = remote.GetAddressBytes();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            foreach (var address in nic.GetIPProperties().UnicastAddresses)
            {
                if (address.Address.AddressFamily != AddressFamily.InterNetworkV6) continue;
                var local6 = address.Address.GetAddressBytes();
                var bits = address.PrefixLength;
                if (bits < 64) continue;
                if (Enumerable.Range(0, bits / 8).All(i => peer6[i] == local6[i]) &&
                    (bits % 8 == 0 || (peer6[bits / 8] >> (8 - bits % 8)) == (local6[bits / 8] >> (8 - bits % 8)))) return true;
            }
            return false;
        }
        if (remote.AddressFamily != AddressFamily.InterNetwork) return false;
        var peer = remote.GetAddressBytes();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        foreach (var address in nic.GetIPProperties().UnicastAddresses)
        {
            if (address.Address.AddressFamily != AddressFamily.InterNetwork || address.IPv4Mask is null) continue;
            var local = address.Address.GetAddressBytes(); var mask = address.IPv4Mask.GetAddressBytes();
            if (Enumerable.Range(0, 4).All(i => (peer[i] & mask[i]) == (local[i] & mask[i]))) return true;
        }
        return false;
    }
}
