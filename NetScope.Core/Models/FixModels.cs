using System.Text.Json.Serialization;

namespace NetScope.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FixActionType
{
    DisableAdapterRsc = 1,
    EnableAdapterRsc = 2,
    DisableAdapterBinding = 3,
    EnableAdapterBinding = 4,
    SetWifiPowerMaxPerformance = 5,
    SetTcpAutoTuningNormal = 6,
    SetAdapterDns = 7,
    DisableDeliveryOptimizationP2P = 8
}

public sealed class FixActionDescriptor
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public FixActionType ActionType { get; set; }
    public string? TargetAdapter { get; set; }
    public string? ComponentId { get; set; }
    public bool RequiresAdmin { get; set; } = true;
    public string ExpectedImpact { get; set; } = string.Empty;
}

public sealed class FixSnapshot
{
    public string SnapshotId { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string FixId { get; set; } = string.Empty;
    public string FixTitle { get; set; } = string.Empty;
    public FixActionType ActionType { get; set; }
    public string? TargetAdapter { get; set; }
    public string? ComponentId { get; set; }
    public Dictionary<string, string> PreviousState { get; set; } = new();
    public Dictionary<string, string> AppliedState { get; set; } = new();
    public bool IsRolledBack { get; set; }
    public DateTime? RolledBackUtc { get; set; }
}

public sealed class FixExecutionResult
{
    public bool Success { get; set; }
    public bool RequiresAdmin { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? SnapshotId { get; set; }
    public string? CommandOutput { get; set; }
    public string? ErrorMessage { get; set; }
}
