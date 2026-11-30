using zombie_hra.items;

public class MedicalItem : Item
{
    public int HealingValue { get; set; } // Jak moc zdraví doplní

    public MedicalItem(string name, int tradeValue, int healing)
        : base(name, ItemCategory.Medical, tradeValue, weight: 1.0, itemKey: null)
    {
        HealingValue = healing;
    }
}

