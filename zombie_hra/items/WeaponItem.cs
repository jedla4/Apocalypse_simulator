using zombie_hra.items;

public class WeaponItem : EquipmentItem
{
    public int DamageBonus { get; set; }

    public WeaponItem(string name, int tradeValue, int damageBonus, int maxDurability)
        : base(name, ItemCategory.Weapon, tradeValue, maxDurability)
    {
        DamageBonus = damageBonus;
    }
}
