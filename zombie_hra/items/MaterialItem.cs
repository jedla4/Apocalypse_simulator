using zombie_hra.items;

public class MaterialItem : Item
{
    public MaterialItem(string name, string itemKey, double weight, int value = 10)
        : base(name, ItemCategory.Material, value, weight, itemKey)
    {
    }
}
