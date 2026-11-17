namespace BakaSync.Core.Models;

public enum SyncOutcome
{
    Success = 0,
    PartialSuccess = 1,
    RetryableFailure = 2,
    AuthenticationFailure = 3,
    PermanentFailure = 4,
    Skipped = 5
}

public enum SyncTrigger
{
    Manual = 0,
    Foreground = 1,
    Background = 2,
    Login = 3
}

public sealed record SyncResult
{
    public required SyncOutcome Outcome { get; init; }
    public string? Message { get; init; }
    public int LessonsAdded { get; init; }
    public int LessonsUpdated { get; init; }
    public int LessonsRemoved { get; init; }
    public int CalendarAdded { get; init; }
    public int CalendarUpdated { get; init; }
    public int CalendarRemoved { get; init; }
    public required DateTimeOffset StartedAtUtc { get; init; }
    public required TimeSpan Duration { get; init; }

    public bool IsSuccess => Outcome is SyncOutcome.Success or SyncOutcome.PartialSuccess;

    public static SyncResult Skipped(string message, DateTimeOffset startedAt) => new()
    {
        Outcome = SyncOutcome.Skipped,
        Message = message,
        StartedAtUtc = startedAt,
        Duration = TimeSpan.Zero
    };
}

public sealed record SyncRun
{
    public required string AccountId { get; init; }
    public required SyncTrigger Trigger { get; init; }
    public required SyncOutcome Outcome { get; init; }
    public string? Message { get; init; }
    public int LessonsAdded { get; init; }
    public int LessonsUpdated { get; init; }
    public int LessonsRemoved { get; init; }
    public int CalendarAdded { get; init; }
    public int CalendarUpdated { get; init; }
    public int CalendarRemoved { get; init; }
    public required DateTimeOffset StartedAtUtc { get; init; }
    public required DateTimeOffset CompletedAtUtc { get; init; }
    public required long DurationMs { get; init; }
}

public enum PresenceKind
{
    Idle = 0,
    Syncing = 1,
    Success = 2,
    Warning = 3,
    Error = 4,
    SignedOut = 5
}

public sealed record PresenceState(PresenceKind Kind, string Message, DateTimeOffset AtUtc)
{
    public static PresenceState SignedOut() => new(PresenceKind.SignedOut, "Not signed in", DateTimeOffset.UtcNow);
}
