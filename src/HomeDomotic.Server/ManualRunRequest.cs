namespace HomeDomotic.Server;

public sealed record ManualRunRequest(Guid RequestId, DateTimeOffset ExpectedEditedAt);
