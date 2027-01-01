using System;
using System.Threading;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Extensions;

namespace OasisBot.QualityOfLife;

public class QualityOfLifeManager
{
    private const string FrostSecurityUpdateWindowClass = "frostsecurity_update_window";
    private static Timer _frostSecurityWindowTimer;

    public static void Initialize()
    {
        TeleportMovementContinuation.Initialize();
        ShieldEquipAbuse.Initialize();
        ConsoleKeyEmulation.Initialize();

        if (Game.ClientType != GameClientType.RuSro)
            return;

        _frostSecurityWindowTimer = new Timer(
            _ => HideFrostSecurityUpdateWindow(),
            null,
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(250)
        );
    }

    private static void HideFrostSecurityUpdateWindow()
    {
        if (Game.ClientType != GameClientType.RuSro)
            return;

        if (!GlobalConfig.Profile.QualityOfLife.HideFrostSecurityUpdateWindow)
            return;

        var handle = NativeExtensions.FindWindow(FrostSecurityUpdateWindowClass, null);
        if (handle == IntPtr.Zero || !NativeExtensions.IsWindowVisible(handle))
            return;

        NativeExtensions.ShowWindow(handle, NativeExtensions.SW_HIDE);
        Log.Debug("Hid FrostSecurity update window.");
    }

    public static void OnTick()
    {
        SkillRecoveryAbuse.OnTick();
        ShieldEquipAbuse.OnTick();
        // Weapon switching is performed on demand by SkillManager when a skill is actually cast;
        // proactive swapping here fought with buff casting and caused item-operation spam.
    }
}
