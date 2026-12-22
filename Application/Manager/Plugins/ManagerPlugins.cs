using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Threading.Tasks;
using RSBot.Manager.Plugins;

namespace RSBot.Manager;

internal static class ManagerPluginManager
{
    private static readonly object SyncRoot = new();
    private static ManagerPluginRegistry _registry = new();

    public static void Load(ManagerRouter<SessionManager> router, SessionManager sessions)
    {
        lock (SyncRoot)
        {
            _registry = new ManagerPluginRegistry();
            var root = Path.Combine(AppContext.BaseDirectory, "Data", "ManagerPlugins");
            if (Directory.Exists(root))
            {
                foreach (
                    var directory in Directory
                        .GetDirectories(root)
                        .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                )
                {
                    try
                    {
                        LoadPluginDirectory(directory, router, sessions);
                    }
                    catch (Exception exception)
                    {
                        ManagerLog.Error($"Could not load manager plugin from '{directory}': {exception}");
                    }
                }
            }
            else
            {
                Directory.CreateDirectory(root);
            }

            MapBuiltInRoutes(router);
        }
    }

    private static void LoadPluginDirectory(
        string directory,
        ManagerRouter<SessionManager> router,
        SessionManager sessions
    )
    {
        var assemblyPaths = ResolvePluginAssemblies(directory);
        if (assemblyPaths.Count == 0)
            return;

        foreach (var assemblyPath in assemblyPaths)
        {
            var loadContext = new ManagerPluginLoadContext(assemblyPath);
            var assembly = loadContext.LoadFromAssemblyPath(Path.GetFullPath(assemblyPath));
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                types = exception.Types.Where(type => type != null).ToArray();
            }

            foreach (
                var type in types.Where(type =>
                    type.IsPublic
                    && !type.IsAbstract
                    && typeof(IManagerPlugin).IsAssignableFrom(type)
                    && type.GetConstructor(Type.EmptyTypes) != null
                )
            )
            {
                IManagerPlugin instance;
                try
                {
                    instance = (IManagerPlugin)Activator.CreateInstance(type);
                }
                catch (Exception exception)
                {
                    ManagerLog.Error($"Could not create manager plugin type '{type.FullName}': {exception}");
                    continue;
                }

                LoadPluginInstance(instance, directory, router, sessions);
            }
        }
    }

    private static void LoadPluginInstance(
        IManagerPlugin instance,
        string directory,
        ManagerRouter<SessionManager> router,
        SessionManager sessions
    )
    {
        var id = ValidatePluginId(instance.Id);
        if (string.IsNullOrWhiteSpace(instance.Name))
            throw new InvalidOperationException($"Manager plugin '{id}' has an empty name.");
        if (_registry.Plugins.Any(plugin => string.Equals(plugin.Plugin.Id, id, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Manager plugin '{id}' is already loaded.");

        var webRoot = Path.Combine(directory, "wwwroot");
        var loaded = new LoadedManagerPlugin
        {
            Instance = instance,
            Plugin = instance,
            Directory = directory,
            WebRoot = webRoot,
        };
        _registry.Plugins.Add(loaded);

        var host = new ManagerPluginHost(loaded, _registry, router, sessions);
        try
        {
            instance.Initialize(host);
            host.Commit();
            ManagerLog.Info($"Loaded manager plugin '{id}' ({instance.Version}).");
        }
        catch (Exception exception)
        {
            _registry.Plugins.Remove(loaded);
            ManagerLog.Error($"Manager plugin '{id}' failed during initialization: {exception}");
        }
    }

    private static List<string> ResolvePluginAssemblies(string directory)
    {
        var manifestPath = Path.Combine(directory, "plugin.json");
        if (File.Exists(manifestPath))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = document.RootElement;
            var names = new List<string>();
            if (
                TryGetProperty(root, "assembly", out var assemblyValue)
                && assemblyValue.ValueKind == JsonValueKind.String
            )
                names.Add(assemblyValue.GetString());
            if (
                TryGetProperty(root, "assemblies", out var assembliesValue)
                && assembliesValue.ValueKind == JsonValueKind.Array
            )
            {
                foreach (var item in assembliesValue.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                        names.Add(item.GetString());
                }
            }

            if (names.Count > 0)
            {
                var resolved = new List<string>();
                foreach (
                    var name in names
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                )
                {
                    var fullPath = Path.GetFullPath(Path.Combine(directory, name));
                    if (!IsWithinDirectory(fullPath, directory))
                        throw new InvalidDataException($"Plugin assembly path '{name}' escapes the plugin directory.");
                    if (!File.Exists(fullPath))
                        throw new FileNotFoundException($"Plugin assembly '{name}' was not found.", fullPath);
                    resolved.Add(fullPath);
                }
                return resolved;
            }
        }

        return Directory
            .GetFiles(directory, "*.dll", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void MapBuiltInRoutes(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/manager/plugins", _ =>
        {
            lock (_registry.SyncRoot)
            {
                var plugins = _registry
                    .Plugins.OrderBy(plugin => plugin.Plugin.Id, StringComparer.OrdinalIgnoreCase)
                    .Select(plugin => new
                    {
                        id = plugin.Plugin.Id,
                        name = plugin.Plugin.Name,
                        version = plugin.Plugin.Version,
                        views = plugin
                            .Views.OrderBy(view => view.View.Order)
                            .ThenBy(view => view.View.Title, StringComparer.OrdinalIgnoreCase)
                            .Select(view => new
                            {
                                id = $"{plugin.Plugin.Id}:{view.View.Id}",
                                pluginId = plugin.Plugin.Id,
                                viewId = view.View.Id,
                                title = view.View.Title,
                                icon = view.View.Icon,
                                order = view.View.Order,
                                script = BuildAssetUrl(plugin.Plugin.Id, view.ScriptAsset),
                                styles = view
                                    .StylesAssets.Select(asset => BuildAssetUrl(plugin.Plugin.Id, asset))
                                    .ToArray(),
                            })
                            .ToArray(),
                    })
                    .ToArray();
                return ManagerApiResponses.Json(HttpStatusCode.OK, new { plugins });
            }
        });

        router.MapGet("/plugins/{pluginId}/assets/{file}", context =>
            ServeAsset(context.RouteValue("pluginId"), context.RouteValue("file"))
        );
        router.MapGet("/plugins/{pluginId}/assets/{folder}/{file}", context =>
            ServeAsset(context.RouteValue("pluginId"), context.RouteValue("folder"), context.RouteValue("file"))
        );
        router.MapGet("/plugins/{pluginId}/assets/{section}/{folder}/{file}", context =>
            ServeAsset(
                context.RouteValue("pluginId"),
                context.RouteValue("section"),
                context.RouteValue("folder"),
                context.RouteValue("file")
            )
        );
        router.MapGet("/plugins/{pluginId}/assets/{section}/{folder}/{subfolder}/{file}", context =>
            ServeAsset(
                context.RouteValue("pluginId"),
                context.RouteValue("section"),
                context.RouteValue("folder"),
                context.RouteValue("subfolder"),
                context.RouteValue("file")
            )
        );
    }

    private static ManagerApiResponse ServeAsset(string pluginId, params string[] segments)
    {
        LoadedManagerPlugin plugin;
        lock (_registry.SyncRoot)
        {
            plugin = _registry.Plugins.FirstOrDefault(item =>
                string.Equals(item.Plugin.Id, pluginId, StringComparison.OrdinalIgnoreCase)
            );
        }
        if (plugin == null || !Directory.Exists(plugin.WebRoot))
            return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Plugin asset was not found.");

        var contentType = ContentTypeFor(segments.LastOrDefault());
        if (contentType == null)
            return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Plugin asset was not found.");

        var path = Path.GetFullPath(Path.Combine(new[] { plugin.WebRoot }.Concat(segments).ToArray()));
        if (!IsWithinDirectory(path, plugin.WebRoot) || !File.Exists(path))
            return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Plugin asset was not found.");

        return ManagerApiResponses.Bytes(File.ReadAllBytes(path), contentType);
    }

    private static string ContentTypeFor(string file)
    {
        return Path.GetExtension(file ?? string.Empty).ToLowerInvariant() switch
        {
            ".css" => "text/css; charset=utf-8",
            ".js" or ".mjs" => "text/javascript; charset=utf-8",
            ".html" => "text/html; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".ico" => "image/x-icon",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".ttf" => "font/ttf",
            _ => null,
        };
    }

    internal static string ValidatePluginId(string value)
    {
        if (
            string.IsNullOrWhiteSpace(value)
            || value.Length > 64
            || value.Any(character =>
                !(character is >= 'a' and <= 'z')
                && !(character is >= '0' and <= '9')
                && character != '-'
                && character != '_'
                && character != '.'
            )
        )
            throw new ArgumentException(
                "Plugin id must be 1-64 characters of lowercase letters, digits, '.', '_' or '-'."
            );

        return value;
    }

    internal static string NormalizeRelativeAsset(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new ArgumentException("A relative asset path is required.");

        var normalized = relativePath.Replace('\\', '/').Trim();
        if (normalized.StartsWith("/", StringComparison.Ordinal))
            throw new ArgumentException("Plugin asset paths must be relative to the plugin wwwroot folder.");

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (
            segments.Length == 0
            || segments.Any(segment =>
                segment == "."
                || segment == ".."
                || segment.Contains(':')
                || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            )
        )
            throw new ArgumentException($"Invalid plugin asset path '{relativePath}'.");

        return string.Join("/", segments);
    }

    internal static bool IsWithinDirectory(string path, string directory)
    {
        var root =
            Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(path);
        return fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    internal static string BuildAssetUrl(string pluginId, string relativePath)
    {
        var escaped = string.Join(
            "/",
            relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString)
        );
        return $"/plugins/{Uri.EscapeDataString(pluginId)}/assets/{escaped}";
    }

    private sealed class ManagerPluginLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver _resolver;
        private readonly string _directory;

        public ManagerPluginLoadContext(string assemblyPath)
            : base(isCollectible: false)
        {
            _resolver = new AssemblyDependencyResolver(assemblyPath);
            _directory = Path.GetDirectoryName(Path.GetFullPath(assemblyPath)) ?? string.Empty;
        }

        protected override Assembly Load(AssemblyName assemblyName)
        {
            if (
                AssemblyLoadContext.Default.Assemblies.Any(assembly =>
                    string.Equals(assembly.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase)
                )
            )
                return null;

            var resolved = _resolver.ResolveAssemblyToPath(assemblyName);
            if (!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved))
                return LoadFromAssemblyPath(resolved);

            var candidate = Path.Combine(_directory, assemblyName.Name + ".dll");
            return File.Exists(candidate) ? LoadFromAssemblyPath(candidate) : null;
        }
    }
}

