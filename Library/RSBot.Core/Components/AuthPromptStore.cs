using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.Components;

public sealed class AuthPromptRequest
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
}

public sealed class AuthPromptResponse
{
    public string Id { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

public static class AuthPromptStore
{
    private const string RequestFileName = "#auth-prompt.json";
    private const string ResponseFileName = "#auth-prompt-response.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public static AuthPromptRequest ReadRequest(string profileDirectory)
    {
        return ReadJson<AuthPromptRequest>(Path.Combine(profileDirectory, RequestFileName));
    }

    public static AuthPromptResponse ReadResponse(string profileDirectory)
    {
        return ReadJson<AuthPromptResponse>(Path.Combine(profileDirectory, ResponseFileName));
    }

    public static void WriteRequest(string profileDirectory, AuthPromptRequest request)
    {
        Directory.CreateDirectory(profileDirectory);
        WriteAtomic(Path.Combine(profileDirectory, RequestFileName), JsonSerializer.Serialize(request, JsonOptions));
    }

    public static void WriteResponse(string profileDirectory, AuthPromptResponse response)
    {
        Directory.CreateDirectory(profileDirectory);
        WriteAtomic(Path.Combine(profileDirectory, ResponseFileName), JsonSerializer.Serialize(response, JsonOptions));
    }

    public static void Clear(string profileDirectory)
    {
        DeleteIfExists(Path.Combine(profileDirectory, RequestFileName));
        DeleteIfExists(Path.Combine(profileDirectory, ResponseFileName));
    }

    public static async Task<AuthPromptResponse> RequestAsync(
        string profileDirectory,
        AuthPromptRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrWhiteSpace(profileDirectory))
            throw new ArgumentException("A profile directory is required.", nameof(profileDirectory));

        request.Id = Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(profileDirectory);
        DeleteIfExists(Path.Combine(profileDirectory, ResponseFileName));
        WriteRequest(profileDirectory, request);

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                AuthPromptResponse response = ReadResponse(profileDirectory);
                if (
                    response != null
                    && string.Equals(response.Id, request.Id, StringComparison.Ordinal)
                )
                {
                    DeleteIfExists(Path.Combine(profileDirectory, ResponseFileName));
                    return response;
                }

                await Task.Delay(200, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            DeleteIfExists(Path.Combine(profileDirectory, RequestFileName));
        }
    }

    private static T ReadJson<T>(string path)
        where T : class
    {
        try
        {
            if (!File.Exists(path))
                return null;

            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return null;

            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch (IOException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void WriteAtomic(string path, string content)
    {
        string temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporaryPath, content, new UTF8Encoding(false));
            File.Move(temporaryPath, path, true);
        }
        catch
        {
            DeleteIfExists(temporaryPath);
            throw;
        }
    }

    private static void DeleteIfExists(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
            // Best effort cleanup.
        }
    }
}
