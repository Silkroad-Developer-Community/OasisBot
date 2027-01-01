using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Extensions;
using RSBot.Core.Network;
using RSBot.Core.PlayerConfigProfile;

namespace OasisBot.QualityOfLife;

/// <summary>
///     Swallows the configured client-level key while the game is focused and emulates the
///     GM console toggle by sending a Shift-held WM_CHAR '~' directly to the client window.
/// </summary>
internal static class ConsoleKeyEmulation
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_CHAR = 0x0102;
    private const uint LLKHF_INJECTED = 0x10;
    private const byte VK_LSHIFT = 0xA0;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    private static readonly LowLevelKeyboardProc HookCallback = KeyboardHookCallback;
    private static IntPtr _hookId = IntPtr.Zero;
    private static bool _started;
    private static uint _emulatedKeyCode;
    private static readonly HashSet<uint> _pressedBindKeys = new();

    public static void Initialize()
    {
        if (_started || !OperatingSystem.IsWindows())
            return;

        _started = true;
        var thread = new Thread(HookThread) { IsBackground = true, Name = "OasisBot.ConsoleKeyEmulation" };
        thread.Start();
    }

    private static void HookThread()
    {
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, HookCallback, GetModuleHandle(null), 0);
        if (_hookId == IntPtr.Zero)
            return;

        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }

        UnhookWindowsHookEx(_hookId);
        _hookId = IntPtr.Zero;
    }

    private static IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            if ((info.Flags & LLKHF_INJECTED) == 0)
            {
                var message = wParam.ToInt32();
                var isDown = message == WM_KEYDOWN || message == WM_SYSKEYDOWN;
                var isUp = message == WM_KEYUP || message == WM_SYSKEYUP;

                if (isUp && info.VkCode == _emulatedKeyCode)
                    _emulatedKeyCode = 0;

                if (ClientManager.IsForegroundWindow)
                {
                    var client = ProfileManager.FindClientForProfile(ProfileManager.SelectedProfile);
                    if (client != null)
                    {
                        if (client.ConsoleKeyEmulation)
                        {
                            var keyCode = client.ConsoleKeyCode == 0 ? 123u : client.ConsoleKeyCode;
                            if (info.VkCode == keyCode && (isDown || isUp))
                            {
                                if (isDown && _emulatedKeyCode != keyCode)
                                {
                                    _emulatedKeyCode = keyCode;
                                    EmulateConsoleKey();
                                }
                                return (IntPtr)1;
                            }
                        }

                        var bindAction = ResolveBindAction(client, info.VkCode);
                        if (bindAction != null && (isDown || isUp))
                        {
                            if (isDown)
                            {
                                if (_pressedBindKeys.Add(info.VkCode))
                                    Task.Run(() => ExecuteBindAction(bindAction));
                            }
                            else
                            {
                                _pressedBindKeys.Remove(info.VkCode);
                            }
                            return (IntPtr)1;
                        }
                    }
                }
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }


    private static string ResolveBindAction(ProfileManager.ClientEntry client, uint vkCode)
    {
        if (vkCode == 0)
            return null;
        if (client.SelectCharacterKeyCode != 0 && vkCode == client.SelectCharacterKeyCode)
            return "select-character";
        if (client.StartBotCurrentAreaKeyCode != 0 && vkCode == client.StartBotCurrentAreaKeyCode)
            return "start-bot-current-area";
        if (client.StartBotKeyCode != 0 && vkCode == client.StartBotKeyCode)
            return "start-bot";
        if (client.StopBotKeyCode != 0 && vkCode == client.StopBotKeyCode)
            return "stop-bot";
        return null;
    }

    private static void ExecuteBindAction(string action)
    {
        try
        {
            switch (action)
            {
                case "select-character":
                    SelectCharacter();
                    break;

                case "stop-bot":
                    if (Kernel.Bot == null || !Kernel.Bot.Running)
                        return;
                    Kernel.Bot.Stop();
                    Log.Notify("[Bind] Stopped bot.");
                    break;

                case "start-bot":
                    if (Kernel.Bot == null || Kernel.Bot.Running || !Game.Ready || Game.Player == null)
                        return;
                    Kernel.Bot.Start();
                    Log.Notify("[Bind] Started bot.");
                    break;

                case "start-bot-current-area":
                    StartBotInCurrentArea();
                    break;
            }
        }
        catch (Exception exception)
        {
            Log.Error($"Bind action '{action}' failed: {exception.Message}");
        }
    }

    private static void SelectCharacter()
    {
        if (!Game.Ready || Game.Player == null)
            return;

        var playerId = Game.Player.UniqueId;
        if (playerId == 0)
            return;

        var packet = new Packet(0xB045);
        packet.WriteByte(1);
        packet.WriteUInt(playerId);
        PacketManager.SendPacket(packet, PacketDestination.Client);
        Log.Debug($"[Bind] Selected character {playerId} in client.");
    }

    private static void StartBotInCurrentArea()
    {
        if (Kernel.Bot == null || !Game.Ready || Game.Player == null)
            return;

        var position = Game.Player.Position;
        var areas = PlayerConfig.Profile.Training.Areas;
        var currentArea = areas.Find(area => area.IsActive);
        if (currentArea == null)
        {
            currentArea = new TrainingAreaConfig
            {
                Name = "Custom Area",
                Radius = 50,
                IsActive = true,
            };
            areas.Add(currentArea);
        }

        currentArea.Region = position.Region.Id;
        currentArea.X = position.XOffset;
        currentArea.Y = position.YOffset;
        currentArea.Z = position.ZOffset;
        currentArea.IsActive = true;

        PlayerConfig.Save();
        EventManager.FireEvent("OnSetTrainingArea");
        Log.Notify(
            $"[Bind] Set training area to current position ({position.Region.Id}) and started bot."
        );
        if (!Kernel.Bot.Running)
            Kernel.Bot.Start();
    }

    private static void EmulateConsoleKey()
    {
        var hwnd = NativeExtensions.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return;

        var shiftScan = (byte)MapVirtualKey(VK_LSHIFT, 0);
        keybd_event(VK_LSHIFT, shiftScan, 0, UIntPtr.Zero);
        Thread.Sleep(20);
        NativeExtensions.PostMessage(hwnd, WM_CHAR, (IntPtr)'~', IntPtr.Zero);
        Thread.Sleep(20);
        keybd_event(VK_LSHIFT, shiftScan, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr Hwnd;
        public uint Message;
        public UIntPtr WParam;
        public UIntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
}
