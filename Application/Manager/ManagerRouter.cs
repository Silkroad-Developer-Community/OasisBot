using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal sealed class ManagerRouter<TServices>
{
    private readonly List<Route> _routes = new();

    public void MapGet(string template, Func<ManagerRouteContext<TServices>, ManagerApiResponse> handler) =>
        Map("GET", template, context => Task.FromResult(handler(context)));

    public void MapGet(string template, Func<ManagerRouteContext<TServices>, Task<ManagerApiResponse>> handler) =>
        Map("GET", template, handler);

    public void MapPost(string template, Func<ManagerRouteContext<TServices>, ManagerApiResponse> handler) =>
        Map("POST", template, context => Task.FromResult(handler(context)));

    public void MapPost(string template, Func<ManagerRouteContext<TServices>, Task<ManagerApiResponse>> handler) =>
        Map("POST", template, handler);

    public void MapPut(string template, Func<ManagerRouteContext<TServices>, ManagerApiResponse> handler) =>
        Map("PUT", template, context => Task.FromResult(handler(context)));

    public void MapPut(string template, Func<ManagerRouteContext<TServices>, Task<ManagerApiResponse>> handler) =>
        Map("PUT", template, handler);

    public void MapDelete(string template, Func<ManagerRouteContext<TServices>, ManagerApiResponse> handler) =>
        Map("DELETE", template, context => Task.FromResult(handler(context)));

    public void MapDelete(string template, Func<ManagerRouteContext<TServices>, Task<ManagerApiResponse>> handler) =>
        Map("DELETE", template, handler);

    public async Task<ManagerApiResponse> DispatchAsync(ManagerApiRequest request, TServices services)
    {
        var pathSegments = SplitPath(request.Path);
        foreach (var route in _routes)
        {
            if (!TryMatch(route.Segments, pathSegments, out var values))
                continue;
            if (!route.Method.Equals(request.Method, StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                var context = new ManagerRouteContext<TServices>(request, values, services);
                return await route.Handler(context).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                return ManagerApiResponses.FromException(exception);
            }
        }

        return ManagerApiResponses.Error(System.Net.HttpStatusCode.NotFound, "API route not found.");
    }

    private void Map(
        string method,
        string template,
        Func<ManagerRouteContext<TServices>, Task<ManagerApiResponse>> handler
    )
    {
        if (handler == null)
            throw new ArgumentNullException(nameof(handler));

        var segments = ParseTemplate(template);
        var route = new Route(method, segments, handler);
        if (
            _routes.Any(existing =>
                existing.Method.Equals(method, StringComparison.OrdinalIgnoreCase)
                && RoutesOverlap(existing.Segments, segments)
            )
        )
            throw new InvalidOperationException($"Route '{method} {template}' overlaps with a registered route.");

        _routes.Add(route);
        _routes.Sort((left, right) => right.LiteralCount.CompareTo(left.LiteralCount));
    }

    private static string[] ParseTemplate(string template)
    {
        if (string.IsNullOrWhiteSpace(template) || !template.StartsWith("/", StringComparison.Ordinal))
            throw new ArgumentException("Route templates must be absolute paths.", nameof(template));

        var segments = SplitPath(template);
        var parameterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var segment in segments)
        {
            if (!IsParameter(segment))
            {
                if (segment.Contains('{') || segment.Contains('}'))
                    throw new ArgumentException($"Invalid route parameter in '{template}'.", nameof(template));
                continue;
            }

            var name = ParameterName(segment);
            if (name.Length == 0 || name.Any(character => !char.IsLetterOrDigit(character) && character != '_'))
                throw new ArgumentException($"Invalid route parameter in '{template}'.", nameof(template));
            if (!parameterNames.Add(name))
                throw new ArgumentException($"Duplicate route parameter '{name}' in '{template}'.", nameof(template));
        }

        return segments;
    }

    private static bool TryMatch(string[] template, string[] path, out Dictionary<string, string> values)
    {
        values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (template.Length != path.Length)
            return false;

        for (var index = 0; index < template.Length; index++)
        {
            if (IsParameter(template[index]))
            {
                values.Add(ParameterName(template[index]), Uri.UnescapeDataString(path[index]));
                continue;
            }

            if (!template[index].Equals(path[index], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private static bool RoutesOverlap(string[] left, string[] right)
    {
        if (left.Length != right.Length)
            return false;

        for (var index = 0; index < left.Length; index++)
        {
            if (
                !IsParameter(left[index])
                && !IsParameter(right[index])
                && !left[index].Equals(right[index], StringComparison.OrdinalIgnoreCase)
            )
                return false;
        }

        return true;
    }

    private static string[] SplitPath(string path) =>
        (path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static bool IsParameter(string segment) => segment.Length > 2 && segment[0] == '{' && segment[^1] == '}';

    private static string ParameterName(string segment) => segment.Substring(1, segment.Length - 2);

    private sealed class Route
    {
        public Route(
            string method,
            string[] segments,
            Func<ManagerRouteContext<TServices>, Task<ManagerApiResponse>> handler
        )
        {
            Method = method;
            Segments = segments;
            Handler = handler;
            LiteralCount = segments.Count(segment => !IsParameter(segment));
        }

        public string Method { get; }
        public string[] Segments { get; }
        public Func<ManagerRouteContext<TServices>, Task<ManagerApiResponse>> Handler { get; }
        public int LiteralCount { get; }
    }
}

internal sealed class ManagerRouteContext<TServices>
{
    private readonly IReadOnlyDictionary<string, string> _routeValues;

    public ManagerRouteContext(
        ManagerApiRequest request,
        IReadOnlyDictionary<string, string> routeValues,
        TServices services
    )
    {
        Request = request;
        _routeValues = routeValues;
        Services = services;
    }

    public ManagerApiRequest Request { get; }
    public TServices Services { get; }
    public IReadOnlyDictionary<string, string> RouteValues => _routeValues;

    public string RouteValue(string name) =>
        _routeValues.TryGetValue(name, out var value)
            ? value
            : throw new ArgumentException($"Route parameter '{name}' was not defined.", nameof(name));

    public TBody ReadJson<TBody>()
        where TBody : class => JsonSerializer.Deserialize<TBody>(Request.Body, ManagerProtocol.JsonOptions);
}
