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

        if (!Kernel.Bot.Running || !Game.Ready || Game.Player == null)
            return;

        if (!GlobalConfig.Profile.QualityOfLife.WeaponSwitching)
            return;

        if (Game.Player.InAction || Game.Player.HasActiveVehicle)
            return;

        if (Game.SelectedEntity != null)
            return;

        if (ScriptManager.Running || PickupManager.RunningPlayerPickup)
            return;

        if (!string.Equals(Kernel.Bot.Botbase?.Name, "RSBot.Training", StringComparison.OrdinalIgnoreCase))
            return;

        if (!PlayerConfig.Profile.Skills.UseSkillsInOrder)
            return;

        SkillManager.PrepareNextAttackWeapon();
    }
}
