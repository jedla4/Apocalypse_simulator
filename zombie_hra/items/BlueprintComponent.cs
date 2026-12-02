using System.Text.Json.Serialization;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(StatModifierComponent), "StatModifier")]
[JsonDerivedType(typeof(PowerGridComponent), "PowerGrid")]
[JsonDerivedType(typeof(ProducerComponent), "Producer")]
[JsonDerivedType(typeof(StationProviderComponent), "StationProvider")]
[JsonDerivedType(typeof(HealthAuraComponent), "HealthAura")]
[JsonDerivedType(typeof(DefenseTrapComponent), "DefenseTrap")]
[JsonDerivedType(typeof(ItemOutputComponent), "ItemOutput")]
public abstract class BlueprintComponent
{
}

public class StatModifierComponent : BlueprintComponent
{
    public string Stat { get; set; } = "";   // "Defense", "MedicalLevel", "Hygiene", "BedCapacity", "Comfort"
    public int Value { get; set; } = 0;
}

public class PowerGridComponent : BlueprintComponent
{
    public int Produces { get; set; } = 0;
    public int Consumes { get; set; } = 0;
    public string? FuelItemKey { get; set; } = null;   // např. "fuel" nebo "wood"
    public int FuelIntervalTicks { get; set; } = 0;    // každých X tahů spálí 1 ks paliva
}
public class ProducerComponent : BlueprintComponent
{
    public string RequiredRole { get; set; } = "Farmer";
    public int IntervalTicks { get; set; } = 3;
    public Dictionary<string, int> InputMaterials { get; set; } = new(); // volitelné vstupní suroviny za 1 dávku
    public string OutputItemKey { get; set; } = "";
    public string OutputName { get; set; } = "";
    public string OutputCategory { get; set; } = "Food";
    public int OutputCount { get; set; } = 1;
    public int NutritionValue { get; set; } = 25;
    public int ExpirationTicks { get; set; } = 9999;   // trvanlivost vyrobeného jídla
    public int MaxStorageCap { get; set; } = 15;
}
public class StationProviderComponent : BlueprintComponent
{
    public List<string> Stations { get; set; } = new(); // např. "workshop", "forge", "medical_table"
}

public class HealthAuraComponent : BlueprintComponent
{
    public int HealBonus { get; set; } = 0;
    public int ContagionReductionPercent { get; set; } = 0;
    public int SatietyBonus { get; set; } = 0;
    public int DespairRelief { get; set; } = 0;
}

public class DefenseTrapComponent : BlueprintComponent
{
    public int HordeStrengthReduction { get; set; } = 0;
    public int IntegrityWearPerAttack { get; set; } = 10;
}

public class ItemOutputComponent : BlueprintComponent
{
    public string ItemType { get; set; } = "Material"; // "Weapon", "Armor", "Medical", "Food", "Material"
    public string Name { get; set; } = "";
    public string ItemKey { get; set; } = "";
    public double Weight { get; set; } = 1.0;
    public int Value { get; set; } = 10;
    public int DamageBonus { get; set; } = 0;
    public int DefenseBonus { get; set; } = 0;
    public int MaxDurability { get; set; } = 40;
    public int OutputCount { get; set; } = 1;
    public List<string> TreatsConditions { get; set; } = new();
    public double CarryCapacityBonus { get; set; } = 0;
}