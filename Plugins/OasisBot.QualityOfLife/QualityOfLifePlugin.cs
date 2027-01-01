using RSBot.Core.Event;
using RSBot.Core.Plugins;

namespace OasisBot.QualityOfLife;

public class QualityOfLifePlugin : IPlugin
{
    public string InternalName => "OasisBot.QualityOfLife";
    public static QualityOfLifePlugin Instance { get; private set; }
    public QualityOfLifeManager Manager { get; private set; }

    public void Initialize()
    {
        Instance = this;
        Manager = new QualityOfLifeManager();
        QualityOfLifeManager.Initialize();
        EventManager.SubscribeEvent("OnTick", QualityOfLifeManager.OnTick);
    }

    public void OnLoadCharacter()
    {
        SkillRecoveryAbuse.Reset();
        ShieldEquipAbuse.Reset();
    }
}
