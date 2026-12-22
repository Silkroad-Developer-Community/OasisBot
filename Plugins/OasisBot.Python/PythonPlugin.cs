using System.Threading.Tasks;
using RSBot.Core.Plugins;

namespace OasisBot.Python
{
    public class PythonPlugin : IPlugin, IWorkerScriptExecutor
    {
        public string InternalName => "OasisBot.Python";
        public static PythonPlugin Instance { get; private set; }
        public PythonManager Manager { get; private set; }

        public void Initialize()
        {
            Instance = this;
            Manager = new PythonManager();
            Manager.Initialize();
        }

        public void OnLoadCharacter() { }

        public Task<string> ExecuteScriptAsync(string source, string[] args)
        {
            if (Manager == null)
                throw new System.InvalidOperationException("The Python plugin is not initialized.");

            return Manager.ExecuteScriptAsync(source, args);
        }
    }
}
