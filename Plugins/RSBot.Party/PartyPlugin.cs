using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Plugins;
using RSBot.Party.Subscribers;

namespace RSBot.Party
{
    public class PartyPlugin : IPlugin, IWorkerCommandHandler
    {
        public string InternalName => "RSBot.Party";
        public static PartyPlugin Instance { get; private set; }
        public PartyManager Manager { get; private set; }

        public void Initialize()
        {
            PartySubscriber.SubscribeEvents();
            Instance = this;
            Manager = new PartyManager();
        }

        public void OnLoadCharacter() { }

        public bool CanHandleWorkerCommand(string command) => PartyWorkerBridge.CanHandle(command);

        public Task<WorkerCommandResult> HandleWorkerCommandAsync(
            string command,
            CancellationToken cancellationToken
        ) => PartyWorkerBridge.HandleAsync(command, cancellationToken);
    }
}
