public record ClaimRequest(string WorkerId);
public record ReportRequest(Guid LeaseToken, string? Error = null, bool Retryable = true);