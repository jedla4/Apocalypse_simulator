using zombie_hra.items;
using zombie_hra.map;

namespace zombie_hra
{
    public static class LootDatabase
    {
        // 1. Předpřipravené předměty (Šablony)
        // (Název, TradeValue, Nutriční hodnota, Čas do expirace)
        private static Item GetRandomFood(Random rnd)
        {
            int roll = rnd.Next(100);
            if (roll < 40) return new FoodItem("Can of Beans", 15, 30, 9999);
            if (roll < 70) return new FoodItem("Stale Bread", 5, 15, 50);
            if (roll < 90) return new FoodItem("Chocolate Bar", 20, 20, 9999);
            return new FoodItem("Military Ration (MRE)", 50, 75, 9999);
        }

        // (Název, TradeValue, HealingValue)
        private static Item GetRandomMedical(Random rnd)
        {
            int roll = rnd.Next(100);
            if (roll < 60) return new MedicalItem("Dirty Bandage", 5, 10);
            if (roll < 90) return new MedicalItem("First Aid Kit", 40, 50);
            return new MedicalItem("Antibiotics", 80, 80);
        }

        // (Název, TradeValue, DamageBonus, MaxDurability)
        private static Item GetRandomWeapon(Random rnd)
        {
            int roll = rnd.Next(100);
            if (roll < 50) return new WeaponItem("Rusty Pipe", 10, 5, 20);
            if (roll < 80) return new WeaponItem("Baseball Bat", 25, 10, 30);
            if (roll < 95) return new WeaponItem("Hunting Knife", 45, 15, 40);
            return new WeaponItem("Loaded Shotgun", 150, 40, 15); // Brutální, ale rychle se rozbije
        }

        // (Název, TradeValue, DefenseBonus, MaxDurability)
        private static Item GetRandomArmor(Random rnd)
        {
            int roll = rnd.Next(100);
            if (roll < 60) return new ArmorItem("Leather Jacket", 20, 5, 40);
            if (roll < 90) return new ArmorItem("Motorcycle Helmet", 35, 10, 30);
            return new ArmorItem("Kevlar Vest", 100, 25, 50);
        }
        private static Item GetRandomBackpack(Random rnd)
        {
            int roll = rnd.Next(100);
            if (roll < 55) return new BackpackItem("School Backpack", 20, 8.0, 40, weight: 0.6);
            if (roll < 88) return new BackpackItem("Hiking Backpack", 45, 18.0, 60, weight: 1.2);
            return new BackpackItem("Military Rucksack", 90, 30.0, 80, weight: 2.0);
        }

        // (Název, TradeValue, MaterialType)
        private static Item GetRandomMaterial(Random rnd, ChunkType terrain)
        {
            return MaterialDatabase.RollForBiome(terrain.ToString(), rnd);
        }


        // 2. Hlavní metoda pro losování lootu
        public static List<Item> RollForLoot(Random rnd, ChunkType terrain)
        {
            List<Item> foundLoot = new List<Item>();

            // Vypočteme šanci na nález čehokoliv (0-100%)
            int findChance = 0;

            // Určujeme šanci na nález na základě typu chunku
            switch (terrain)
            {
                case ChunkType.City:
                    findChance = 70; // Ve městě je hodně věcí
                    break;
                case ChunkType.Town:
                    findChance = 50;
                    break;
                case ChunkType.Village:
                    findChance = 40;
                    break;
                case ChunkType.Forest:
                    findChance = 15; // V lese spíš najdeš jen klacky
                    break;
            }

            // Hodíme si, jestli jsme vůbec něco našli
            if (rnd.Next(100) < findChance)
            {
                // Zjistíme CO jsme našli na základě dalšího hodu (Pool)
                int itemTypeRoll = rnd.Next(100);

                // Úprava tabulky lootu podle terénu
                if (terrain == ChunkType.Forest)
                {
                    // V lese nacházíme hlavně jídlo (bobule) a materiály (dřevo)
                    if (itemTypeRoll < 40) foundLoot.Add(GetRandomFood(rnd));
                    else foundLoot.Add(GetRandomMaterial(rnd,terrain));
                }
                else
                {
                    // Ve městech a vesnicích
                    if (itemTypeRoll < 28) foundLoot.Add(GetRandomFood(rnd));
                    else if (itemTypeRoll < 48) foundLoot.Add(GetRandomMaterial(rnd, terrain));
                    else if (itemTypeRoll < 66) foundLoot.Add(GetRandomMedical(rnd));
                    else if (itemTypeRoll < 84) foundLoot.Add(GetRandomWeapon(rnd));
                    else if (itemTypeRoll < 93) foundLoot.Add(GetRandomArmor(rnd));
                    else foundLoot.Add(GetRandomBackpack(rnd));
                }

                // Ve velkém městě je 20% šance, že najdeš JEŠTĚ jeden předmět
                if (terrain == ChunkType.City && rnd.Next(100) < 20)
                {
                    foundLoot.Add(GetRandomFood(rnd));
                }
            }

            return foundLoot;
        }
    }


}
