using zombie_hra.items;

public abstract class EquipmentItem : Item
{
    public int Durability { get; set; }
    public int MaxDurability { get; set; }
    public bool IsBroken => Durability <= 0;

    // Vybavení posílá parametry nahoru do Item
    public EquipmentItem(string name, ItemCategory category, int tradeValue, int maxDurability)
        : base(name, category, tradeValue, weight: 1.0, itemKey: null)
    {
        MaxDurability = maxDurability;
        Durability = maxDurability;
    }

    public void Degrade(int amount)
    {
        Durability = Math.Max(0, Durability - amount);
    }
}