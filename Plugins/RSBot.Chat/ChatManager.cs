using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.Objects;
using RSBot.Core.Plugins;

namespace RSBot.Chat
{
    public class ChatManager
    {
        private const int MaxHistoryEntries = 300;
        private static readonly object HistoryLock = new();
        private static readonly List<ChatHistoryEntry> History = new();
        private static long _nextHistoryId;
        private static (ChatType Type, string Receiver, string Message, DateTime Time)? _lastOutgoing;

        string lastWhisper;

        public ChatManager()
        {
            SubscribeEvents();
        }

        public static void Send(ChatType type, string message, string receiver = null)
        {
            if (type == ChatType.Global)
                Bundle.Chat.SendGlobalChatPacket(message);
            else
                Bundle.Chat.SendChatPacket(type, message, receiver);

            if (type == ChatType.Private)
            {
                PlayerConfig.Profile.LastWhisper = receiver;
                PlayerConfig.Save();
            }

            RecordOutgoing(type, message, receiver);
        }

        private void SubscribeEvents()
        {
            EventManager.SubscribeEvent("OnEnterGame", OnEnterGame);
            EventManager.SubscribeEvent("OnMessageReceived", new Action<string, string, ChatType>(OnMessageReceived));
        }

        private void OnEnterGame()
        {
            lastWhisper = PlayerConfig.Profile.LastWhisper;
        }

        private static void OnMessageReceived(string message, string sender, ChatType type)
        {
            lock (HistoryLock)
            {
                if (
                    _lastOutgoing.HasValue
                    && _lastOutgoing.Value.Type == type
                    && string.Equals(_lastOutgoing.Value.Message, message, StringComparison.Ordinal)
                    && string.Equals(
                        sender ?? string.Empty,
                        Game.Player?.Name ?? string.Empty,
                        StringComparison.OrdinalIgnoreCase
                    )
                    && DateTime.UtcNow - _lastOutgoing.Value.Time < TimeSpan.FromSeconds(5)
                )
                {
                    _lastOutgoing = null;
                    return;
                }

                AddEntry(sender ?? string.Empty, type, null, message ?? string.Empty, false);
            }
        }

        private static void RecordOutgoing(ChatType type, string message, string receiver)
        {
            lock (HistoryLock)
            {
                _lastOutgoing = (type, receiver ?? string.Empty, message ?? string.Empty, DateTime.UtcNow);
                AddEntry(Game.Player?.Name ?? "Me", type, receiver, message ?? string.Empty, true);
            }
        }

        private static void AddEntry(string sender, ChatType type, string receiver, string message, bool isOutgoing)
        {
            History.Add(
                new ChatHistoryEntry
                {
                    Id = ++_nextHistoryId,
                    Timestamp = DateTimeOffset.Now,
                    Type = type.ToString(),
                    Sender = sender,
                    Receiver = string.IsNullOrWhiteSpace(receiver) ? null : receiver,
                    Message = message,
                    IsOutgoing = isOutgoing,
                }
            );
            if (History.Count > MaxHistoryEntries)
                History.RemoveRange(0, History.Count - MaxHistoryEntries);
        }

        private static ChatHistoryEntry[] GetHistorySnapshot()
        {
            lock (HistoryLock)
            {
                return History.ToArray();
            }
        }

        public bool CanHandleWorkerCommand(string command)
        {
            return command.Equals("chat-state", StringComparison.OrdinalIgnoreCase)
                || command.StartsWith("chat-send ", StringComparison.OrdinalIgnoreCase);
        }

        public Task<WorkerCommandResult> HandleWorkerCommandAsync(string command, CancellationToken cancellationToken)
        {
            if (command.Equals("chat-state", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(
                    new WorkerCommandResult
                    {
                        Success = true,
                        Data = new
                        {
                            Character = Game.Player?.Name ?? string.Empty,
                            LastWhisper = PlayerConfig.Profile.LastWhisper ?? string.Empty,
                            Messages = GetHistorySnapshot(),
                        },
                    }
                );
            }

            if (command.StartsWith("chat-send ", StringComparison.OrdinalIgnoreCase))
            {
                if (!Game.Ready || Game.Player == null)
                    return Task.FromResult(
                        new WorkerCommandResult
                        {
                            Success = false,
                            Error = "The session is not connected to a character.",
                        }
                    );

                var parts = command.Substring("chat-send ".Length).Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (
                    parts.Length < 3
                    || !int.TryParse(parts[0], out var typeValue)
                    || !Enum.IsDefined(typeof(ChatType), typeValue)
                )
                    return Task.FromResult(
                        new WorkerCommandResult { Success = false, Error = "Invalid chat command payload." }
                    );

                var chatType = (ChatType)typeValue;
                if (!IsSendableChatType(chatType))
                    return Task.FromResult(
                        new WorkerCommandResult { Success = false, Error = $"Chat type '{chatType}' cannot be sent." }
                    );

                string receiver;
                string message;
                try
                {
                    receiver = DecodeBase64Token(parts[1]);
                    message = DecodeBase64Token(parts[2]);
                }
                catch (FormatException)
                {
                    return Task.FromResult(
                        new WorkerCommandResult { Success = false, Error = "Invalid chat command encoding." }
                    );
                }

                if (string.IsNullOrWhiteSpace(message))
                    return Task.FromResult(
                        new WorkerCommandResult { Success = false, Error = "A message is required." }
                    );
                if (message.Length > 500)
                    return Task.FromResult(
                        new WorkerCommandResult
                        {
                            Success = false,
                            Error = "Chat messages must be at most 500 characters.",
                        }
                    );
                if (chatType == ChatType.Private && string.IsNullOrWhiteSpace(receiver))
                    return Task.FromResult(
                        new WorkerCommandResult
                        {
                            Success = false,
                            Error = "A receiver is required for private messages.",
                        }
                    );

                Send(chatType, message, chatType == ChatType.Private ? receiver.Trim() : null);
                return Task.FromResult(
                    new WorkerCommandResult { Success = true, Data = new { Sent = true, Type = chatType.ToString() } }
                );
            }

            return Task.FromResult(new WorkerCommandResult { Success = false, Error = "Unknown chat command." });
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

        private static string DecodeBase64Token(string token)
        {
            if (string.IsNullOrEmpty(token) || token == "-")
                return string.Empty;

            return Encoding.UTF8.GetString(Convert.FromBase64String(token));
        }

        private sealed class ChatHistoryEntry
        {
            public long Id { get; set; }
            public DateTimeOffset Timestamp { get; set; }
            public string Type { get; set; }
            public string Sender { get; set; }
            public string Receiver { get; set; }
            public string Message { get; set; }
            public bool IsOutgoing { get; set; }
        }
    }
}
