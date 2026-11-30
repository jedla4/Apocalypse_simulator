public enum ConditionType
{
    BleedingWound,  // Otevřená rána -> krvácí, riziko infekce
    DeepWound,      // Těžká rána -> silné krvácení, velké riziko infekce, velký postih v boji
    Fracture,       // Zlomenina -> nekrvácí, ale vyřadí postavu z výprav a silně oslabí boj
    Infection,      // Bakteriální infekce -> bez léčby roste k 100 % (sepse = smrt)
    Illness,        // Nemoc (horečka/zápal plic) -> oslabuje, může se šířit v táboře, 100 % = smrt
    Starvation      // Hladovění (když Satiety == 0) -> při 100 % smrt
}
