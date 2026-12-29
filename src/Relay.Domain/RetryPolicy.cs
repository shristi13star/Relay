namespace Relay.Domain;

public static class RetryPolicy
{
    public const int MaxAttempts = 3;

    // about 2s, 4s, 8s... capped at 60s, plus random jitter
    public static TimeSpan Delay(int attempt) =>
        TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, attempt)) + Random.Shared.NextDouble());
}