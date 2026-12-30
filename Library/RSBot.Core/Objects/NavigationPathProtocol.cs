using System.Text.Json.Serialization;

namespace RSBot.Core.Objects;

public sealed class NavigationPathRequest
{
    [JsonPropertyName("profile")]
    public string Profile { get; set; }

    [JsonPropertyName("start")]
    public NavigationPosition Start { get; set; }

    [JsonPropertyName("target")]
    public NavigationPosition Target { get; set; }

    [JsonPropertyName("allowTeleport")]
    public bool AllowTeleport { get; set; } = true;
}

public sealed class NavigationPosition
{
    [JsonPropertyName("x")]
    public float X { get; set; }

    [JsonPropertyName("y")]
    public float Y { get; set; }

    [JsonPropertyName("z")]
    public float Z { get; set; }

    [JsonPropertyName("region")]
    public ushort Region { get; set; }
}

public sealed class NavigationPathStep
{
    [JsonPropertyName("nodeId")]
    public string NodeId { get; set; }

    [JsonPropertyName("x")]
    public float X { get; set; }

    [JsonPropertyName("y")]
    public float Y { get; set; }

    [JsonPropertyName("z")]
    public float Z { get; set; }

    [JsonPropertyName("region")]
    public ushort Region { get; set; }

    [JsonPropertyName("edgeType")]
    public string EdgeType { get; set; }

    [JsonPropertyName("npc")]
    public string Npc { get; set; }

    [JsonPropertyName("dest")]
    public int? Dest { get; set; }
}

public sealed class NavigationPathResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("error")]
    public string Error { get; set; }

    [JsonPropertyName("steps")]
    public NavigationPathStep[] Steps { get; set; }
}

public sealed class NavigationObstacle
{
    public float X { get; init; }

    public float Y { get; init; }

    public float Radius { get; init; }
}
