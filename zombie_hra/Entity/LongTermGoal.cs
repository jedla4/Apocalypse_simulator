public enum LongTermGoalType
{
    SurviveAndExplore,   // Výchozí kočování a hledání příležitostí
    SeekAllies,          // Aktivně hledat jinou skupinu ke sloučení
    StockpileSupplies,   // Hromadit jídlo a zbraně
    BuildProject,        // Dokončit konkrétní Blueprint (navázáno na ActiveProject)
    SettleDown,          // Najít vhodný chunk a založit tábor
    RaidAndDominate      // Agresivní lov slabších skupin (typicky Autocracy)
}
public class LongTermGoal
{
    public LongTermGoalType Type { get; set; } = LongTermGoalType.SurviveAndExplore;
    public string Reason { get; set; } = "Surviving day by day.";
    public int StartedAtTick { get; set; }
    public int ExpiresAtTick { get; set; }

    // Volitelné kontextové vazby
    public Guid? TargetPartyId { get; set; }
    public string? TargetBlueprintId { get; set; }
}
