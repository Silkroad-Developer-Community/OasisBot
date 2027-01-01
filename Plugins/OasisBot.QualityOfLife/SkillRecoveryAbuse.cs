using System;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Extensions;
using RSBot.Core.Network;
using RSBot.Core.Objects;

namespace OasisBot.QualityOfLife;

/// <summary>
///     Queues client movement requests made during a skill cast and replays them when the
///     cast finishes, so the movement happens during the skill's recovery timeframe.
///     During recovery, WASD/arrow input is read directly and synthesized into move-to
///     commands on the world axes (including diagonal quarter angles).
/// </summary>
internal static class SkillRecoveryAbuse
{
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkA = 0x41;
    private const int VkD = 0x44;
    private const int VkS = 0x53;
    private const int VkW = 0x57;

    private static readonly object Sync = new();
    private static int _castEndTick;
    private static int _recoveryEndTick;
    private static bool _clientUnlocked;
    private static bool _hasPendingWasd;
    private static bool _wasdHeld;
    private static float _pendingWasdX;
    private static float _pendingWasdY;
    private static float _lastWasdX;
    private static float _lastWasdY;
    private static Packet _queuedMove;
    private static uint _targetUniqueId;

    private static bool Enabled => GlobalConfig.Profile?.QualityOfLife?.AbuseSkillRecoveryTimeframe == true;

    private static float SyntheticMoveDistance
    {
        get
        {
            var distance = GlobalConfig.Profile?.QualityOfLife?.WasdMoveDistance ?? 5f;
            return float.IsFinite(distance) ? Math.Clamp(distance, 0.5f, 100f) : 5f;
        }
    }

    private static bool UseTargetReference => GlobalConfig.Profile?.QualityOfLife?.WasdTargetReference == true;

    public static void OnSkillCastRequested(uint skillId, RefSkill record)
    {
        if (!Enabled || skillId == 0 || record == null)
            return;

        var castTime = Math.Max(0, record.Action_PreparingTime) + Math.Max(0, record.Action_CastingTime);
        var recoveryTime = Math.Max(0, record.Action_ActionDuration);

        lock (Sync)
        {
            if (castTime <= 0 && recoveryTime <= 0)
            {
                ClearState();
                return;
            }

            _queuedMove?.Dispose();
            _queuedMove = null;
            _clientUnlocked = false;
            _hasPendingWasd = false;
            _wasdHeld = false;

            var now = Kernel.TickCount;
            _castEndTick = now + castTime;
            _recoveryEndTick = _castEndTick + recoveryTime;
        }

        Log.Debug(
            $"Skill recovery abuse: window opened for [{record.Basic_Code}] (cast {castTime}ms, recovery {recoveryTime}ms)."
        );
    }

    public static bool TryQueueMove(Packet packet)
    {
        if (!Enabled || packet == null)
            return false;

        var cancelAction = false;
        var unlockClient = false;

        lock (Sync)
        {
            if (_recoveryEndTick == 0)
                return false;

            var now = Kernel.TickCount;
            if (now >= _recoveryEndTick)
            {
                ClearState();
                return false;
            }

            if (now < _castEndTick)
            {
                _queuedMove?.Dispose();
                _queuedMove = new Packet(packet);
                Log.Debug($"Skill recovery abuse: queued move for {_castEndTick - now}ms until recovery.");
                return true;
            }

            // Already in the recovery timeframe: unlock the client, cancel the remaining action
            // and let the move through.
            unlockClient = !_clientUnlocked;
            _clientUnlocked = true;
            ClearState();
            cancelAction = true;
        }

        if (unlockClient)
            SendActionEndToClient();

        if (cancelAction)
            SkillManager.CancelAction(0);

        Log.Debug("Skill recovery abuse: canceled recovery action and forwarded move.");
        return false;
    }

    public static void OnTick()
    {
        if (!Enabled)
            return;

        Packet move = null;
        var cancelAction = false;
        var unlockClient = false;

        lock (Sync)
        {
            if (_recoveryEndTick != 0)
            {
                var now = Kernel.TickCount;
                if (now < _castEndTick)
                {
                    if (ClientManager.IsForegroundWindow && TryReadWasd(out var dx, out var dy))
                    {
                        _hasPendingWasd = true;
                        _pendingWasdX = dx;
                        _pendingWasdY = dy;
                    }
                    return;
                }

                if (now < _recoveryEndTick && !_clientUnlocked)
                {
                    _clientUnlocked = true;
                    unlockClient = true;
                }

                move = _queuedMove;
                _queuedMove = null;
                cancelAction = move != null;

                if (now >= _recoveryEndTick)
                    ClearState();
            }
        }

        if (unlockClient)
            SendActionEndToClient();

        if (move != null)
        {
            if (cancelAction)
                SkillManager.CancelAction(0);

            PacketManager.SendPacket(move, PacketDestination.Server);
            Log.Debug("Skill recovery abuse: sent queued move during recovery timeframe.");
        }

        // WASD movement remains available whenever the abuse option is enabled.
        TrySendWasdMove();
    }

