using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EtaBar.Core;

/// <summary>
/// Top-level <c>schemaVersion: 1</c> snapshot emitted by <c>eta-bar snapshot --json</c> and <c>eta-bar watch</c>.
/// </summary>
public sealed record EtaSnapshot
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; init; } = 1;

    [JsonPropertyName("generatedAt")]
    public string GeneratedAt { get; init; } = string.Empty;

    [JsonPropertyName("tasks")]
    public IReadOnlyList<TaskSnapshot> Tasks { get; init; } = Array.Empty<TaskSnapshot>();

    [JsonIgnore]
    public DateTimeOffset? GeneratedDate => SnapshotDateParser.ParseIso8601(GeneratedAt);

    public static EtaSnapshot Empty(DateTimeOffset? generatedAt = null)
    {
        return new EtaSnapshot
        {
            SchemaVersion = 1,
            GeneratedAt = SnapshotDateParser.FormatIso8601(generatedAt ?? DateTimeOffset.UtcNow),
            Tasks = Array.Empty<TaskSnapshot>()
        };
    }
}

[JsonConverter(typeof(TaskSourceJsonConverter))]
public enum TaskSource
{
    Mcp,
    T3,
    Merged,
    Unknown
}

[JsonConverter(typeof(TaskStatusJsonConverter))]
public enum TaskStatus
{
    Working,
    WaitingUser,
    WaitingBackground,
    Done,
    Failed,
    Interrupted
}

public static class TaskStatusExtensions
{
    public static bool IsTerminal(this TaskStatus status) => status switch
    {
        TaskStatus.Done or TaskStatus.Failed or TaskStatus.Interrupted => true,
        _ => false
    };

    public static bool IsFailureOrInterrupted(this TaskStatus status) =>
        status is TaskStatus.Failed or TaskStatus.Interrupted;
}

[JsonConverter(typeof(PercentSourceJsonConverter))]
public enum PercentSource
{
    Mcp,
    Plan,
    None
}

[JsonConverter(typeof(EtaConfidenceJsonConverter))]
public enum EtaConfidence
{
    Low,
    Medium,
    Stalled,
    Indeterminate
}

public sealed record EtaEstimate
{
    [JsonPropertyName("label")]
    public string Label { get; init; } = "estimating";

    [JsonPropertyName("minMinutes")]
    public double? MinMinutes { get; init; }

    [JsonPropertyName("maxMinutes")]
    public double? MaxMinutes { get; init; }

    [JsonPropertyName("confidence")]
    public EtaConfidence Confidence { get; init; } = EtaConfidence.Indeterminate;

    [JsonPropertyName("scopeExpanded")]
    public bool ScopeExpanded { get; init; }
}

public sealed record SubagentSnapshot
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("agent")]
    public string Agent { get; init; } = string.Empty;

    [JsonPropertyName("status")]
    public TaskStatus Status { get; init; } = TaskStatus.Working;

    [JsonPropertyName("percent")]
    public double? Percent { get; init; }

    [JsonPropertyName("etaLabel")]
    public string? EtaLabel { get; init; }

    [JsonPropertyName("startedAt")]
    public string? StartedAt { get; init; }

    [JsonPropertyName("updatedAt")]
    public string? UpdatedAt { get; init; }

    [JsonIgnore]
    public int? ClampedPercent => SnapshotMath.ClampPercent(Percent);

    [JsonIgnore]
    public string RightReadout => GetRightReadout(ResolvedLanguage.English);

    public string GetRightReadout(ResolvedLanguage lang = ResolvedLanguage.English)
    {
        if (ClampedPercent is int pct)
        {
            return $"{pct}%";
        }
        if (!string.IsNullOrEmpty(EtaLabel))
        {
            return L10n.EtaLabel(EtaLabel, lang);
        }
        return L10n.SubagentFallbackReadout(Status, lang);
    }
}

public sealed record PlanStepSnapshot
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    [JsonPropertyName("durationMs")]
    public double? DurationMs { get; init; }
}

