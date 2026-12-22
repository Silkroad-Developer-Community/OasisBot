using System.IO;
using OasisBot.Python.Runtime;
using RSBot.Core;
using RSBot.Core.Components;

namespace OasisBot.Python.API.Core
{
    public class ConfigAPI : IPythonPlugin
    {
        /// <summary>
        /// Unique module name of the plugin.
        /// </summary>
        public string ModuleName => "config";

        public void Init(PythonContext context) { }

        public string get_config_dir() => Path.Combine(Kernel.BasePath, "User");

        public string get_config_path()
        {
            var player = Game.Player;
            return player == null
                ? ProfileManager.GetProfileDirectory(ProfileManager.SelectedProfile)
                : PlayerConfig.GetConfigPath(player.Name);
        }

        public string get_log_dir() => UserLogPaths.GetRoot();

        public string get_log_path()
        {
            var player = Game.Player;
            return player == null
                ? UserLogPaths.GetAccountDirectory(ProfileManager.SelectedProfile)
                : UserLogPaths.GetAccountDirectory(ProfileManager.SelectedProfile, player.Name);
        }

        public string get_python_dir() => PythonPaths.PythonRoot;

        public string get_plugin_dir() => PythonPaths.PluginsRoot;
    }
}
