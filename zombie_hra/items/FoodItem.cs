using zombie_hra.items;
// 2. TVOJE OPRAVENÉ TŘÍDY (Nyní base(...) funguje bez chyb)
public class FoodItem : Item
{
    public int NutritionValue { get; set; } // Jak moc zasytí
    public int ExpirationTime { get; set; } // Kolik ticků zbývá, než se zkazí (>= 9000 = trvanlivé)

    public bool IsNonPerishable => ExpirationTime >= 9000;
    public bool IsSpoiled => !IsNonPerishable && ExpirationTime <= 0;

    public FoodItem(string name, int tradeValue, int nutrition, int expirationTicks)
        : base(name, ItemCategory.Food, tradeValue, weight: 1.0, itemKey: null)
    {
        NutritionValue = nutrition;
        ExpirationTime = expirationTicks;
    }

    public void TickSpoilage(int amount = 1)
    {
        if (IsNonPerishable || ExpirationTime <= 0) return;
        ExpirationTime = Math.Max(0, ExpirationTime - amount);
    }
}