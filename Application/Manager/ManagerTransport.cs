using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal interface IManagerTransport : IDisposable
{
    void Start();
    Task ListenAsync(Func<ManagerApiRequest, Task<ManagerApiResponse>> handler, CancellationToken token);
}

internal sealed class ManagerApiRequest
{
    public string Method { get; set; }
    public string Path { get; set; }
    public string Query { get; set; } = string.Empty;
    public byte[] Body { get; set; }
}

internal sealed class ManagerApiResponse
{
    public HttpStatusCode StatusCode { get; set; }
    public object Body { get; set; }
    public byte[] RawBody { get; set; }
    public string ContentType { get; set; }
    public Action AfterWrite { get; set; }
}

internal sealed class LoopbackHttpTransport : IManagerTransport
{
    private const int MaxBodyBytes = 2 * 1024 * 1024;
    private readonly HttpListener _listener = new();

    public LoopbackHttpTransport(string address)
    {
        _listener.Prefixes.Add(address);
    }

    public void Start()
    {
        _listener.Start();
    }

    public async Task ListenAsync(Func<ManagerApiRequest, Task<ManagerApiResponse>> handler, CancellationToken token)
    {
        using var cancellationRegistration = token.Register(_listener.Close);
        while (!token.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (HttpListenerException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (ObjectDisposedException) when (token.IsCancellationRequested)
            {
                return;
            }

            _ = Task.Run(() => ProcessRequestAsync(context, handler));
        }
    }

    public void Dispose()
    {
        _listener.Close();
    }

    private static async Task ProcessRequestAsync(
        HttpListenerContext context,
        Func<ManagerApiRequest, Task<ManagerApiResponse>> handler
    )
    {
        try
        {
            if (context.Request.ContentLength64 > MaxBodyBytes)
            {
                await WriteResponseAsync(
                        context,
                        new ManagerApiResponse
                        {
                            StatusCode = HttpStatusCode.RequestEntityTooLarge,
                            Body = new ApiError { Error = "Request body exceeds the 2 MB limit." },
                        }
                    )
                    .ConfigureAwait(false);
                return;
            }

            var body = await ReadBodyAsync(context.Request.InputStream).ConfigureAwait(false);
            if (body.Length > MaxBodyBytes)
            {
                await WriteResponseAsync(
                        context,
                        new ManagerApiResponse
                        {
                            StatusCode = HttpStatusCode.RequestEntityTooLarge,
                            Body = new ApiError { Error = "Request body exceeds the 2 MB limit." },
                        }
                    )
                    .ConfigureAwait(false);
                return;
            }

            var request = new ManagerApiRequest
            {
                Method = context.Request.HttpMethod,
                Path = NormalizePath(context.Request.Url?.AbsolutePath),
                Query = context.Request.Url?.Query ?? string.Empty,
                Body = body,
            };
            var response = await handler(request).ConfigureAwait(false);
            await WriteResponseAsync(context, response).ConfigureAwait(false);
            response.AfterWrite?.Invoke();
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Manager transport request failed: {exception}");
            await WriteResponseAsync(
                    context,
                    new ManagerApiResponse
                    {
                        StatusCode = HttpStatusCode.InternalServerError,
                        Body = new ApiError { Error = exception.Message },
                    }
                )
                .ConfigureAwait(false);
        }
        finally
        {
            context.Response.Close();
        }
    }

    private static async Task<byte[]> ReadBodyAsync(Stream input)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(chunk, 0, chunk.Length).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
                return new byte[MaxBodyBytes + 1];

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static async Task WriteResponseAsync(HttpListenerContext context, ManagerApiResponse response)
    {
        var contentType = response.ContentType ?? "application/json; charset=utf-8";
        byte[] payload;
        if (response.RawBody != null)
        {
            payload = response.RawBody;
        }
        else if (response.Body is string text && IsTextContentType(contentType))
        {
            payload = Encoding.UTF8.GetBytes(text);
        }
        else
        {
            var body = response.Body ?? new { };
            payload = JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), ManagerProtocol.JsonOptions);
        }

        context.Response.StatusCode = (int)response.StatusCode;
        context.Response.ContentType = contentType;
        context.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
        context.Response.Headers["Pragma"] = "no-cache";
        context.Response.Headers["Expires"] = "0";
        context.Response.ContentLength64 = payload.Length;
        await context.Response.OutputStream.WriteAsync(payload).ConfigureAwait(false);
    }

    private static bool IsTextContentType(string contentType)
    {
        return contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
            || contentType.StartsWith("application/javascript", StringComparison.OrdinalIgnoreCase)
            || contentType.StartsWith("image/svg+xml", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path == "/")
            return "/";

        return path.TrimEnd('/');
    }
}
