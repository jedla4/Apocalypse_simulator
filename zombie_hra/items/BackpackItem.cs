namespace zombie_hra.items
{
    public class BackpackItem : EquipmentItem
    {
        public double CarryCapacityBonus { get; set; }

        public BackpackItem(string name, int tradeValue, double carryCapacityBonus, int maxDurability, double weight = 1.0, string? itemKey = null)
            : base(name, ItemCategory.Utility, tradeValue, maxDurability)
        {
            CarryCapacityBonus = carryCapacityBonus;
            Weight = weight;
            if (!string.IsNullOrWhiteSpace(itemKey))
                ItemKey = itemKey;
        }
    }
}
