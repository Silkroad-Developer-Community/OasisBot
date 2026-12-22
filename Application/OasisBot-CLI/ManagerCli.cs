using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace RSBot.CLI;

internal static class ManagerCli
{
    private const int MaxScriptBytes = 1024 * 1024;
    private const string ManagerAddress = "http://127.0.0.1:32100/";
    private static readonly HttpClient Client = new()
    {
        BaseAddress = new Uri(ManagerAddress),
        Timeout = TimeSpan.FromMinutes(30),
    };

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0)
            return ShowUsage();

        try
        {
            var options = ParseArguments(args);
            if (options.Help)
            {
                ShowUsage();
                return 0;
            }

            var source = await ReadSourceAsync(options).ConfigureAwait(false);
            var target = await ResolveTargetAsync(options).ConfigureAwait(false);
            return await ExecuteAsync(target, source, options.Args.ToArray()).ConfigureAwait(false);
        }
        catch (Exception exception)
            when (exception is IOException || exception is ArgumentException || exception is InvalidOperationException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static CliOptions ParseArguments(string[] args)
    {
        var options = new CliOptions();
        var positionals = new List<string>();
        var filePath = (string)null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (
                arg.Equals("-h", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("--help", StringComparison.OrdinalIgnoreCase)
            )
            {
                options.Help = true;
                return options;
            }

            if (TryReadOption(args, ref i, "-g", "--game", out var gameValue, out var isGame))
            {
                if (!isGame)
                    throw new ArgumentException($"{args[i]} requires a game name.");
                AddValues(options.Games, gameValue);
                continue;
            }

            if (TryReadOption(args, ref i, "-p", "--profile", out var profileValue, out var isProfile))
            {
                if (!isProfile)
                    throw new ArgumentException($"{args[i]} requires a profile name.");
                AddValues(options.Profiles, profileValue);
                continue;
            }

            if (TryReadOption(args, ref i, "-f", "--file", out var fileValue, out var isFile))
            {
                if (!isFile)
                    throw new ArgumentException($"{args[i]} requires a script file path.");
                if (filePath != null)
                    throw new ArgumentException("Only one script file can be specified.");
                filePath = fileValue;
                continue;
            }

            if (arg.StartsWith("-", StringComparison.Ordinal))
                throw new ArgumentException($"Unknown option '{arg}'.");

            positionals.Add(arg);
        }

        if (options.Games.Count == 0 && options.Profiles.Count == 0)
        {
            if (positionals.Count == 0)
                throw new ArgumentException("Specify a session target, or use -g/--game and/or -p/--profile.");

            options.LegacyTarget = positionals[0];
            positionals.RemoveAt(0);
        }

        if (filePath != null)
        {
            if (positionals.Count > 0)
                throw new ArgumentException("Python source and -f/--file cannot be used together.");
            options.FilePath = filePath;
        }
        else
        {
            options.Source = string.Join(" ", positionals);
            if (string.IsNullOrWhiteSpace(options.Source))
                throw new ArgumentException("Python source cannot be empty.");
        }

        return options;
    }

    private static bool TryReadOption(
        string[] args,
        ref int index,
        string shortName,
        string longName,
        out string value,
        out bool matched
    )
    {
        var arg = args[index];
        value = null;
        matched = false;

        if (
            arg.Equals(shortName, StringComparison.OrdinalIgnoreCase)
            || arg.Equals(longName, StringComparison.OrdinalIgnoreCase)
        )
        {
            matched = true;
            if (index + 1 >= args.Length)
                return true;
            value = args[++index];
            return true;
        }

        var equalsIndex = arg.IndexOf('=');
        if (equalsIndex <= 0)
            return false;

        var name = arg.Substring(0, equalsIndex);
        if (
            !name.Equals(shortName, StringComparison.OrdinalIgnoreCase)
            && !name.Equals(longName, StringComparison.OrdinalIgnoreCase)
        )
            return false;

        matched = true;
        value = arg.Substring(equalsIndex + 1);
        return true;
    }

    private static void AddValues(List<string> values, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new ArgumentException("Option value cannot be empty.");

        foreach (var value in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            values.Add(value);
    }

    private static async Task<string> ReadSourceAsync(CliOptions options)
    {
        string source;
        if (options.FilePath != null)
        {
            var path = Path.GetFullPath(options.FilePath);
            var file = new FileInfo(path);
            if (!file.Exists)
                throw new FileNotFoundException("Python script file was not found.", path);
            if (file.Length > MaxScriptBytes)
                throw new InvalidOperationException("Python script files must be 1 MB or smaller.");

            source = await File.ReadAllTextAsync(path, Encoding.UTF8).ConfigureAwait(false);
        }
        else
        {
            source = options.Source;
        }

        if (string.IsNullOrWhiteSpace(source))
            throw new ArgumentException("Python source cannot be empty.");
        if (Encoding.UTF8.GetByteCount(source) > MaxScriptBytes)
            throw new InvalidOperationException("Python source must be 1 MB or smaller.");

        return source;
    }

    private static async Task<string> ResolveTargetAsync(CliOptions options)
    {
        if (options.Games.Count == 0 && options.Profiles.Count == 0)
            return options.LegacyTarget;

        var sessions = await Client
            .GetFromJsonAsync<SessionInfo[]>("v1/sessions", CliProtocol.JsonOptions)
            .ConfigureAwait(false);
        if (sessions == null)
            throw new InvalidOperationException("The manager returned an empty session list.");

        HashSet<string> gameProfiles = null;
        var allGames = options.Games.Any(value => value.Equals("all", StringComparison.OrdinalIgnoreCase));
        if (options.Games.Count > 0 && !allGames)
        {
            var clients = await Client
                .GetFromJsonAsync<ClientInfo[]>("v1/clients", CliProtocol.JsonOptions)
                .ConfigureAwait(false);
            if (clients == null)
                throw new InvalidOperationException("The manager returned an empty game/client list.");

            gameProfiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var game in options.Games)
            {
                var matches = clients
                    .Where(client => client.Name.Equals(game, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (matches.Length == 0)
                    throw new InvalidOperationException($"Game/client '{game}' was not found.");

                foreach (var client in matches)
                foreach (var profile in client.Profiles ?? Array.Empty<string>())
                    gameProfiles.Add(profile);
            }
        }

        var allProfiles = options.Profiles.Any(value => value.Equals("all", StringComparison.OrdinalIgnoreCase));
        var matchedSessions = sessions
            .Where(session => session.Running)
            .Where(session => allGames || gameProfiles == null || gameProfiles.Contains(session.Profile))
            .Where(session =>
                allProfiles
                || options.Profiles.Count == 0
                || options.Profiles.Any(profile => profile.Equals(session.Profile, StringComparison.OrdinalIgnoreCase))
            )
            .ToArray();

        if (matchedSessions.Length == 0)
            throw new InvalidOperationException(
                $"No running session matched the requested selection ({DescribeSelection(options)})."
            );

        return string.Join(",", matchedSessions.Select(session => session.Id));
    }

    private static string DescribeSelection(CliOptions options)
    {
        var parts = new List<string>();
        if (options.Games.Count > 0)
            parts.Add("game=" + string.Join(",", options.Games));
        if (options.Profiles.Count > 0)
            parts.Add("profile=" + string.Join(",", options.Profiles));
        return string.Join(" ", parts);
    }

    private static async Task<int> ExecuteAsync(string target, string source, string[] args)
    {
        try
        {
            using var response = await Client
                .PostAsJsonAsync(
                    "v1/scripts/execute",
                    new PythonExecutionRequest
                    {
                        Target = target,
                        Source = source,
                        Args = args,
                    },
                    CliProtocol.JsonOptions
                )
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine(await ReadApiErrorAsync(response).ConfigureAwait(false));
                return 1;
            }

            var result = await response
                .Content.ReadFromJsonAsync<PythonExecutionResponse>(CliProtocol.JsonOptions)
                .ConfigureAwait(false);
            if (result?.Results == null)
                throw new JsonException("The manager returned an empty script execution response.");

            foreach (var session in result.Results)
            {
                Console.WriteLine($"[{session.SessionId}] {(session.Success ? "succeeded" : "failed")}");
                if (!string.IsNullOrEmpty(session.Output))
                {
                    Console.Write(session.Output);
                    if (!session.Output.EndsWith('\n'))
                        Console.WriteLine();
                }

                if (!session.Success)
                    Console.Error.WriteLine($"[{session.SessionId}] {session.Error}");
            }

            return result.Success ? 0 : 1;
        }
        catch (HttpRequestException exception)
        {
            Console.Error.WriteLine($"Could not reach the local manager: {exception.Message}");
            return 1;
        }
        catch (JsonException exception)
        {
            Console.Error.WriteLine($"Invalid response from the local manager: {exception.Message}");
            return 1;
        }
    }

    private static int ShowUsage()
    {
        Console.Error.WriteLine(
            "Usage: OasisBot-CLI -g <game> [-p <profile>] <python-source>\n"
                + "       OasisBot-CLI -g <game> [-p <profile>] -f <path-to-file>\n"
                + "       OasisBot-CLI -p <profile> <python-source>\n"
                + "       OasisBot-CLI -p <profile> -f <path-to-file>\n"
                + "       OasisBot-CLI <session-id[,session-id...]|all> <python-source>\n"
                + "       OasisBot-CLI <session-id[,session-id...]|all> -f <path-to-file>\n"
                + "       OasisBot-CLI <target...> -f <path-to-file> -- <script args...>\n"
                + "\n"
                + "Options:\n"
                + "  -g, --game <name[,name...]|all>       Target sessions by game/client name.\n"
                + "  -p, --profile <name[,name...]|all>    Target sessions by profile name.\n"
                + "  -f, --file <path>                     Execute a Python script file.\n"
                + "  -- <args...>                          Pass remaining arguments to the script as sys.argv.\n"
                + "  -h, --help                            Show this help."
        );
        return 2;
    }

    private static async Task<string> ReadApiErrorAsync(HttpResponseMessage response)
    {
        try
        {
            var error = await response
                .Content.ReadFromJsonAsync<ApiError>(CliProtocol.JsonOptions)
                .ConfigureAwait(false);
            return error?.Error ?? $"Manager returned HTTP {(int)response.StatusCode}.";
        }
        catch (JsonException)
        {
            return $"Manager returned HTTP {(int)response.StatusCode}.";
        }
    }

    private sealed class CliOptions
    {
        public List<string> Games { get; } = new();
        public List<string> Profiles { get; } = new();
        public string LegacyTarget { get; set; }
        public string Source { get; set; }
        public string FilePath { get; set; }
        public List<string> Args { get; } = new();
        public bool Help { get; set; }
    }

    private static class CliProtocol
    {
        public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = true,
        };
    }

    private sealed class PythonExecutionRequest
    {
        public string Target { get; set; }
        public string Source { get; set; }
        public string[] Args { get; set; }
    }

    private sealed class PythonExecutionResponse
    {
        public bool Success { get; set; }
        public PythonSessionResult[] Results { get; set; }
    }

    private sealed class PythonSessionResult
    {
        public string SessionId { get; set; }
        public bool Success { get; set; }
        public string Output { get; set; }
        public string Error { get; set; }
    }

    private sealed class SessionInfo
    {
        public string Id { get; set; }
        public string Profile { get; set; }
        public bool Running { get; set; }
    }

    private sealed class ClientInfo
    {
        public string Name { get; set; }
        public string[] Profiles { get; set; }
    }

    private sealed class ApiError
    {
        public string Error { get; set; }
    }
}
