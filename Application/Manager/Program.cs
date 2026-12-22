using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace RSBot.Manager;

internal static class Program
{
    private const string BackgroundEnvironmentVariable = "OASISBOT_MANAGER_BACKGROUND";
    private const string MutexName = @"Local\OasisBot-Manager";

    private static int Main(string[] args)
    {
        try
        {
            ManagerLog.Initialize();

            if (args.Length != 0)
            {
                ManagerLog.Error($"OasisBot-Manager accepts no arguments. Send requests to {ManagerHost.BaseAddress}");
                Console.Error.WriteLine(
                    $"OasisBot-Manager accepts no arguments. Send requests to {ManagerHost.BaseAddress}"
                );
                return 2;
            }

            if (
                Environment.GetEnvironmentVariable(BackgroundEnvironmentVariable) != "1"
                && GetConsoleWindow() != IntPtr.Zero
            )
            {
                StartBackgroundManager();
                return 0;
            }

            using var managerMutex = new Mutex(true, MutexName, out var createdNew);
            if (!createdNew)
            {
                ManagerLog.Info("An OasisBot Manager instance is already running.");
                return 0;
            }

            ManagerLog.Info($"Manager API listening at {ManagerHost.BaseAddress}");
            ManagerHost.RunAsync().GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception exception)
        {
            try
            {
                ManagerLog.Error(exception.ToString());
            }
            catch (Exception logException)
            {
                Console.Error.WriteLine($"{exception}{Environment.NewLine}Logging failed: {logException}");
            }

            return 1;
        }
    }

    private static void StartBackgroundManager()
    {
        var executable = Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrWhiteSpace(executable))
            throw new InvalidOperationException("Could not locate the manager executable.");

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        startInfo.Environment[BackgroundEnvironmentVariable] = "1";

        ManagerLog.Info("Starting detached manager process.");
        using var manager = Process.Start(startInfo);
        if (manager == null)
            throw new InvalidOperationException("Could not start the background manager process.");
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();
}
