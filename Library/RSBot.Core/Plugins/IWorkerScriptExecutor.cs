using System.Threading.Tasks;

namespace RSBot.Core.Plugins;

public interface IWorkerScriptExecutor
{
    Task<string> ExecuteScriptAsync(string source, string[] args);
}
