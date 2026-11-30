namespace zombie_hra
{
    public class NpcStats
    {
        // PROMĚNNÉ STATY
        // Fyzické staty (1-100)
        public int Blood { get; set; } = 100;
        public int Satiety { get; set; } = 100;

        // Psychologie
        public int Courage { get; set; } = 20;
        public int Despair { get; set; } = 0;

        // STÁLÉ STATY
        // Fyzické staty (1-100)
        public int Strength { get; set; } = 40;
        public int Agility { get; set; } = 70;

        // Psychologie
        public int Intelligence { get; set; } = 30;
        public int baseline_Courage { get; set; } = 20;
        public int Morality { get; set; } = 10;

        // Popisné rysy
        public string Archetype { get; set; } = "Vystrašený student";
        public string Appearance { get; set; } = "Hubený kluk s brýlemi";
    }
}

