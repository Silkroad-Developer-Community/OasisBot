using System.Text.Json;
using System.Text.Json.Serialization;

namespace RSBot.Worker;

internal static class WorkerProtocol
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

internal sealed class WorkerRequest
{
    public string Id { get; set; }
    public string Command { get; set; }
    public string Script { get; set; }
    public string[] Args { get; set; }
}

internal sealed class WorkerResponse
{
    public string Id { get; set; }
    public bool Success { get; set; }
    public string Error { get; set; }
    public string Output { get; set; }
    public object Data { get; set; }
}