public sealed record TaskSnapshot
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("source")]
    public TaskSource Source { get; init; } = TaskSource.Mcp;

    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("agent")]
    public string Agent { get; init; } = "mcp";

    [JsonPropertyName("status")]
    public TaskStatus Status { get; init; } = TaskStatus.Working;

    [JsonPropertyName("percent")]
    public double? Percent { get; init; }

    [JsonPropertyName("percentSource")]
    public PercentSource PercentSource { get; init; } = PercentSource.None;

    [JsonPropertyName("stage")]
    public string? Stage { get; init; }

    [JsonPropertyName("eta")]
    public EtaEstimate Eta { get; init; } = new();

    [JsonPropertyName("stalled")]
    public bool Stalled { get; init; }

    [JsonPropertyName("stalledForMs")]
    public double StalledForMs { get; init; }

    [JsonPropertyName("elapsedMs")]
    public double ElapsedMs { get; init; }

    [JsonPropertyName("startedAt")]
    public string StartedAt { get; init; } = "2026-12-06T08:00:00.000Z";

    [JsonPropertyName("updatedAt")]
    public string UpdatedAt { get; init; } = "2026-12-06T08:00:00.000Z";

    [JsonPropertyName("needsAttention")]
    public bool NeedsAttention { get; init; }

    [JsonPropertyName("seenByUser")]
    public bool? SeenByUser { get; init; }

    [JsonPropertyName("subagents")]
    public IReadOnlyList<SubagentSnapshot> Subagents { get; init; } = Array.Empty<SubagentSnapshot>();

    [JsonPropertyName("planSteps")]
    public IReadOnlyList<PlanStepSnapshot> PlanSteps { get; init; } = Array.Empty<PlanStepSnapshot>();

    [JsonPropertyName("cwd")]
    public string? Cwd { get; init; }

    [JsonPropertyName("threadId")]
    public string? ThreadId { get; init; }

    [JsonPropertyName("environmentId")]
    public string? EnvironmentId { get; init; }

    [JsonPropertyName("environmentLabel")]
    public string? EnvironmentLabel { get; init; }

    [JsonPropertyName("isRemote")]
    public bool IsRemote { get; init; }

    [JsonIgnore]
    public int? ClampedPercent => SnapshotMath.ClampPercent(Percent);

    [JsonIgnore]
    public DateTimeOffset? UpdatedDate => SnapshotDateParser.ParseIso8601(UpdatedAt);

    [JsonIgnore]
    public string StalledReadout => GetStalledReadout(null, null);

    [JsonIgnore]
    public string CompactReadout => GetCompactReadout(null, null);

    [JsonIgnore]
    public string WaitingReason => GetWaitingReason(ResolvedLanguage.English);

    public string GetWaitingReason(ResolvedLanguage lang = ResolvedLanguage.English) =>
        string.IsNullOrWhiteSpace(Stage) ? L10n.WaitingFallback(lang) : Stage;

    public string GetLocalizedEtaLabel(ResolvedLanguage lang = ResolvedLanguage.English) =>
        L10n.EtaLabel(Eta.Label, lang);

    public double EffectiveStalledForMs(
        DateTimeOffset? relativeTo = null,
        DateTimeOffset? snapshotGeneratedAt = null)
    {
        var baseMs = double.IsFinite(StalledForMs) ? Math.Max(0, StalledForMs) : 0;
        if (!Stalled || relativeTo is null || snapshotGeneratedAt is null)
        {
            return baseMs;
        }
        var extraMs = Math.Max(0, (relativeTo.Value - snapshotGeneratedAt.Value).TotalMilliseconds);
        return baseMs + extraMs;
    }

    public string GetStalledReadout(
        DateTimeOffset? relativeTo,
        DateTimeOffset? snapshotGeneratedAt,
        ResolvedLanguage lang = ResolvedLanguage.English)
    {
        var effectiveMs = EffectiveStalledForMs(relativeTo, snapshotGeneratedAt);
        var minutes = (int)Math.Floor(effectiveMs / 60_000.0);
        return L10n.StalledReadout(minutes, lang);
    }

    public string GetCompactReadout(
        DateTimeOffset? relativeTo,
        DateTimeOffset? snapshotGeneratedAt,
        ResolvedLanguage lang = ResolvedLanguage.English)
    {
        if (Status == TaskStatus.WaitingUser)
        {
            return L10n.CompactReadout(Status, Eta.Label, Stalled, 0, lang);
        }
        var effectiveMs = EffectiveStalledForMs(relativeTo, snapshotGeneratedAt);
        var minutes = (int)Math.Floor(effectiveMs / 60_000.0);
        return L10n.CompactReadout(Status, Eta.Label, Stalled, minutes, lang);
    }

    public string GetRelativeAgeLabel(
        DateTimeOffset relativeTo,
        ResolvedLanguage lang = ResolvedLanguage.English)
    {
        if (UpdatedDate is not DateTimeOffset updated)
        {
            return L10n.RelativeAge(0, hasUpdated: false, lang);
        }
        var seconds = Math.Max(0, (int)Math.Floor((relativeTo - updated).TotalSeconds));
        return L10n.RelativeAge(seconds, hasUpdated: true, lang);
    }
}

