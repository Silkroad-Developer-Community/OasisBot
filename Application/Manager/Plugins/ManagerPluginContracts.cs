using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace RSBot.Manager.Plugins;

/// <summary>
/// Entry point for a manager plugin DLL. The manager scans
/// <c>Data/ManagerPlugins/*/*.dll</c> (or the assembly named by a plugin.json in the folder)
/// and instantiates every public, non-abstract <see cref="IManagerPlugin"/> implementation.
/// </summary>
public interface IManagerPlugin
{
    /// <summary>Unique plugin id. Use lowercase letters, digits, '.', '_' or '-'.</summary>
    string Id { get; }

    string Name { get; }

    string Version { get; }

    /// <summary>
    /// Registers views, routes and other plugin behavior. Throw to abort loading this plugin.
    /// </summary>
    void Initialize(IManagerPluginHost host);
}

/// <summary>
/// A manager dashboard view contributed by a plugin.
/// </summary>
public sealed class ManagerPluginView
{
    /// <summary>View id, unique within this plugin.</summary>
    public string Id { get; set; }

    public string Title { get; set; }

    /// <summary>Lucide icon name, e.g. "puzzle", "box", "activity".</summary>
    public string Icon { get; set; } = "puzzle";

    /// <summary>Higher values appear later in the navigation bar.</summary>
    public int Order { get; set; } = 1000;

    /// <summary>
    /// ES module path relative to this plugin's <c>wwwroot</c> folder.
    /// Must export <c>mount(context)</c>; it may return <c>{ refresh(context), unmount(context) }</c>.
    /// </summary>
    public string Script { get; set; }

    /// <summary>Optional CSS paths relative to this plugin's <c>wwwroot</c> folder.</summary>
    public string[] Styles { get; set; } = Array.Empty<string>();
}

public interface IManagerPluginHost
{
    string PluginId { get; }

    /// <summary>Plugin root folder, i.e. the folder containing plugin.json / the plugin DLLs.</summary>
    string PluginDirectory { get; }

    /// <summary>Plugin web asset folder: <see cref="PluginDirectory"/>\wwwroot.</summary>
    string AssetsDirectory { get; }

    void RegisterView(ManagerPluginView view);

    // Plugin routes must start with /v1/plugins/{PluginId}/ to avoid colliding with manager routes.
    void MapGet(string path, Func<ManagerPluginRequest, Task<ManagerPluginResponse>> handler);
    void MapGet(string path, Func<ManagerPluginRequest, ManagerPluginResponse> handler);
    void MapPost(string path, Func<ManagerPluginRequest, Task<ManagerPluginResponse>> handler);
    void MapPost(string path, Func<ManagerPluginRequest, ManagerPluginResponse> handler);
    void MapPut(string path, Func<ManagerPluginRequest, Task<ManagerPluginResponse>> handler);
    void MapPut(string path, Func<ManagerPluginRequest, ManagerPluginResponse> handler);
    void MapDelete(string path, Func<ManagerPluginRequest, Task<ManagerPluginResponse>> handler);
    void MapDelete(string path, Func<ManagerPluginRequest, ManagerPluginResponse> handler);

    string[] GetProfiles();
    string ResolveProfile(string profile);

    /// <summary>Returns the profile's User/{clientName}/{profile} folder.</summary>
    string GetProfileDirectory(string profile);

    /// <summary>Returns (and creates) User/{clientName}/{profile}/Plugins/{PluginId} for plugin files.</summary>
    string GetProfilePluginDirectory(string profile);

    string GetSelectedCharacter(string profile);

    /// <summary>Running session id for the profile, or null when no worker is running.</summary>
    string GetSessionId(string profile);

    /// <summary>Sends a command to the running worker for the profile and resolves its response.</summary>
    Task<ManagerPluginWorkerResult> SendWorkerCommandAsync(string profile, string command);

    /// <summary>Sends a command to a specific worker session id.</summary>
    Task<ManagerPluginWorkerResult> SendWorkerCommandToSessionAsync(string sessionId, string command);

    /// <summary>Executes Python in the running worker for the profile through its script executor.</summary>
    Task<ManagerPluginWorkerResult> ExecuteWorkerPythonAsync(string profile, string source);

    void LogInfo(string message);
    void LogError(string message);
}

public sealed class ManagerPluginRequest
{
    internal ManagerPluginRequest(
        string method,
        string path,
        string queryString,
        IReadOnlyDictionary<string, string> routeValues,
        byte[] body
    )
    {
        Method = method ?? string.Empty;
        Path = path ?? string.Empty;
        QueryString = queryString ?? string.Empty;
        RouteValues = routeValues ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Body = body ?? Array.Empty<byte>();
    }

    public string Method { get; }
    public string Path { get; }
    public string QueryString { get; }
    public IReadOnlyDictionary<string, string> RouteValues { get; }
    public byte[] Body { get; }
    public string BodyText => Encoding.UTF8.GetString(Body);

    public string Query(string name)
    {
        if (string.IsNullOrWhiteSpace(QueryString) || string.IsNullOrWhiteSpace(name))
            return null;

        var query = QueryString[0] == '?' ? QueryString.Substring(1) : QueryString;
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var key = separator >= 0 ? pair.Substring(0, separator) : pair;
            if (!string.Equals(Uri.UnescapeDataString(key.Replace('+', ' ')), name, StringComparison.OrdinalIgnoreCase))
                continue;

            var value = separator >= 0 ? pair.Substring(separator + 1) : string.Empty;
            return Uri.UnescapeDataString(value.Replace('+', ' '));
        }

        return null;
    }

    public T ReadJson<T>()
        where T : class => JsonSerializer.Deserialize<T>(Body, ManagerProtocol.JsonOptions);
}

public sealed class ManagerPluginResponse
{
    internal object Body { get; private set; }
    internal byte[] RawBody { get; private set; }
    internal string ContentType { get; private set; }
    public int StatusCode { get; private set; } = 200;

    public static ManagerPluginResponse Json(object body, int statusCode = 200) =>
        new() { Body = body, StatusCode = statusCode };

    public static ManagerPluginResponse Text(
        string content,
        string contentType = "text/plain; charset=utf-8",
        int statusCode = 200
    ) =>
        new()
        {
            Body = content ?? string.Empty,
            ContentType = contentType,
            StatusCode = statusCode,
        };

    public static ManagerPluginResponse Html(string content, int statusCode = 200) =>
        Text(content, "text/html; charset=utf-8", statusCode);

    public static ManagerPluginResponse Bytes(byte[] content, string contentType, int statusCode = 200) =>
        new()
        {
            RawBody = content ?? Array.Empty<byte>(),
            ContentType = contentType,
            StatusCode = statusCode,
        };

    public static ManagerPluginResponse Error(int statusCode, string message, string code = null) =>
        Json(new { error = message, code }, statusCode);
}

public sealed class ManagerPluginWorkerResult
{
    public bool Success { get; set; }
    public string Error { get; set; }
    public string Output { get; set; }
    public JsonElement? Data { get; set; }
}
