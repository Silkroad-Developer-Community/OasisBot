using System.Collections.Generic;

namespace RSBot.Core.PlayerConfigProfile
{
    public class TownConfig
    {
        public bool Enabled { get; set; } = true;
        public bool RepairGear { get; set; } = true;

        public bool SellPetItems { get; set; } = true;
        public bool StorePetItems { get; set; } = true;
        public bool RetrieveHpPotions { get; set; }
        public bool RetrieveMpPotions { get; set; }
        public bool RetrieveGrains { get; set; }
        public bool RetrieveArrows { get; set; }
        public bool RetrieveBolts { get; set; }
        public List<string> SellList { get; set; } = new();
        public List<string> StoreList { get; set; } = new();
        public List<ShoppingPickupEntry> PickupList { get; set; } = new();

        public List<ShoppingGroupEntry> AccessoryGroup { get; set; } = new();
        public List<ShoppingGroupEntry> OtherGroup { get; set; } = new();
        public List<ShoppingGroupEntry> PotionGroup { get; set; } = new();
        public List<ShoppingGroupEntry> ProtectorGroup { get; set; } = new();
        public List<ShoppingGroupEntry> StableGroup { get; set; } = new();
        public List<ShoppingGroupEntry> WeaponGroup { get; set; } = new();
    }

    public class ShoppingGroupEntry
    {
        public string CodeName { get; set; } = string.Empty;
        public int Amount { get; set; }
    }

    public class ShoppingPickupEntry
    {
        public string CodeName { get; set; } = string.Empty;
        public bool PickOnlyChar { get; set; }
    }
}
