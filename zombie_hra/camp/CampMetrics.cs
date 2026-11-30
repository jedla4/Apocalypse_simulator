public class CampMetrics
{
    public int PowerProduced { get; set; }
    public int PowerConsumed { get; set; }
    public int NetPower => PowerProduced - PowerConsumed;

    public int DefenseBonus { get; set; }
    public int HordeReduction { get; set; }
    public int MedicalLevel { get; set; }
    public int HygieneLevel { get; set; }
    public int BedCapacity { get; set; }
    public int Comfort { get; set; }

    public int HealBonus { get; set; }
    public int ContagionReductionPercent { get; set; }
    public int SatietyBonus { get; set; }
    public int DespairRelief { get; set; }

    public HashSet<string> Stations { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int ColdStorageLevel { get; set; } // 0 = bez chlazení, 1 = sklep (2x), 2 = lednice (5x), 3+ = mrazák (nezkazí se)
}