using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal sealed class WorkerProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StreamWriter _input;
    private readonly StreamReader _output;
    private readonly SemaphoreSlim _requestLock = new(1, 1);
    private readonly Action _onClientUpdateRequired;
    private int _exitHandled;

    private WorkerProcess(Process process, string id, string profile, Action onClientUpdateRequired)
    {
        _process = process;
        Id = id;
        Profile = profile;
        _onClientUpdateRequired = onClientUpdateRequired;
        _input = process.StandardInput;
        _input.AutoFlush = true;
        _output = process.StandardOutput;
        process.EnableRaisingEvents = true;
        process.Exited += Process_Exited;
        if (process.HasExited)
            Process_Exited(process, EventArgs.Empty);
    }

    public string Id { get; }
    public string Profile { get; }
    public int ProcessId => _process.Id;
    public bool Running => !_process.HasExited;

    public static async Task<WorkerProcess> StartAsync(
        string id,
        CreateSessionRequest request,
        Action onClientUpdateRequired
    )
    {
        var executable = Path.Combine(AppContext.BaseDirectory, "OasisBot.exe");
        if (!File.Exists(executable))
            throw new FileNotFoundException(
                "The OasisBot worker executable was not found beside the manager.",
                executable
            );

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = false,
            CreateNoWindow = true,
        };

        startInfo.ArgumentList.Add("--worker");
        startInfo.ArgumentList.Add("-p");
        startInfo.ArgumentList.Add(request.Profile);

        if (!string.IsNullOrWhiteSpace(request.Account))
        {
            startInfo.ArgumentList.Add("-a");
            startInfo.ArgumentList.Add(request.Account);
        }

        if (!string.IsNullOrWhiteSpace(request.Character))
        {
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(request.Character);
        }

        var process = Process.Start(startInfo);
        if (process == null)
            throw new InvalidOperationException("The worker process could not be started.");

        var worker = new WorkerProcess(process, id, request.Profile, onClientUpdateRequired);
        try
        {
            var readyLine = await worker
                ._output.ReadLineAsync()
                .WaitAsync(TimeSpan.FromMinutes(2))
                .ConfigureAwait(false);
            if (readyLine == null)
                throw new InvalidOperationException(
                    $"Worker process {process.Id} exited before initialization completed."
                );

            var ready = JsonSerializer.Deserialize<WorkerResponse>(readyLine, ManagerProtocol.JsonOptions);
            if (ready == null || !ready.Success)
                throw new InvalidOperationException(ready?.Error ?? "The worker returned an invalid startup response.");

            return worker;
        }
        catch
        {
            await worker.TerminateAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task<WorkerResponse> SendAsync(string command)
    {
        return await SendAsync(new WorkerRequest { Command = command }).ConfigureAwait(false);
    }

    public Task<WorkerResponse> ExecutePythonAsync(string source, string[] args = null)
    {
        return SendAsync(
            new WorkerRequest
            {
                Command = "python",
                Script = source,
                Args = args ?? Array.Empty<string>(),
            }
        );
    }

    private async Task<WorkerResponse> SendAsync(WorkerRequest request)
    {
        await _requestLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_process.HasExited)
                throw new InvalidOperationException($"Worker process {_process.Id} has exited.");

            request.Id = Guid.NewGuid().ToString("N");

            await _input
                .WriteLineAsync(JsonSerializer.Serialize(request, ManagerProtocol.JsonOptions))
                .ConfigureAwait(false);

            var line = await _output.ReadLineAsync().ConfigureAwait(false);
            if (line == null)
                throw new InvalidOperationException($"Worker process {_process.Id} closed its response channel.");

            var response = JsonSerializer.Deserialize<WorkerResponse>(line, ManagerProtocol.JsonOptions);
            if (response == null || response.Id != request.Id)
                throw new InvalidOperationException("The worker returned a mismatched or invalid response.");

            return response;
        }
        finally
        {
            _requestLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            try
            {
                await SendAsync("shutdown").WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
            catch (Exception exception)
                when (exception is IOException
                    || exception is InvalidOperationException
                    || exception is TimeoutException
                )
            {
                ManagerLog.Error($"Worker {Id} did not shut down cleanly: {exception.Message}");
            }

            await TerminateAsync().ConfigureAwait(false);
        }

        _process.Dispose();
        _requestLock.Dispose();
    }

    private async Task TerminateAsync()
    {
        if (_process.HasExited)
        {
            await _process.WaitForExitAsync().ConfigureAwait(false);
            return;
        }

        try
        {
            await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync().ConfigureAwait(false);
            }
        }
    }

    private void Process_Exited(object sender, EventArgs eventArgs)
    {
        if (Interlocked.Exchange(ref _exitHandled, 1) != 0)
            return;

        if (_process.ExitCode == ManagerProtocol.ClientUpdateExitCode)
            _onClientUpdateRequired();
    }
}
