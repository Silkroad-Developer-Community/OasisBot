using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace RSBot.Manager;

internal static class ManagerControlEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/settings/custom-css", _ =>
            ManagerApiResponses.Json(HttpStatusCode.OK, new { css = ManagerProfileStore.GetCustomCss() })
        );

        router.MapPut("/v1/settings/custom-css", context =>
        {
            var request = context.ReadJson<CustomCssRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Custom CSS details are required.");

            var css = ManagerProfileStore.SaveCustomCss(request.Css);
            ManagerLog.Info("Updated custom CSS in Profiles.json.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, new { css });
        });

        router.MapGet("/v1/settings/streamer-mode", _ =>
            ManagerApiResponses.Json(
                HttpStatusCode.OK,
                new
                {
                    enabled = ManagerProfileStore.GetStreamerMode(),
                    accountIds = ManagerProfileStore.GetStreamerAccountIds(),
                }
            )
        );

        router.MapPut("/v1/settings/streamer-mode", context =>
        {
            var request = context.ReadJson<StreamerModeRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Streamer mode details are required.");
            var enabled = ManagerProfileStore.SaveStreamerMode(request.Enabled);
            ManagerLog.Info($"Streamer mode {(enabled ? "enabled" : "disabled")}.");
            return ManagerApiResponses.Json(
                HttpStatusCode.OK,
                new { enabled, accountIds = ManagerProfileStore.GetStreamerAccountIds() }
            );
        });

        router.MapPost("/v1/shutdown", context =>
        {
            ManagerLog.Info("Manager shutdown requested.");
            var response = ManagerApiResponses.Json(HttpStatusCode.OK, new { stopping = true });
            response.AfterWrite = context.Services.RequestShutdown;
            return response;
        });

        router.MapPost("/v1/restart", context =>
        {
            ManagerLog.Info("Manager restart requested.");
            var response = ManagerApiResponses.Json(HttpStatusCode.OK, new { restarting = true });
            response.AfterWrite = () =>
            {
                ScheduleRestart();
                context.Services.RequestShutdown();
            };
            return response;
        });

        router.MapPost("/v1/cache/delete-and-restart", async context =>
        {
            await context.Services.DisposeAsync().ConfigureAwait(false);
            DeleteAllCaches();
            ManagerLog.Info("Deleted all manager and worker caches; restarting manager.");

            var response = ManagerApiResponses.Json(HttpStatusCode.OK, new { restarting = true });
            response.AfterWrite = () =>
            {
                ScheduleRestart();
                context.Services.RequestShutdown();
            };
            return response;
        });
    }

    private static void DeleteAllCaches()
    {
        SqliteConnection.ClearAllPools();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        DeleteDirectory(Path.Combine(AppContext.BaseDirectory, "Data", "Cache"));
        DeleteDirectory(Path.Combine(AppContext.BaseDirectory, "Data", "References"));
    }

    private static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
            return;

        Exception lastError = null;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Directory.Delete(path, true);
                return;
            }
            catch (Exception exception)
            {
                lastError = exception;
                Thread.Sleep(150);
            }
        }

        throw new IOException($"Could not delete cache directory '{path}': {lastError?.Message}", lastError);
    }

    private static void ScheduleRestart()
    {
        try
        {
            var executable = Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(executable))
                throw new InvalidOperationException("Could not locate the manager executable.");

            var escapedExecutable = executable.Replace("'", "''");
            var escapedDirectory = AppContext.BaseDirectory.Replace("'", "''");
            var script =
                $"Wait-Process -Id {Environment.ProcessId} -Timeout 60 -ErrorAction SilentlyContinue; "
                + $"Start-Process -FilePath '{escapedExecutable}' -WorkingDirectory '{escapedDirectory}'";
            var startInfo = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{script}\"",
            };
            Process.Start(startInfo);
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not schedule manager restart: {exception}");
        }
    }
}
