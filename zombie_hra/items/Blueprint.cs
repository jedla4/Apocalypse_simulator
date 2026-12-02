public enum BlueprintCategory
{
    QuickCraft,   // Okamžitá výroba vybavení/léků do batohu
    Component,    // Výroba vzácných Tier 2A komponent ze základních surovin
    Structure     // Dlouhodobá stavba vázaná na tábor
}

public class Blueprint
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public BlueprintCategory Category { get; set; }
    public string EffectSummary { get; set; } = "";
    public string Icon { get; set; } = "🏗️";

    // Požadavky na start
    public int MinCraftingSkill { get; set; } = 1;
    public int MinMedicineSkill { get; set; } = 0;
    public string? RequiredBiome { get; set; } = null;
    public List<string> RequiredStations { get; set; } = new();
    public string? ReplacesStructureId { get; set; } = null;

    // Obsluha budovy (MaxWorkers == 0 -> pasivní budova bez obsluhy)
    public string? StaffingRole { get; set; } = null; // "Farmer", "Crafter", "Guard", "Medic", "Any"
    public int MaxWorkers { get; set; } = 0;
    public bool RequiresStaffing => MaxWorkers > 0;

    // Cena a pracnost (klíč = MaterialDefinition.Key)
    public Dictionary<string, int> RequiredMaterials { get; set; } = new();
    public int RequiredWorkTicks { get; set; } = 1;

    // Modulární efekty
    public List<BlueprintComponent> Components { get; set; } = new();
}