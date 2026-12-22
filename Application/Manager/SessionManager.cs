using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal sealed class SessionManager : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, WorkerProcess> _workers = new();
    private readonly System.Threading.SemaphoreSlim _createGate = new(1, 1);
    private readonly Action _onClientUpdateRequired;

    public SessionManager(Action onClientUpdateRequired)
    {
        _onClientUpdateRequired = onClientUpdateRequired;
    }

    public SessionResponse[] List()
    {
        return _workers
            .Values.Select(worker => new SessionResponse
            {
                Id = worker.Id,
                Profile = worker.Profile,
                ProcessId = worker.ProcessId,
                Running = worker.Running,
            })
            .OrderBy(session => session.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<SessionResponse[]> ListWithStateAsync()
    {
        var sessions = List();
        await Task.WhenAll(
                sessions.Select(async session =>
                {
                    if (!session.Running)
                        return;

                    try
                    {
                        var workerResponse = await SendAsync(session.Id, "session-state").ConfigureAwait(false);
                        if (!workerResponse.Success || !workerResponse.Data.HasValue)
                            return;

                        var state = workerResponse.Data.Value.Deserialize<WorkerRuntimeState>(
                            ManagerProtocol.JsonOptions
                        );
                        if (state == null)
                            return;

                        session.ClientRunning = state.ClientRunning;
                        session.Clientless = state.Clientless;
                        session.GameReady = state.GameReady;
                        session.PlayerConnected = state.PlayerConnected;
                        session.BotRunning = state.BotRunning;
                    }
                    catch
                    {
                        // Keep the session visible if its runtime state cannot be queried.
                    }
                })
            )
            .ConfigureAwait(false);
        return sessions;
    }

    public bool HasRunningProfile(string profile)
    {
        return _workers.Values.Any(worker =>
            worker.Running && worker.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase)
        );
    }

    public void RequestShutdown()
    {
        _onClientUpdateRequired();
    }

    public async Task<SessionResponse> CreateAsync(CreateSessionRequest request)
    {
        await _createGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var existing = _workers.Values.FirstOrDefault(worker =>
                worker.Running && worker.Profile.Equals(request.Profile, StringComparison.OrdinalIgnoreCase)
            );
            if (existing != null)
            {
                return new SessionResponse
                {
                    Id = existing.Id,
                    Profile = existing.Profile,
                    ProcessId = existing.ProcessId,
                    Running = existing.Running,
                };
            }

            var id = Guid.NewGuid().ToString("N");
            var worker = await WorkerProcess.StartAsync(id, request, _onClientUpdateRequired).ConfigureAwait(false);
            if (!_workers.TryAdd(id, worker))
            {
                await worker.DisposeAsync().ConfigureAwait(false);
                throw new InvalidOperationException("Could not register the worker session.");
            }

            return new SessionResponse
            {
                Id = id,
                Profile = worker.Profile,
                ProcessId = worker.ProcessId,
                Running = worker.Running,
            };
        }
        finally
        {
            _createGate.Release();
        }
    }

    public Task<WorkerResponse> SendAsync(string id, string command)
    {
        if (!_workers.TryGetValue(id, out var worker))
            throw new KeyNotFoundException($"Session '{id}' was not found.");

        return worker.SendAsync(command);
    }

    public async Task<PythonExecutionResponse> ExecutePythonAsync(string target, string source, string[] args = null)
    {
        if (string.IsNullOrWhiteSpace(source))
            throw new ArgumentException("Python source cannot be empty.", nameof(source));
        if (string.IsNullOrWhiteSpace(target))
            throw new ArgumentException("A session target is required.", nameof(target));

        args ??= Array.Empty<string>();
        var workers = ResolveTargets(target);
        var results = await Task.WhenAll(
                workers.Select(async worker =>
                {
                    try
                    {
                        var response = await worker.ExecutePythonAsync(source, args).ConfigureAwait(false);
                        return new PythonSessionResult
                        {
                            SessionId = worker.Id,
                            Success = response.Success,
                            Output = response.Output,
                            Error = response.Error,
                        };
                    }
                    catch (Exception exception)
                    {
                        return new PythonSessionResult
                        {
                            SessionId = worker.Id,
                            Success = false,
                            Error = exception.Message,
                        };
                    }
                })
            )
            .ConfigureAwait(false);

        return new PythonExecutionResponse { Success = results.All(result => result.Success), Results = results };
    }

    public async Task<bool> RemoveAsync(string id)
    {
        if (!_workers.TryRemove(id, out var worker))
            return false;

        await worker.DisposeAsync().ConfigureAwait(false);
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var worker in _workers.Values)
        {
            try
            {
                await worker.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                ManagerLog.Error($"Could not stop worker {worker.Id}: {exception}");
            }
        }

        _workers.Clear();
    }

    private WorkerProcess[] ResolveTargets(string target)
    {
        if (target.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var activeWorkers = _workers.Values.Where(worker => worker.Running).ToArray();
            if (activeWorkers.Length == 0)
                throw new InvalidOperationException("There are no running worker sessions.");

            return activeWorkers;
        }

        var ids = target.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (ids.Length == 0)
            throw new ArgumentException("Specify a session ID, comma-separated session IDs, or 'all'.", nameof(target));

        var selected = new List<WorkerProcess>(ids.Length);
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            if (!_workers.TryGetValue(id, out var worker) || !worker.Running)
                throw new KeyNotFoundException($"Running session '{id}' was not found.");

            selected.Add(worker);
        }

        return selected.ToArray();
    }
}
