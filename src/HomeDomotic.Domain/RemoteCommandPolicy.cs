namespace HomeDomotic.Domain;

public enum ClaimDecision { Ignore, Wait, Claim, Fail }

public static class RemoteCommandPolicy
{
    public const int MaxAttempts = 3;
    public static readonly TimeSpan Lease = TimeSpan.FromSeconds(60);

    public static ClaimDecision Decide(string status, int attempts, DateTimeOffset? claimedAt, DateTimeOffset now)
    {
        if (status is not ("pending" or "processing")) return ClaimDecision.Ignore;
        if (status == "processing" && claimedAt is not null && now - claimedAt < Lease) return ClaimDecision.Wait;
        return attempts >= MaxAttempts ? ClaimDecision.Fail : ClaimDecision.Claim;
    }
}