public static class SnapshotMath
{
    public static int? ClampPercent(double? percent)
    {
        if (percent is not double value || !double.IsFinite(value))
        {
            return null;
        }
        var rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return Math.Clamp(rounded, 0, 100);
    }
}

public static class SnapshotDateParser
{
    public static DateTimeOffset? ParseIso8601(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        if (DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed))
        {
            return parsed;
        }
        return null;
    }

    public static string FormatIso8601(DateTimeOffset value)
    {
        return value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }
}

public static class SnapshotJsonOptions
{
    public static JsonSerializerOptions Default { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };
}

internal sealed class TaskSourceJsonConverter : JsonConverter<TaskSource>
{
    public override TaskSource Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.GetString() switch
        {
            "mcp" => TaskSource.Mcp,
            "t3" => TaskSource.T3,
            "merged" => TaskSource.Merged,
            _ => TaskSource.Unknown
        };
    }

    public override void Write(Utf8JsonWriter writer, TaskSource value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value switch
        {
            TaskSource.Mcp => "mcp",
            TaskSource.T3 => "t3",
            TaskSource.Merged => "merged",
            _ => "unknown"
        });
    }
}

internal sealed class TaskStatusJsonConverter : JsonConverter<TaskStatus>
{
    public override TaskStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var raw = reader.GetString();
        return raw switch
        {
            "working" => TaskStatus.Working,
            "waiting_user" => TaskStatus.WaitingUser,
            "waiting_background" => TaskStatus.WaitingBackground,
            "done" => TaskStatus.Done,
            "failed" => TaskStatus.Failed,
            "interrupted" => TaskStatus.Interrupted,
            _ => throw new JsonException($"Unknown TaskStatus value: '{raw}'")
        };
    }

    public override void Write(Utf8JsonWriter writer, TaskStatus value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value switch
        {
            TaskStatus.Working => "working",
            TaskStatus.WaitingUser => "waiting_user",
            TaskStatus.WaitingBackground => "waiting_background",
            TaskStatus.Done => "done",
            TaskStatus.Failed => "failed",
            TaskStatus.Interrupted => "interrupted",
            _ => "working"
        });
    }
}

internal sealed class PercentSourceJsonConverter : JsonConverter<PercentSource>
{
    public override PercentSource Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.GetString() switch
        {
            "mcp" => PercentSource.Mcp,
            "plan" => PercentSource.Plan,
            _ => PercentSource.None
        };
    }

    public override void Write(Utf8JsonWriter writer, PercentSource value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value switch
        {
            PercentSource.Mcp => "mcp",
            PercentSource.Plan => "plan",
            _ => "none"
        });
    }
}

internal sealed class EtaConfidenceJsonConverter : JsonConverter<EtaConfidence>
{
    public override EtaConfidence Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.GetString() switch
        {
            "low" => EtaConfidence.Low,
            "medium" => EtaConfidence.Medium,
            "stalled" => EtaConfidence.Stalled,
            _ => EtaConfidence.Indeterminate
        };
    }

    public override void Write(Utf8JsonWriter writer, EtaConfidence value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value switch
        {
            EtaConfidence.Low => "low",
            EtaConfidence.Medium => "medium",
            EtaConfidence.Stalled => "stalled",
            _ => "indeterminate"
        });
    }
}
