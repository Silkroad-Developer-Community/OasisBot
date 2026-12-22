using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.Plugins;

/// <summary>
/// Optional extension implemented by a worker plugin to handle custom worker commands.
/// Receives the full command string (for example "my-plugin:get-state arg1 arg2").
/// </summary>
public interface IWorkerCommandHandler
{
    bool CanHandleWorkerCommand(string command);

    Task<WorkerCommandResult> HandleWorkerCommandAsync(string command, CancellationToken cancellationToken);
}

public sealed class WorkerCommandResult
{
    public bool Success { get; set; } = true;
    public string Error { get; set; }
    public string Output { get; set; }
    public object Data { get; set; }
}
