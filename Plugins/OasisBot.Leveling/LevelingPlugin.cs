using RSBot.Core.Plugins;

namespace OasisBot.Leveling
{
    public class LevelingPlugin : IPlugin
    {
        public string InternalName => "OasisBot.Leveling";
        public static LevelingPlugin Instance { get; private set; }
        public LevelingManager Manager { get; private set; }

        public void Initialize()
        {
            Instance = this;
            Manager = new LevelingManager();
        }

        public void OnLoadCharacter() { }
    }
}
