using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Components.Command;
using RSBot.Core.Plugins;

namespace RSBot.Chat
{
    public class ChatPlugin : IPlugin, IWorkerCommandHandler
    {
        public string InternalName => "RSBot.Chat";
        public static ChatPlugin Instance { get; private set; }
        public ChatManager Manager { get; private set; }

        public void Initialize()
        {
            Instance = this;
            Manager = new ChatManager();

            CLIManager.Register(new ChatCLICommand());
        }

        public void OnLoadCharacter() { }

        public bool CanHandleWorkerCommand(string command) => Manager?.CanHandleWorkerCommand(command) == true;

        public Task<WorkerCommandResult> HandleWorkerCommandAsync(string command, CancellationToken cancellationToken)
        {
            return Manager != null
                ? Manager.HandleWorkerCommandAsync(command, cancellationToken)
                : Task.FromResult(
                    new WorkerCommandResult { Success = false, Error = "Chat manager is not initialized." }
                );
        }
    }
}
