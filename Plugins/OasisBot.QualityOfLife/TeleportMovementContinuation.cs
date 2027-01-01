using System;
using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.Network;
using RSBot.Core.Objects;

namespace OasisBot.QualityOfLife;

/// <summary>
///     Sends a move packet in the same direction after a teleport so movement continues
///     immediately instead of stopping at the teleport destination.
/// </summary>
internal static class TeleportMovementContinuation
{
    private static readonly object Sync = new();
    private static bool _hasPendingMapTeleport;
    private static float _pendingMapTeleportX;
    private static float _pendingMapTeleportY;

    private static bool Enabled => GlobalConfig.Profile?.QualityOfLife?.ContinueMovementAfterTeleport == true;

    private static float ContinueDistance
    {
        get
        {
            var distance = GlobalConfig.Profile?.QualityOfLife?.TeleportMoveDistance ?? 10f;
            return float.IsFinite(distance) ? Math.Clamp(distance, 0.5f, 100f) : 10f;
        }
    }

    public static void Initialize()
    {
        EventManager.SubscribeEvent("OnPlayerTeleport", new Action<float, float>(OnPlayerTeleport));
        EventManager.SubscribeEvent("OnTeleportStart", OnMapTeleportStart);
        EventManager.SubscribeEvent("OnTeleportComplete", OnMapTeleportComplete);
        EventManager.SubscribeEvent("OnLoadCharacter", Reset);
    }

    public static void Reset()
    {
        lock (Sync)
        {
            _hasPendingMapTeleport = false;
            _pendingMapTeleportX = 0f;
            _pendingMapTeleportY = 0f;
        }
    }

    private static void OnPlayerTeleport(float directionX, float directionY)
    {
        if (!Enabled)
            return;

        SendMoveInDirection(directionX, directionY);
    }

    private static void OnMapTeleportStart()
    {
        if (!Enabled || Game.Player == null || !Game.Player.Movement.Moving)
            return;

        if (!Game.Player.Movement.TryGetDirection(out var directionX, out var directionY))
            return;

        lock (Sync)
        {
            _hasPendingMapTeleport = true;
            _pendingMapTeleportX = directionX;
            _pendingMapTeleportY = directionY;
        }
    }

    private static void OnMapTeleportComplete()
    {
        if (!Enabled)
        {
            Reset();
            return;
        }

        float directionX;
        float directionY;

        lock (Sync)
        {
            if (!_hasPendingMapTeleport)
                return;

            directionX = _pendingMapTeleportX;
            directionY = _pendingMapTeleportY;
            _hasPendingMapTeleport = false;
        }

        SendMoveInDirection(directionX, directionY);
    }

    private static void SendMoveInDirection(float directionX, float directionY)
    {
        var player = Game.Player;
        if (player == null || !Game.Ready)
            return;

        var length = MathF.Sqrt(directionX * directionX + directionY * directionY);
        if (length <= 0.0001f)
            return;

        directionX /= length;
        directionY /= length;

        var current = player.Position;
        var destinationX = current.X + directionX * ContinueDistance;
        var destinationY = current.Y + directionY * ContinueDistance;
        var destination = new Position(destinationX, destinationY, current.Region) { ZOffset = current.ZOffset };

        var packet = new Packet(0x7021);
        packet.WriteByte(1);

        if (!player.IsInDungeon)
        {
            packet.WriteUShort(destination.Region.Id);
            packet.WriteShort(destination.XOffset);
            packet.WriteShort(destination.ZOffset);
            packet.WriteShort(destination.YOffset);
        }
        else
        {
            packet.WriteUShort(current.Region.Id);
            packet.WriteInt((int)destination.XOffset);
            packet.WriteInt((int)destination.ZOffset);
            packet.WriteInt((int)destination.YOffset);
        }

        PacketManager.SendPacket(packet, PacketDestination.Server);
        Log.Debug(
            $"Continuing movement after teleport ({directionX:F2}, {directionY:F2}) -> ({destinationX:F1}, {destinationY:F1})."
        );
    }
}
