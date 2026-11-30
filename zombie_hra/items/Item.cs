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

