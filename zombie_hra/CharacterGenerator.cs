using System;
using System.Collections.Generic;
using zombie_hra.Entity;
using zombie_hra.items;

namespace zombie_hra
{
    public static class CharacterGenerator
    {
        private static Random _rnd = new Random();

        // Databáze jmen pro generování
        private static readonly string[] _names = {
    "James", "Mary", "John", "Patricia", "Robert", "Jennifer", "Michael", "Linda", "William", "Elizabeth",
    "David", "Barbara", "Richard", "Susan", "Joseph", "Jessica", "Thomas", "Sarah", "Charles", "Karen",
    "Christopher", "Nancy", "Daniel", "Lisa", "Matthew", "Betty", "Anthony", "Margaret", "Mark", "Sandra",
    "Donald", "Ashley", "Steven", "Kimberly", "Paul", "Emily", "Andrew", "Donna", "Joshua", "Michelle",
    "Kenneth", "Dorothy", "Kevin", "Carol", "Brian", "Amanda", "George", "Melissa", "Edward", "Deborah",
    "Ronald", "Stephanie", "Timothy", "Rebecca", "Jason", "Sharon", "Jeffrey", "Laura", "Ryan", "Cynthia",
    "Jacob", "Kathleen", "Gary", "Amy", "Nicholas", "Shirley", "Eric", "Angela", "Jonathan", "Helen",
    "Stephen", "Anna", "Larry", "Brenda", "Justin", "Pamela", "Scott", "Nicole", "Brandon", "Emma",
    "Benjamin", "Samantha", "Samuel", "Katherine", "Gregory", "Christine", "Frank", "Debra", "Alexander", "Rachel",
    "Raymond", "Catherine", "Patrick", "Carolyn", "Jack", "Janet", "Dennis", "Ruth", "Jerry", "Maria"
};

        // Definice archetypů a jejich vliv na statistiky
        private static readonly string[] _archetypes = {
            "Vystrašený student",
            "Bývalý voják",
            "Zdravotník",
            "Otrlý samotář"
        };

        public static NpcEntity GenerateRandomNpc(int startX, int startY)
        {
            // 1. Náhodné jméno
            string name = _names[_rnd.Next(_names.Length)];

            // 2. Náhodný archetyp
            string archetype = _archetypes[_rnd.Next(_archetypes.Length)];

            // 3. Generování statistik podle archetypu
            NpcStats stats = GenerateStatsForArchetype(archetype);

            // 4. Vytvoření entity
            NpcEntity newNpc = new NpcEntity(name, stats, startX, startY);
            newNpc.Traits = TraitHelper.GenerateRandomTraits(_rnd, 2);
            newNpc.Skills = NpcSkills.GenerateRandom(_rnd);
            // 5. Startovní balíček přežití (aby neměli hned Despair z prázdného batohu)
            GiveStartingItem(newNpc);

            return newNpc;
        }

        private static NpcStats GenerateStatsForArchetype(string archetype)
        {
            NpcStats stats = new NpcStats();
            stats.Archetype = archetype;

            switch (archetype)
            {
                case "Vystrašený student":
                    stats.Appearance = "Hubená postava s brýlemi a velkým batohem.";
                    stats.Strength = _rnd.Next(20, 40);
                    stats.Agility = _rnd.Next(40, 70);
                    stats.Intelligence = _rnd.Next(60, 90);
                    stats.baseline_Courage = _rnd.Next(10, 30);
                    stats.Morality = _rnd.Next(50, 90);
                    break;

                case "Bývalý voják":
                    stats.Appearance = "Svalnatá postava v obnošených maskáčích.";
                    stats.Strength = _rnd.Next(60, 90);
                    stats.Agility = _rnd.Next(50, 80);
                    stats.Intelligence = _rnd.Next(30, 60);
                    stats.baseline_Courage = _rnd.Next(70, 100);
                    stats.Morality = _rnd.Next(30, 70);
                    break;

                case "Zdravotník":
                    stats.Appearance = "Osoba v umazaném záchranářském triku.";
                    stats.Strength = _rnd.Next(30, 50);
                    stats.Agility = _rnd.Next(40, 60);
                    stats.Intelligence = _rnd.Next(70, 90);
                    stats.baseline_Courage = _rnd.Next(40, 60);
                    stats.Morality = _rnd.Next(70, 100);
                    break;

                case "Otrlý samotář":
                    stats.Appearance = "Zarostlá postava s kapucí naraženou do očí.";
                    stats.Strength = _rnd.Next(50, 70);
                    stats.Agility = _rnd.Next(60, 90);
                    stats.Intelligence = _rnd.Next(40, 70);
                    stats.baseline_Courage = _rnd.Next(50, 80);
                    stats.Morality = _rnd.Next(10, 40);
                    break;
            }

            stats.Blood = 100;
            stats.Satiety = 100;
            stats.Despair = 0;
            stats.Courage = stats.baseline_Courage;

            return stats;
        }

        private static void GiveStartingItem(NpcEntity npc)
        {
            // Každý do začátku dostane náhodné jídlo, aby neumřel v prvních tickách
            if (_rnd.Next(100) < 50)
            {
                npc.TryAddItem(new FoodItem("Nakousaná tatranka", 2, 15, 100));
            }
            else
            {
                npc.TryAddItem(new FoodItem("Láhev vody", 5, 10, 9999));
            }
        }
    }
}