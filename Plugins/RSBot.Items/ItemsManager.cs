using RSBot.Core.Components;

namespace RSBot.Items
{
    public class ItemsManager
    {
        public static void RefreshFilters()
        {
            ShoppingManager.RefreshFromConfig();
            PickupManager.LoadFilter();
        }
    }
}