    public static void Reset()
    {
        lock (Sync)
        {
            ClearState();
            _targetUniqueId = 0;
        }
    }

    private static void TrySendWasdMove()
    {
        if (!ClientManager.IsForegroundWindow)
            return;

        float dx;
        float dy;
        lock (Sync)
        {
            if (TryReadWasd(out dx, out dy))
            {
                _hasPendingWasd = false;
                if (_wasdHeld && dx == _lastWasdX && dy == _lastWasdY)
                    return;
                _wasdHeld = true;
                _lastWasdX = dx;
                _lastWasdY = dy;
            }
            else if (_hasPendingWasd)
            {
                dx = _pendingWasdX;
                dy = _pendingWasdY;
                _hasPendingWasd = false;
                _wasdHeld = false;
            }
            else
            {
                _wasdHeld = false;
                return;
            }
        }

        SendSyntheticMove(dx, dy);
    }

    private static bool TryReadWasd(out float dx, out float dy)
    {
        var forward = IsKeyDown(VkW) || IsKeyDown(VkUp);
        var backward = IsKeyDown(VkS) || IsKeyDown(VkDown);
        var left = IsKeyDown(VkA) || IsKeyDown(VkLeft);
        var right = IsKeyDown(VkD) || IsKeyDown(VkRight);

        dx = 0f;
        dy = 0f;
        if (!forward && !backward && !left && !right)
            return false;

        // World axes: W = +Y, S = -Y, A = -X, D = +X.
        dx = (right ? 1f : 0f) - (left ? 1f : 0f);
        dy = (forward ? 1f : 0f) - (backward ? 1f : 0f);

        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length <= 0f)
            return false;

        // Normalize so two pressed keys give a 45-degree move at the full 5m distance.
        dx /= length;
        dy /= length;
        return true;
    }

    private static bool IsKeyDown(int virtualKey) => (NativeExtensions.GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    private static void SendSyntheticMove(float directionX, float directionY)
    {
        var player = Game.Player;
        if (player == null)
            return;

        var current = player.Position;

        if (
            UseTargetReference
            && TryGetTargetRelativeDirection(directionX, directionY, out var targetX, out var targetY)
        )
        {
            directionX = targetX;
            directionY = targetY;
        }

        var destinationX = current.X + directionX * SyntheticMoveDistance;
        var destinationY = current.Y + directionY * SyntheticMoveDistance;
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
            $"Skill recovery abuse: sent WASD move ({directionX:F2}, {directionY:F2}) -> ({destinationX:F1}, {destinationY:F1})."
        );
    }

    private static bool TryGetTargetRelativeDirection(
        float directionX,
        float directionY,
        out float relativeX,
        out float relativeY
    )
    {
        relativeX = directionX;
        relativeY = directionY;

        var player = Game.Player;
        if (player == null)
            return false;

        // Remember the selected target so the reference survives the death state clearing
        // Game.SelectedEntity, and is only dropped once the entity actually despawns.
        // Selecting ourselves (or any non-entity target) must keep plain world-axis WASD.
        var selected = Game.SelectedEntity;
        if (selected != null)
            _targetUniqueId = selected.UniqueId == player.UniqueId ? 0 : selected.UniqueId;

        if (_targetUniqueId == 0)
            return false;

        if (!SpawnManager.TryGetEntityIncludingMe(_targetUniqueId, out var target) || target == null)
        {
            Log.Debug($"Skill recovery abuse: target {_targetUniqueId} despawned, using world axes.");
            _targetUniqueId = 0;
            return false;
        }

        if (target.UniqueId == player.UniqueId)
        {
            _targetUniqueId = 0;
            return false;
        }

        if (!target.Movement.HasDestination && !target.Movement.HasAngle)
            return false;

        if (!target.Movement.TryGetDirection(out var forwardX, out var forwardY))
            return false;

        var length = MathF.Sqrt(forwardX * forwardX + forwardY * forwardY);
        if (length <= 0.0001f)
            return false;

        forwardX /= length;
        forwardY /= length;
        var rightX = forwardY;
        var rightY = -forwardX;

        relativeX = forwardX * directionY + rightX * directionX;
        relativeY = forwardY * directionY + rightY * directionX;
        return true;
    }

    private static void SendActionEndToClient()
    {
        var packet = new Packet(0xB074);
        packet.WriteByte(0x02);
        packet.WriteByte(0x00);
        PacketManager.SendPacket(packet, PacketDestination.Client);
        Log.Debug("Skill recovery abuse: injected action-end to client.");
    }

    private static void ClearState()
    {
        _queuedMove?.Dispose();
        _queuedMove = null;
        _castEndTick = 0;
        _recoveryEndTick = 0;
        _clientUnlocked = false;
        _hasPendingWasd = false;
        _wasdHeld = false;
        _pendingWasdX = 0f;
        _pendingWasdY = 0f;
        _lastWasdX = 0f;
        _lastWasdY = 0f;
    }
}