internal sealed class ManagerPluginRegistry
{
    public object SyncRoot { get; } = new();
    public List<LoadedManagerPlugin> Plugins { get; } = new();
}

internal sealed class LoadedManagerPlugin
{
    public IManagerPlugin Instance { get; set; }
    public IManagerPlugin Plugin { get; set; }
    public string Directory { get; set; }
    public string WebRoot { get; set; }
    public List<RegisteredManagerPluginView> Views { get; } = new();
}

internal sealed class RegisteredManagerPluginView
{
    public ManagerPluginView View { get; set; }
    public string ScriptAsset { get; set; }
    public string[] StylesAssets { get; set; } = Array.Empty<string>();
}

internal sealed class ManagerPluginHost : IManagerPluginHost
{
    private readonly LoadedManagerPlugin _loaded;
    private readonly ManagerPluginRegistry _registry;
    private readonly ManagerRouter<SessionManager> _router;
    private readonly SessionManager _sessions;
    private readonly List<Action> _pendingRoutes = new();
    private readonly List<RegisteredManagerPluginView> _pendingViews = new();

    public ManagerPluginHost(
        LoadedManagerPlugin loaded,
        ManagerPluginRegistry registry,
        ManagerRouter<SessionManager> router,
        SessionManager sessions
    )
    {
        _loaded = loaded;
        _registry = registry;
        _router = router;
        _sessions = sessions;
    }

