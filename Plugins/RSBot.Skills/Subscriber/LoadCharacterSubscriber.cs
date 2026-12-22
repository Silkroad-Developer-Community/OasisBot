using RSBot.Core.Event;

namespace RSBot.Skills.Subscriber;

internal static class LoadCharacterSubscriber
{
    public static void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnLoadCharacter", LoadSkillSettings);
        EventManager.SubscribeEvent("OnSavePlayerConfig", LoadSkillSettings);
    }

    private static void LoadSkillSettings()
    {
        SkillsManager.ReloadFromConfig();
    }
}
