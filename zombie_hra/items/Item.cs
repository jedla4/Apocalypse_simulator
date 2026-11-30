using zombie_hra.items;

namespace zombie_hra.items
{
    // 1. ZÁKLADNÍ TŘÍDA (Opravená o konstruktor a TradeValue)
    public class Item
    {
        public string Name { get; set; }
        public string ItemKey { get; set; }
        public ItemCategory Category { get; set; }
        public int Value { get; set; }
        public double Weight { get; set; }

        public Item(string name, ItemCategory category, int value, double weight = 1.0, string? itemKey = null)
        {
            Name = name;
            Category = category;
            Value = value;
            Weight = weight;
            // Fallback: když ItemKey nezadáš, vytvoří se automaticky z názvu
            ItemKey = itemKey ?? name.ToLowerInvariant().Replace(" ", "_");
        }
    }


}

// 2. TVOJE OPRAVENÉ TŘÍDY (Nyní base(...) funguje bez chyb)
public class FoodItem : Item
    {
    public int NutritionValue { get; set; } // Jak moc zasytí
    public int ExpirationTime { get; set; } // Kolik ticků zbývá, než se zkazí

    public FoodItem(string name, int tradeValue, int nutrition, int expirationTicks)
        : base(name, ItemCategory.Food, tradeValue, weight: 1.0, itemKey: null)
    {
        NutritionValue = nutrition;
        ExpirationTime = expirationTicks;
    }
}

public class MedicalItem : Item
{
    public int HealingValue { get; set; } // Jak moc zdraví doplní

    public MedicalItem(string name, int tradeValue, int healing)
        : base(name, ItemCategory.Medical, tradeValue, weight: 1.0, itemKey: null)
    {
        HealingValue = healing;
    }
}

