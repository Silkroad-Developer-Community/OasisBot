using System;
using OasisBot.Leveling.Components;
using RSBot.Core.Event;

namespace OasisBot.Leveling
{
    public sealed class LevelingManager
    {
        private readonly StatPointAllocator _statPointAllocator = new();
        private readonly MasteryTrainer _masteryTrainer = new();

        public LevelingManager()
        {
            EventManager.SubscribeEvent("OnLevelUp", new Action<byte>(OnLevelUp));
            EventManager.SubscribeEvent("OnExpSpUpdate", OnExpSpUpdate);
            EventManager.SubscribeEvent("OnLoadCharacter", OnRefreshRequested);
            EventManager.SubscribeEvent("OnLoadCharacterStats", OnRefreshRequested);
            EventManager.SubscribeEvent("OnSavePlayerConfig", OnRefreshRequested);
            EventManager.SubscribeEvent("OnStartBot", OnRefreshRequested);
            EventManager.SubscribeEvent("OnStopBot", OnRefreshRequested);
        }

        private void OnLevelUp(byte oldLevel)
        {
            _statPointAllocator.RequestAllocation();
        }

        private void OnExpSpUpdate()
        {
            _masteryTrainer.RequestUpdate();
        }

        private void OnRefreshRequested()
        {
            _statPointAllocator.RequestAllocation();
            _masteryTrainer.RequestUpdate();
        }
    }
}
