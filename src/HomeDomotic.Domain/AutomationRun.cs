namespace HomeDomotic.Domain;

public record AutomationRun(Guid AutomationId, string EventKey, DateTimeOffset StartedAt, string Status, string Details);
