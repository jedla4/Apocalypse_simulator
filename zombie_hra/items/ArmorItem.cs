using zombie_hra.items;

public class ArmorItem : EquipmentItem
{
    public int DefenseBonus { get; set; }

    public ArmorItem(string name, int tradeValue, int defenseBonus, int maxDurability)
        : base(name, ItemCategory.Armor, tradeValue, maxDurability)
    {
        DefenseBonus = defenseBonus;
    }
}



