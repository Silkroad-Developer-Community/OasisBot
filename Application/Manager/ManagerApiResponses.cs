using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;

namespace RSBot.Manager;

internal static class ManagerApiResponses
{
    public static ManagerApiResponse Json(HttpStatusCode status, object body) =>
        new() { StatusCode = status, Body = body };

    public static ManagerApiResponse Text(string content, string contentType) =>
        new()
        {
            StatusCode = HttpStatusCode.OK,
            Body = content,
            ContentType = contentType,
        };

    public static ManagerApiResponse Html(string content) => Text(content, "text/html; charset=utf-8");

    public static ManagerApiResponse Bytes(byte[] content, string contentType) =>
        new()
        {
            StatusCode = HttpStatusCode.OK,
            RawBody = content,
            ContentType = contentType,
        };

    public static ManagerApiResponse Error(HttpStatusCode status, string message, string code = null) =>
        Json(status, new ApiError { Error = message, Code = code });

    public static ManagerApiResponse Worker(
        WorkerResponse response,
        HttpStatusCode successStatus = HttpStatusCode.OK
    ) => response.Success ? Json(successStatus, response) : Error(HttpStatusCode.Conflict, response.Error);

    public static ManagerApiResponse FromException(Exception exception)
    {
        return exception switch
        {
            ClientPathMissingException => Error(HttpStatusCode.BadRequest, exception.Message, "client_path_missing"),
            KeyNotFoundException => Error(HttpStatusCode.NotFound, exception.Message),
            InvalidOperationException => Error(HttpStatusCode.Conflict, exception.Message),
            ArgumentException => Error(HttpStatusCode.BadRequest, exception.Message),
            JsonException => Error(HttpStatusCode.BadRequest, $"Invalid JSON request: {exception.Message}"),
            _ => InternalError(exception),
        };
    }

    private static ManagerApiResponse InternalError(Exception exception)
    {
        ManagerLog.Error($"Manager request failed: {exception}");
        return Error(HttpStatusCode.InternalServerError, exception.Message);
    }
}
