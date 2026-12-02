using System.Text.Json;

namespace TravelPlannerAPI.KnowledgeGraph;

internal sealed record KgWorkerFailure(string Code, int ExitCode, DateTimeOffset At);
internal sealed record KgLauncherSnapshot(string State, DateTimeOffset UpdatedAt, DateTimeOffset? StartedAt,
    DateTimeOffset? NextRetryAt, int Attempt, KgWorkerFailure? LastFailure);
internal sealed record KgWorkerHealth(string Status, DateTimeOffset? NextRetryAt, int? Attempt,
    KgWorkerFailure? LastFailure, bool DatabaseAvailable);

internal static class KgWorkerMonitor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<KgLauncherSnapshot?> Read(string? path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            await using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 8192) return null;
            var snapshot = await JsonSerializer.DeserializeAsync<KgLauncherSnapshot>(stream, JsonOptions, ct);
            return snapshot?.State is "starting" or "retry_wait" or "stopped" or "exhausted" ? snapshot : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    public static KgWorkerHealth Describe(KgLauncherSnapshot? snapshot, IReadOnlyList<KgWorkerState> heartbeats,
        DateTimeOffset now, bool databaseAvailable)
    {
        var recent = heartbeats.Where(h => h.LastHeartbeatAt <= now.UtcDateTime &&
            h.LastHeartbeatAt > now.UtcDateTime.AddMinutes(-2)).ToArray();
        // Older heartbeats can still look fresh during the one-minute restart delay.
        var current = snapshot is { UpdatedAt: var updatedAt } && updatedAt <= now ? snapshot : null;
        var since = current?.StartedAt ?? current?.UpdatedAt;
        var currentHeartbeats = recent.Where(h => since == null || h.LastHeartbeatAt >= since.Value.UtcDateTime).ToArray();
        var status = currentHeartbeats.Length > 0
            ? currentHeartbeats.Any(h => h.Outcome == "cycle_error") ? "degraded" : "active"
            : current?.State switch
            {
                "retry_wait" when current.NextRetryAt is { } retry && retry.AddMinutes(1) > now => "retry_wait",
                "starting" when current.UpdatedAt.AddMinutes(2) > now => "starting",
                "exhausted" => "exhausted",
                "stopped" => "stopped",
                _ => "unknown"
            };
        var failure = current?.LastFailure;
        if (failure?.Code is not ("worker_exit" or "launch_failed")) failure = null;
        return new(status, status == "retry_wait" ? current?.NextRetryAt : null, current?.Attempt, failure, databaseAvailable);
    }
}