    public string PluginId => _loaded.Plugin.Id;
    public string PluginDirectory => _loaded.Directory;
    public string AssetsDirectory => Path.Combine(_loaded.Directory, "wwwroot");

    public void RegisterView(ManagerPluginView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));

        var viewId = (view.Id ?? string.Empty).Trim();
        if (
            viewId.Length == 0
            || viewId.Length > 64
            || viewId.Any(character =>
                !char.IsLetterOrDigit(character) && character != '-' && character != '_' && character != '.'
            )
        )
            throw new ArgumentException("View id must be 1-64 letters, digits, '.', '_' or '-'.");

        if (string.IsNullOrWhiteSpace(view.Title))
            throw new ArgumentException("View title is required.");

        var key = $"{PluginId}:{viewId}";
        if (_pendingViews.Any(existing => string.Equals(existing.View.Id, viewId, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"View '{viewId}' is already registered by plugin '{PluginId}'.");

        var webRoot = AssetsDirectory;
        var scriptAsset = ResolveAsset(webRoot, view.Script, "view script");
        var styles = (view.Styles ?? Array.Empty<string>())
            .Where(style => !string.IsNullOrWhiteSpace(style))
            .Select(style => ResolveAsset(webRoot, style, "view stylesheet"))
            .ToArray();

        _pendingViews.Add(
            new RegisteredManagerPluginView
            {
                View = new ManagerPluginView
                {
                    Id = viewId,
                    Title = view.Title.Trim(),
                    Icon = string.IsNullOrWhiteSpace(view.Icon) ? "puzzle" : view.Icon.Trim(),
                    Order = view.Order,
                    Script = scriptAsset,
                    Styles = styles,
                },
                ScriptAsset = scriptAsset,
                StylesAssets = styles,
            }
        );
    }

    private static string ResolveAsset(string webRoot, string relativePath, string label)
    {
        var normalized = ManagerPluginManager.NormalizeRelativeAsset(relativePath);
        var fullPath = Path.GetFullPath(Path.Combine(webRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
        if (!ManagerPluginManager.IsWithinDirectory(fullPath, webRoot) || !File.Exists(fullPath))
            throw new FileNotFoundException($"Plugin {label} '{relativePath}' was not found in '{webRoot}'.", fullPath);

        return normalized;
    }

    public void Commit()
    {
        foreach (var route in _pendingRoutes)
            route();

        lock (_registry.SyncRoot)
        {
            _loaded.Views.AddRange(_pendingViews);
        }
    }

    public void MapGet(string path, Func<ManagerPluginRequest, Task<ManagerPluginResponse>> handler) =>
        QueueRoute("GET", path, handler);

    public void MapGet(string path, Func<ManagerPluginRequest, ManagerPluginResponse> handler) =>
        QueueRoute("GET", path, request => Task.FromResult(handler(request)));

    public void MapPost(string path, Func<ManagerPluginRequest, Task<ManagerPluginResponse>> handler) =>
        QueueRoute("POST", path, handler);

    public void MapPost(string path, Func<ManagerPluginRequest, ManagerPluginResponse> handler) =>
        QueueRoute("POST", path, request => Task.FromResult(handler(request)));

    public void MapPut(string path, Func<ManagerPluginRequest, Task<ManagerPluginResponse>> handler) =>
        QueueRoute("PUT", path, handler);

    public void MapPut(string path, Func<ManagerPluginRequest, ManagerPluginResponse> handler) =>
        QueueRoute("PUT", path, request => Task.FromResult(handler(request)));

    public void MapDelete(string path, Func<ManagerPluginRequest, Task<ManagerPluginResponse>> handler) =>
        QueueRoute("DELETE", path, handler);

    public void MapDelete(string path, Func<ManagerPluginRequest, ManagerPluginResponse> handler) =>
        QueueRoute("DELETE", path, request => Task.FromResult(handler(request)));

    private void QueueRoute(string method, string path, Func<ManagerPluginRequest, Task<ManagerPluginResponse>> handler)
    {
        if (handler == null)
            throw new ArgumentNullException(nameof(handler));
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("A plugin route path is required.", nameof(path));
        if (!path.StartsWith("/v1/plugins/", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Plugin routes must start with '/v1/plugins/'.");
        var prefix = $"/v1/plugins/{PluginId}/";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Plugin routes must start with '{prefix}'.");

        _pendingRoutes.Add(() =>
        {
            async Task<ManagerApiResponse> Adapted(ManagerRouteContext<SessionManager> context)
            {
                var request = new ManagerPluginRequest(
                    context.Request.Method,
                    context.Request.Path,
                    context.Request.Query,
                    context.RouteValues,
                    context.Request.Body
                );
                var response = await handler(request).ConfigureAwait(false);
                if (response == null)
                    throw new InvalidOperationException($"Plugin route '{method} {path}' returned no response.");

                return new ManagerApiResponse
                {
                    StatusCode = (HttpStatusCode)response.StatusCode,
                    Body = response.Body,
                    RawBody = response.RawBody,
                    ContentType = response.ContentType,
                };
            }

            switch (method)
            {
                case "GET":
                    _router.MapGet(path, Adapted);
                    break;
                case "POST":
                    _router.MapPost(path, Adapted);
                    break;
                case "PUT":
                    _router.MapPut(path, Adapted);
                    break;
                case "DELETE":
                    _router.MapDelete(path, Adapted);
                    break;
                default:
                    throw new ArgumentException($"Unsupported plugin route method '{method}'.");
            }
        });
    }

    public string[] GetProfiles() => ManagerProfileStore.ListProfiles();

    public string ResolveProfile(string profile) => ManagerProfileStore.ResolveExistingProfile(profile);

    public string GetProfileDirectory(string profile) => ManagerProfileStore.GetProfileDirectoryPath(profile);

    public string GetProfilePluginDirectory(string profile)
    {
        var directory = Path.Combine(GetProfileDirectory(profile), "Plugins", PluginId);
        Directory.CreateDirectory(directory);
        return directory;
    }

    public string GetSelectedCharacter(string profile) => ManagerProfileStore.GetSelectedCharacter(profile);

    public string GetSessionId(string profile)
    {
        var resolved = ResolveProfile(profile);
        return _sessions
            .List()
            .FirstOrDefault(session =>
                session.Running && session.Profile.Equals(resolved, StringComparison.OrdinalIgnoreCase)
            )
            ?.Id;
    }

    public async Task<ManagerPluginWorkerResult> SendWorkerCommandAsync(string profile, string command)
    {
        var sessionId = GetSessionId(profile);
        if (string.IsNullOrWhiteSpace(sessionId))
            throw new InvalidOperationException($"No running worker session was found for profile '{profile}'.");

        return await SendWorkerCommandToSessionAsync(sessionId, command).ConfigureAwait(false);
    }

    public async Task<ManagerPluginWorkerResult> SendWorkerCommandToSessionAsync(string sessionId, string command)
    {
        var response = await _sessions.SendAsync(sessionId, command).ConfigureAwait(false);
        return new ManagerPluginWorkerResult
        {
            Success = response.Success,
            Error = response.Error,
            Output = response.Output,
            Data = response.Data,
        };
    }

    public async Task<ManagerPluginWorkerResult> ExecuteWorkerPythonAsync(string profile, string source)
    {
        var sessionId = GetSessionId(profile);
        if (string.IsNullOrWhiteSpace(sessionId))
            throw new InvalidOperationException($"No running worker session was found for profile '{profile}'.");

        var result = await _sessions.ExecutePythonAsync(sessionId, source).ConfigureAwait(false);
        var sessionResult = result.Results.FirstOrDefault();
        return new ManagerPluginWorkerResult
        {
            Success = sessionResult?.Success == true,
            Error = sessionResult?.Error,
            Output = sessionResult?.Output,
        };
    }

    public void LogInfo(string message) => ManagerLog.Info($"[{PluginId}] {message}");

    public void LogError(string message) => ManagerLog.Error($"[{PluginId}] {message}");
}
