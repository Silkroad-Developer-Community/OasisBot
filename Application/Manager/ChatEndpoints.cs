using System;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using RSBot.Core.Objects;

namespace RSBot.Manager;

internal sealed class ChatViewResponse
{
    public string Profile { get; set; }
    public bool SessionRunning { get; set; }
    public JsonElement? State { get; set; }
    public string Error { get; set; }
}

internal sealed class ChatSendRequest
{
    public string Type { get; set; }
    public string Message { get; set; }
    public string Receiver { get; set; }
}

internal static class ChatEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/chat", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            var response = new ChatViewResponse { Profile = profile, SessionRunning = session != null };

            if (session != null)
            {
                try
                {
                    var workerResponse = await context
                        .Services.SendAsync(session.Id, "chat-state")
                        .ConfigureAwait(false);
                    if (workerResponse.Success)
                        response.State = workerResponse.Data;
                    else
                        response.Error = workerResponse.Error ?? "The worker did not return chat data.";
                }
                catch (Exception exception)
                {
                    response.Error = exception.Message;
                }
            }

            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapPost("/v1/profiles/{profile}/chat/send", async context =>
        {
            var request = context.ReadJson<ChatSendRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Chat message details are required.");

            if (!Enum.TryParse<ChatType>(request.Type, true, out var chatType) || !IsSendableChatType(chatType))
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid sendable chat type is required.");

            var message = (request.Message ?? string.Empty).Trim();
            if (message.Length == 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A chat message is required.");
            if (message.Length > 500)
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    "Chat messages must be at most 500 characters."
                );

            var receiver = (request.Receiver ?? string.Empty).Trim();
            if (chatType == ChatType.Private && receiver.Length == 0)
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    "A receiver is required for private messages."
                );
            if (receiver.Length > 128)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "The receiver name is too long.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to send chat messages.");

            var receiverToken = receiver.Length == 0 ? "-" : Convert.ToBase64String(Encoding.UTF8.GetBytes(receiver));
            var messageToken = Convert.ToBase64String(Encoding.UTF8.GetBytes(message));
            var command = $"chat-send {(int)chatType} {receiverToken} {messageToken}";
            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });
    }

    private static bool IsSendableChatType(ChatType type)
    {
        return type
            is ChatType.All
                or ChatType.Private
                or ChatType.Party
                or ChatType.Guild
                or ChatType.Union
                or ChatType.Academy
                or ChatType.Global;
    }

    private static SessionResponse FindSession(ManagerRouteContext<SessionManager> context, string profile)
    {
        return context
            .Services.List()
            .FirstOrDefault(item => item.Running && item.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase));
    }
}
