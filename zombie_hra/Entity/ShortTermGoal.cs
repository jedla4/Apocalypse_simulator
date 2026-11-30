// --- KRÁTKODOBÝ CÍL (přepočítává čistě C# každý tah podle situace) ---
public enum ShortTermGoalType
{
    EmergencyFood,       // Krize: průměrná sytost pod 35 -> okamžitě shánět jídlo
    EmergencyHeal,       // Krize: někdo má pod 40 HP -> odpočinek / hledání léků
    UnloadToBase,        // Batohy jsou plné (>85 % nosnosti) -> vyložit na základně / projektu
    GatherMaterial,      // Shánět konkrétní ItemKey pro ActiveProject
    TravelToProject,     // Vrátit se na chunk projektu odevzdat materiál nebo stavět
    WorkOnProject,       // Pracovat přímo na stavbě na cílovém chunku
    MoveToTargetParty,   // Přesouvat se k cílové skupině (pro SeekAllies / Raid)
    Explore,              // Běžný průzkum mapy
    ReturnToCamp,
    GuardCamp,
    TradeAtCamp,
    RaidCamp
}
public class ShortTermGoal
{
    public ShortTermGoalType Type { get; set; } = ShortTermGoalType.Explore;
    public bool IsCrisis { get; set; } = false;
    public string? TargetItemKey { get; set; }
    public int? TargetChunkX { get; set; }
    public int? TargetChunkY { get; set; }
    public string DisplayText { get; set; } = "Exploring wasteland";
}