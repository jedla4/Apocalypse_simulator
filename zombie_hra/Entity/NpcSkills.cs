public class NpcSkills
{
    public int Combat { get; set; } = 1;
    public int Medicine { get; set; } = 1;
    public int Scavenging { get; set; } = 1;
    public int Crafting { get; set; } = 1;
    public int Charisma { get; set; } = 1;

    public static NpcSkills GenerateRandom(Random rnd)
    {
        var skills = new NpcSkills
        {
            Combat = rnd.Next(1, 3),
            Medicine = rnd.Next(1, 3),
            Scavenging = rnd.Next(1, 3),
            Crafting = rnd.Next(1, 3),
            Charisma = rnd.Next(1, 3)
        };

        // Vybereme 1 hlavní specializaci (4-5) a 1 vedlejší (3-4)
        var indices = Enumerable.Range(0, 5).OrderBy(_ => rnd.Next()).ToList();
        SetByIndex(skills, indices[0], rnd.Next(4, 6));
        SetByIndex(skills, indices[1], rnd.Next(3, 5));

        return skills;
    }

    private static void SetByIndex(NpcSkills s, int index, int value)
    {
        switch (index)
        {
            case 0: s.Combat = value; break;
            case 1: s.Medicine = value; break;
            case 2: s.Scavenging = value; break;
            case 3: s.Crafting = value; break;
            case 4: s.Charisma = value; break;
        }
    }

    /// <summary>
    /// Krátký výpis pro LLM (posílá jen dovednosti 3+, aby šetřil tokeny).
    /// </summary>
    public string ToPromptString()
    {
        var notable = new List<string>();
        if (Combat >= 3) notable.Add($"Combat:{Combat}");
        if (Medicine >= 3) notable.Add($"Medicine:{Medicine}");
        if (Scavenging >= 3) notable.Add($"Scavenging:{Scavenging}");
        if (Crafting >= 3) notable.Add($"Crafting:{Crafting}");
        if (Charisma >= 3) notable.Add($"Charisma:{Charisma}");

        return notable.Count > 0 ? string.Join(", ", notable) : "Novice";
    }
}