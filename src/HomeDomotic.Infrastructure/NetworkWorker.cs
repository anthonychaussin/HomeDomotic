using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace HomeDomotic.Infrastructure;

public sealed class NetworkWorker(IConfigStore config, AutomationEngine engine, ILogger<NetworkWorker> log) : BackgroundService
{
    private readonly Dictionary<Guid, (DateTimeOffset Since, DateTimeOffset LastCheck)> missing = [];
    private readonly Dictionary<Guid, DateTimeOffset> absentChecks = [];
    private DateTimeOffset boot;
    private DateTimeOffset nextFullScan = DateTimeOffset.MinValue;
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsLinux()) { log.LogInformation("Découverte réseau active uniquement sur le Raspberry Pi Linux"); return; }
        var bootLine = File.ReadLines("/proc/stat").First(line => line.StartsWith("btime ", StringComparison.Ordinal));
        boot = DateTimeOffset.FromUnixTimeSeconds(long.Parse(bootLine[6..]));
        while (!token.IsCancellationRequested)
        {
            try { await ScanAsync(token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogWarning(ex, "Découverte réseau indisponible"); }
            await Task.Delay(TimeSpan.FromSeconds(30), token);
        }
    }
    private async Task ScanAsync(CancellationToken token)
    {
        var tracked = await config.ListAsync("network_device");
        var targets = new HashSet<string>(tracked.Select(x => x.Data.GetProperty("ip").GetString()!));
        var trackedMacs = tracked.Select(x => x.Data.GetProperty("mac").GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var recent = ReadArp();
        targets.UnionWith(recent.Where(pair => trackedMacs.Contains(pair.Value)).Select(pair => pair.Key));
        var priorityTargets = targets.ToHashSet();
        var gateways = GatewayAddresses().ToHashSet();
        targets.UnionWith(gateways);
        if (DateTimeOffset.UtcNow >= nextFullScan)
        {
            foreach (var address in LanAddresses()) targets.Add(address);
            nextFullScan = DateTimeOffset.UtcNow.AddMinutes(5);
        }
        var found = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        await Parallel.ForEachAsync(targets, new ParallelOptions { MaxDegreeOfParallelism = 24, CancellationToken = token }, async (ip, ct) =>
        {
            try
            {
                using var ping = new Ping(); var reply = await ping.SendPingAsync(IPAddress.Parse(ip), priorityTargets.Contains(ip) ? 2500 : 300);
                if (reply.Status == IPStatus.Success) found[ip] = true;
            }
            catch (Exception) { }
        });
        var arp = ReadArp();
        var list = found.Keys.Where(arp.ContainsKey).Select(ip => new { ip, mac = arp[ip] }).ToArray();
        await config.SetFactAsync("network_discovered", JsonSerializer.SerializeToElement(list));
        if (!gateways.Any(found.ContainsKey)) { missing.Clear(); absentChecks.Clear(); return; } // Sans réponse de la passerelle, éviter un faux départ.
        foreach (var device in tracked)
        {
            var d = device.Data; var ip = d.GetProperty("ip").GetString()!;
            var mac = d.GetProperty("mac").GetString()!.ToLowerInvariant();
            var matchedIp = found.Keys.FirstOrDefault(candidate => arp.TryGetValue(candidate, out var actualMac) && actualMac == mac);
            var seen = matchedIp is not null;
            ip = matchedIp ?? ip;
            var key = "network:" + device.Id;
            var prior = await config.GetFactAsync(key);
            var previous = prior?.GetProperty("status").GetString() ?? "unknown";
            var lastSeen = prior is not null && prior.Value.TryGetProperty("lastSeen", out var time) && DateTimeOffset.TryParse(time.GetString(), out var parsed) ? parsed : DateTimeOffset.MinValue;
            var nowSeen = DateTimeOffset.UtcNow;
            var presentSince = prior is not null && prior.Value.TryGetProperty("presentSince", out var arrival) &&
                arrival.TryGetDateTimeOffset(out var since) ? since : nowSeen;
            if (seen)
            {
                if (previous is "absent" or "unknown" || nowSeen - lastSeen > TimeSpan.FromMinutes(2)) presentSince = nowSeen;
                lastSeen = nowSeen;
            }
            var minutes = d.TryGetProperty("absenceMinutes", out var delay) ? delay.GetInt32() : 15;
            var status = seen ? "present" : lastSeen == DateTimeOffset.MinValue ? "unknown" :
                DateTimeOffset.UtcNow - lastSeen >= TimeSpan.FromMinutes(minutes) ? "absent" : "uncertain";
            if (status != previous || seen)
                await config.SetFactAsync(key, JsonSerializer.SerializeToElement(new { status, lastSeen, presentSince, ip, mac }));
            var bootGuard = d.TryGetProperty("bootQuietSensorId", out var sensor) && sensor.ValueKind == JsonValueKind.String;
            if (d.TryGetProperty("monitorQuietDeparture", out var enabled) && enabled.ValueKind == JsonValueKind.True)
            {
                var now = DateTimeOffset.UtcNow;
                if (seen || lastSeen == DateTimeOffset.MinValue) missing.Remove(device.Id);
                else
                {
                    if (!missing.TryGetValue(device.Id, out var observation) || now - observation.LastCheck > TimeSpan.FromMinutes(2))
                        observation = (now, now);
                    missing[device.Id] = (observation.Since, now);
                    if ((!bootGuard || lastSeen >= boot) && status == "absent" && now - observation.Since >= TimeSpan.FromMinutes(15))
                        engine.Publish("network.quiet_departure", new { networkDeviceId = device.Id.ToString(), lastSeen, missingSince = observation.Since },
                            $"departure:{device.Id}:{lastSeen.UtcTicks}");
                }
            }
            var firstSighting = previous == "unknown" && d.TryGetProperty("enterOnFirstSeen", out var first) && first.ValueKind == JsonValueKind.True;
            if ((previous == "absent" || firstSighting) && status == "present")
            {
                DateTimeOffset? lastAbsentCheck = absentChecks.TryGetValue(device.Id, out var last) &&
                    nowSeen - last < TimeSpan.FromMinutes(2) ? last : null;
                engine.Publish("network.enter", new { networkDeviceId = device.Id.ToString(), lastAbsentCheck });
            }
            if (status == "absent") absentChecks[device.Id] = nowSeen;
            else if (seen) absentChecks.Remove(device.Id);
            if (previous is "present" or "uncertain" && status == "absent") engine.Publish("network.leave", new { networkDeviceId = device.Id.ToString() });
        }
    }
    private static Dictionary<string, string> ReadArp()
    {
        var result = new Dictionary<string, string>();
        if (!File.Exists("/proc/net/arp")) return result;
        foreach (var line in File.ReadLines("/proc/net/arp").Skip(1))
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length >= 6 && p[2] == "0x2") result[p[0]] = p[3].ToLowerInvariant();
        }
        return result;
    }
    private static IEnumerable<string> GatewayAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(nic => nic.OperationalStatus == OperationalStatus.Up)
            .SelectMany(nic => nic.GetIPProperties().GatewayAddresses)
            .Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(g => g.Address.ToString())
            .Distinct();
    private static IEnumerable<string> LanAddresses()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                nic.GetIPProperties().GatewayAddresses.All(g => g.Address.AddressFamily != AddressFamily.InterNetwork)) continue;
            foreach (var address in nic.GetIPProperties().UnicastAddresses)
            {
                if (address.Address.AddressFamily != AddressFamily.InterNetwork || address.IPv4Mask is null) continue;
                var bytes = address.Address.GetAddressBytes(); var mask = address.IPv4Mask.GetAddressBytes();
                var prefix = 0; foreach (var b in mask) prefix += System.Numerics.BitOperations.PopCount((uint)b);
                if (prefix < 24) continue; // Pas de balayage massif de réseau.
                var baseAddress = new byte[4]; for (var i = 0; i < 4; i++) baseAddress[i] = (byte)(bytes[i] & mask[i]);
                for (var i = 1; i < 255; i++) { var candidate = (byte[])baseAddress.Clone(); candidate[3] = (byte)i; if (!candidate.SequenceEqual(bytes)) yield return new IPAddress(candidate).ToString(); }
            }
        }
    }
}

