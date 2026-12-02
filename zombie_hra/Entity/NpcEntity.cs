using System;
using System.Collections.Generic;
using zombie_hra.Config;
using zombie_hra.items;
using zombie_hra.map;
using zombie_hra.memories;

namespace zombie_hra.Entity
{
    public class NpcEntity
    {
        public Guid Id { get; private set; }
        public string Name { get; set; }
        public NpcStats Stats { get; set; }

        // Lokace na mapě (aktualizuje ji třída Party)
        public int ChunkX { get; set; }
        public int ChunkY { get; set; }

        public List<Item> Inventory { get; private set; } = new List<Item>();
        private Random _rnd = new Random();

        // Historie pohybu (přidává do ní třída Party při každém kroku)
        public List<(int X, int Y)> FullPathHistory { get; private set; } = new List<(int X, int Y)>();

        public EntityState CurrentState { get; set; } = EntityState.Exploring;
        public List<MemoryEntry> MemoryLog { get; private set; } = new List<MemoryEntry>();
        public Dictionary<Guid, Relationship> Relationships { get; private set; } = new Dictionary<Guid, Relationship>();
        private int _currentTick = 0;
        private Party _currentParty; // NOVÉ: Zde si postava dočasně uloží svou partu

        public WeaponItem EquippedWeapon { get; set; }
        public ArmorItem EquippedArmor { get; set; }
        public NpcSkills Skills { get; set; } = new NpcSkills();
        public PartyRole Role { get; set; } = PartyRole.Member;
        private int _craftingTicksLeft = 0;
        public List<NpcTrait> Traits { get; set; } = new List<NpcTrait>();
        public List<HealthCondition> Conditions { get; } = new();
        public string? CauseOfDeath { get; set; } = null;
        public bool HasTrait(NpcTrait trait) => Traits.Contains(trait);
        public BackpackItem? EquippedBackpack { get; set; }

        public double MaxCarryWeight =>
            15.0
            + (Stats.Strength * 0.5)
            + (EquippedBackpack != null && !EquippedBackpack.IsBroken ? EquippedBackpack.CarryCapacityBonus : 0.0);

        public double CurrentCarryWeight =>
            Inventory.Sum(i => i.Weight)
            + (EquippedWeapon?.Weight ?? 0.0)
            + (EquippedArmor?.Weight ?? 0.0)
            + (EquippedBackpack?.Weight ?? 0.0);

        public double RemainingCarryWeight => Math.Max(0.0, MaxCarryWeight - CurrentCarryWeight);

        public bool CanCarry(Item item) => CurrentCarryWeight + item.Weight <= MaxCarryWeight;


        public bool TryAddItem(Item newItem, HashSet<string>? neededMaterialKeys = null)
        {
            // 1. Vejde se bez problémů
            if (CanCarry(newItem))
            {
                Inventory.Add(newItem);
                return true;
            }

            // 2. Nevejde se -> zkusíme najít méně důležité věci k vyhození
            int newPriority = GetItemPriority(newItem, neededMaterialKeys);

            var droppable = Inventory
                .Where(existing => GetItemPriority(existing, neededMaterialKeys) < newPriority)
                .OrderBy(existing => GetItemPriority(existing, neededMaterialKeys))
                .ThenByDescending(existing => existing.Weight) // nejdřív vyhodíme těžký balast
                .ToList();

            double freedWeight = 0;
            var toDrop = new List<Item>();

            foreach (var candidate in droppable)
            {
                toDrop.Add(candidate);
                freedWeight += candidate.Weight;

                if (CurrentCarryWeight - freedWeight + newItem.Weight <= MaxCarryWeight)
                {
                    foreach (var d in toDrop) Inventory.Remove(d);
                    Inventory.Add(newItem);
                    return true;
                }
            }

            // Nepodařilo se uvolnit dost místa -> předmět necháme ležet
            return false;
        }

        private int GetItemPriority(Item item, HashSet<string>? neededMaterialKeys)
        {
            if (item.Category == ItemCategory.Food)
                return Stats.Satiety < 50 ? 100 : 80;

            if (item.Category == ItemCategory.Medical)
                return Conditions.Any(c => !c.IsTreated) ? 95 : 75;

            if (item.Category == ItemCategory.Material && neededMaterialKeys != null && neededMaterialKeys.Contains(item.ItemKey))
                return 70;

            if (item is WeaponItem w && (EquippedWeapon == null || w.DamageBonus > EquippedWeapon.DamageBonus))
                return 90;

            if (item is ArmorItem a && (EquippedArmor == null || a.DefenseBonus > EquippedArmor.DefenseBonus))
                return 85;
            if (item is BackpackItem b && (EquippedBackpack == null || b.CarryCapacityBonus > EquippedBackpack.CarryCapacityBonus))
                return 88;

            if (item is BackpackItem)
                return 30;

            if (item.Category == ItemCategory.Weapon || item.Category == ItemCategory.Armor)
                return 30;

            return 10;
        }
        public void EquipBackpack(BackpackItem backpack)
        {
            var old = EquippedBackpack;
            Inventory.Remove(backpack);
            EquippedBackpack = backpack;
            if (old != null)
            {
                TryAddItem(old);
            }

            AddMemory(_currentTick, "EQUIP", $"I equipped a backpack: {backpack.Name} (+{backpack.CarryCapacityBonus} kg).");
        }
        public void ProcessPersonalTick(WorldMap map, Party myParty, int globalTick)
        {
            if (CurrentState == EntityState.Dead) return;

            _currentTick = globalTick;
            _currentParty = myParty;

            ChunkX = myParty.CurrentChunkX;
            ChunkY = myParty.CurrentChunkY;

            ApplyMetabolism(myParty);
            if (CurrentState == EntityState.Dead) return;

            ProcessHealthTick(myParty, globalTick);
            if (CurrentState == EntityState.Dead) return;

            UpdatePsychology();

            if (CurrentState == EntityState.Exploring)
            {
                PerformLocalAction(map);
            }
        }

        private void ApplyMetabolism(Party myParty)
        {
            // 1. Odpočet trvanlivosti jídla v batohu
            for (int i = Inventory.Count - 1; i >= 0; i--)
            {
                if (Inventory[i] is FoodItem f && !f.IsNonPerishable)
                {
                    f.TickSpoilage(1);
                    // Pokud postava zrovna nehladoví, zkažené jídlo z batohu vyhodí
                    if (f.IsSpoiled && Stats.Satiety >= 40)
                    {
                        Inventory.RemoveAt(i);
                    }
                }
            }

            Stats.Satiety = Math.Max(0, Stats.Satiety - SimulationConfig.SatietyDecayPerTick);

            while (Stats.Satiety <= SimulationConfig.AutoEatSatietyThreshold && CurrentState != EntityState.Dead)
            {
                // 1. Nejdřív vlastní nezkazené jídlo (přednostně to, které se zkazí nejdřív)
                FoodItem? ownFood = Inventory.OfType<FoodItem>()
                    .Where(f => !f.IsSpoiled)
                    .OrderBy(f => f.ExpirationTime)
                    .FirstOrDefault();

                if (ownFood != null)
                {
                    EatItem(ownFood);
                    continue;
                }

                // 1b. Zoufalství: při velkém hladu sní i zkažené jídlo s rizikem otravy
                if (Stats.Satiety <= 25)
                {
                    FoodItem? spoiledFood = Inventory.OfType<FoodItem>().FirstOrDefault(f => f.IsSpoiled);
                    if (spoiledFood != null)
                    {
                        EatItem(spoiledFood);
                        continue;
                    }
                }

                // 2. Otrokovi nikdo dobrovolně nedá
                if (Role == PartyRole.Slave)
                    break;

                // 3. Hledání nezkazeného jídla u spojenců
                FoodItem? sharedFood = null;
                foreach (var ally in myParty.Members.Where(m => m != this && m.CurrentState != EntityState.Dead))
                {
                    var candidate = ally.Inventory.OfType<FoodItem>()
                        .Where(f => !f.IsSpoiled)
                        .OrderBy(f => f.ExpirationTime)
                        .FirstOrDefault();

                    if (candidate == null) continue;

                    if (myParty.Governance == GovernanceType.Autocracy && Role == PartyRole.Leader)
                    {
                        ally.Inventory.Remove(candidate);
                        ally.Stats.Despair = Math.Min(100, ally.Stats.Despair + 15);
                        SimulationLog.Add("TYRANNY", $"Leader {Name} confiscated {candidate.Name} from {ally.Name}.");
                        sharedFood = candidate;
                        break;
                    }
                    else if (ally.Role != PartyRole.Slave &&
                             (ally.Stats.Satiety > Stats.Satiety + 15 ||
                              ally.Inventory.Count(i => i.Category == ItemCategory.Food) > 1))
                    {
                        ally.Inventory.Remove(candidate);
                        this.ModifyRelationship(ally, +15, +5);
                        sharedFood = candidate;
                        break;
                    }
                }

                if (sharedFood != null)
                    EatItem(sharedFood);
                else
                    break;
            }

            // Propojení jídla na stav Starvation
            var starvation = Conditions.FirstOrDefault(c => c.Type == ConditionType.Starvation);
            if (Stats.Satiety == 0)
            {
                if (starvation == null)
                {
                    Conditions.Add(new HealthCondition(ConditionType.Starvation, "Starvation", 10));
                    SimulationLog.Add("HEALTH", $"{Name} is starving!");
                }
                else
                {
                    starvation.Severity = Math.Min(100, starvation.Severity + 6);
                    if (starvation.Severity >= 100)
                    {
                        Die("Starvation", _currentTick);
                    }
                }
            }
            else if (starvation != null && Stats.Satiety >= 20)
            {
                starvation.Severity -= 12;
                if (starvation.Severity <= 0)
                    Conditions.Remove(starvation);
            }
        }

        public void EatItem(Item food)
        {
            if (food is FoodItem edibleFood)
            {
                int nutrition = edibleFood.IsSpoiled
                    ? Math.Max(5, edibleFood.NutritionValue / 2)
                    : edibleFood.NutritionValue;

                Stats.Satiety = Math.Min(100, Stats.Satiety + nutrition);
                Inventory.Remove(food);

                if (edibleFood.IsSpoiled && _rnd.Next(100) < 45)
                {
                    AddCondition(new HealthCondition(ConditionType.Illness, "Food Poisoning", 25, isContagious: false));
                    SimulationLog.Add("HEALTH", $"{Name} got Food Poisoning from eating spoiled {edibleFood.Name}!", _currentTick);
                    AddMemory(_currentTick, "HEALTH", $"Got sick after eating spoiled {edibleFood.Name}.");
                }
            }
        }
        private void ProcessHealthTick(Party myParty, int globalTick)
        {
            // 1. Nejprve zkusíme ošetřit aktivní neošetřené stavy ze zásob
            if (Conditions.Any(c => !c.IsTreated && c.Type != ConditionType.Starvation))
            {
                TryTreatConditions(myParty, globalTick);
            }

            bool isWellFed = Stats.Satiety >= 50;
            bool isRestingAtCamp = myParty.IsAtHome;

            // 2. Vyhodnocení všech aktivních stavů
            for (int i = Conditions.Count - 1; i >= 0; i--)
            {
                var c = Conditions[i];
                c.TicksActive++;

                switch (c.Type)
                {
                    case ConditionType.BleedingWound:
                    case ConditionType.DeepWound:
                        if (!c.IsTreated)
                        {
                            int bloodLoss = c.Type == ConditionType.DeepWound
                                ? Math.Max(4, c.Severity / 10)
                                : Math.Max(2, c.Severity / 15);

                            Stats.Blood = Math.Max(0, Stats.Blood - bloodLoss);

                            // Riziko zavlečení infekce do neošetřené otevřené rány
                            int infectionChance = c.Type == ConditionType.DeepWound ? 18 : 8;
                            if (!Conditions.Any(x => x.Type == ConditionType.Infection) && _rnd.Next(100) < infectionChance)
                            {
                                Conditions.Add(new HealthCondition(ConditionType.Infection, "Wound Infection", 15));
                                SimulationLog.Add("HEALTH", $"{Name}'s {c.Name} got infected!");
                                AddMemory(globalTick, "HEALTH", $"My {c.Name} became infected.");
                            }
                        }
                        else
                        {
                            // Obvázaná rána se postupně hojí (doma a při sytosti rychleji)
                            int heal = 2 + (isWellFed ? 2 : 0) + (isRestingAtCamp ? 2 : 0);
                            c.Severity -= heal;
                        }
                        break;

                    case ConditionType.Fracture:
                        int boneHeal = c.IsTreated ? (isRestingAtCamp ? 4 : 2) : 1;
                        c.Severity -= boneHeal;
                        break;

                    case ConditionType.Infection:
                        if (c.IsTreated)
                        {
                            c.Severity -= 10;
                        }
                        else
                        {
                            c.Severity += 5;
                            if (c.Severity >= 100)
                            {
                                Die("Sepsis from untreated infection", globalTick);
                                return;
                            }
                        }
                        break;

                    case ConditionType.Illness:
                        if (c.IsTreated)
                        {
                            c.Severity -= 10;
                        }
                        else if (isWellFed && isRestingAtCamp)
                        {
                            // Zdravý, sytý člověk v táboře může lehčí nemoc vyležet i bez léků
                            c.Severity += (c.Severity > 50 ? 2 : -2);
                        }
                        else
                        {
                            c.Severity += 4;
                        }

                        if (c.Severity >= 100)
                        {
                            Die($"Severe {c.Name}", globalTick);
                            return;
                        }
                        break;
                }

                if (c.Severity <= 0)
                {
                    SimulationLog.Add("HEALTH", $"{Name} recovered from {c.Name}.");
                    Conditions.RemoveAt(i);
                }
            }

            // 3. Vykrvácení vs. přirozená regenerace krve
            if (Stats.Blood <= 0)
            {
                Die("Exsanguination (blood loss)", globalTick);
                return;
            }

            if (!HasUntreatedBleeding && Stats.Satiety >= 40 && Stats.Blood < 100)
            {
                Stats.Blood = Math.Min(100, Stats.Blood + (isRestingAtCamp ? 5 : 2));
            }

            // 4. Malá šance chytit nemoc při oslabení / hladu v divočině
            if (!Conditions.Any(c => c.Type == ConditionType.Illness) && !isRestingAtCamp && Stats.Satiety < 35)
            {
                if (_rnd.Next(1000) < 15) // 1,5 % za tah při hladu venku
                {
                    Conditions.Add(new HealthCondition(ConditionType.Illness, "Fever", 20, isContagious: true));
                    SimulationLog.Add("HEALTH", $"{Name} caught a Fever while weakened in the wasteland.");
                    AddMemory(globalTick, "HEALTH", "I came down with a fever.");
                }
            }
        }

        /// <summary>
        /// Převede zásah z boje (EncounterEvent / MutinyEvent) na reálné zranění nebo okamžitou smrt.
        /// </summary>
        public void TakeCombatHit(int rawDamage, int globalTick)
        {
            if (CurrentState == EntityState.Dead) return;

            int defense = GetDefensePower();
            int effectiveDamage = Math.Max(0, rawDamage - defense);

            if (EquippedArmor != null && !EquippedArmor.IsBroken && rawDamage > 0)
            {
                EquippedArmor.Degrade(Math.Max(1, rawDamage / 5));
            }

            if (effectiveDamage <= 3)
            {
                // Zbroj nebo štěstí zásah pohltilo -> jen modřina
                return;
            }

            // Smrtelný kritický zásah (jeden život)
            if (effectiveDamage >= 45 && _rnd.Next(100) < 40)
            {
                Die("Fatal combat trauma", globalTick);
                return;
            }

            if (effectiveDamage >= 25)
            {
                if (_rnd.Next(100) < 30)
                {
                    AddCondition(new HealthCondition(ConditionType.Fracture, "Fractured Limb", Math.Min(85, effectiveDamage + 25)));
                    SimulationLog.Add("HEALTH", $"{Name} suffered a Fractured Limb in combat!");
                }
                else
                {
                    AddCondition(new HealthCondition(ConditionType.DeepWound, "Deep Wound", Math.Min(90, effectiveDamage + 20)));
                    Stats.Blood = Math.Max(10, Stats.Blood - 15);
                    SimulationLog.Add("HEALTH", $"{Name} suffered a Deep Wound in combat!");
                }
            }
            else
            {
                AddCondition(new HealthCondition(ConditionType.BleedingWound, "Bleeding Cut", Math.Min(60, effectiveDamage * 2)));
                Stats.Blood = Math.Max(15, Stats.Blood - 5);
                SimulationLog.Add("HEALTH", $"{Name} suffered a Bleeding Cut in combat.");
            }
        }

        public void TryTreatConditions(Party myParty, int globalTick)
        {
            // Priorita 1: Zastavit krvácení -> Priorita 2: Infekce/nemoc
            var targetCondition = Conditions
                .Where(c => !c.IsTreated && (c.IsOpenWound || c.Type == ConditionType.Fracture || c.Type == ConditionType.Infection || c.Type == ConditionType.Illness))
                .OrderByDescending(c => c.IsOpenWound ? 100 + c.Severity : c.Severity)
                .FirstOrDefault();

            if (targetCondition == null) return;

            bool CanMedTreat(Item item, ConditionType condType)
            {
                if (item.Category != ItemCategory.Medical) return false;

                if (condType == ConditionType.BleedingWound || condType == ConditionType.DeepWound)
                    return item.ItemKey is "dirty_bandage" or "first_aid_kit" or "improvised_bandage" or "herbal_poultice";

                if (condType == ConditionType.Fracture)
                    return item.ItemKey is "wooden_splint" or "first_aid_kit";

                if (condType == ConditionType.Infection || condType == ConditionType.Illness)
                    return item.ItemKey is "antibiotics" or "crafted_antibiotics" or "first_aid_kit" or "herbal_poultice";

                return false;
            }

            Item? med = Inventory.FirstOrDefault(i => CanMedTreat(i, targetCondition.Type));
            NpcEntity? donor = null;

            if (med == null && Role != PartyRole.Slave)
            {
                foreach (var ally in myParty.Members.Where(m => m != this && m.CurrentState != EntityState.Dead))
                {
                    med = ally.Inventory.FirstOrDefault(i => CanMedTreat(i, targetCondition.Type));
                    if (med != null)
                    {
                        donor = ally;
                        break;
                    }
                }
            }

            if (med == null) return;

            if (donor != null)
            {
                donor.Inventory.Remove(med);
                ModifyRelationship(donor, trustChange: +10, respectChange: +5);
            }
            else
            {
                Inventory.Remove(med);
            }

            targetCondition.IsTreated = true;

            // Špinavý obvaz zastaví krvácení, ale pořád může vyvolat lehkou infekci
            if (med.ItemKey == "dirty_bandage" && !Conditions.Any(c => c.Type == ConditionType.Infection) && _rnd.Next(100) < 25)
            {
                Conditions.Add(new HealthCondition(ConditionType.Infection, "Wound Infection", 12));
                SimulationLog.Add("HEALTH", $"{Name} bandaged {targetCondition.Name} with a Dirty Bandage, but it got infected.");
            }
            else
            {
                SimulationLog.Add("HEALTH", $"{Name} treated {targetCondition.Name} using {med.Name}.");
            }

            AddMemory(globalTick, "HEALTH", $"Treated {targetCondition.Name} with {med.Name}.");
        }

        private void UpdatePsychology()
        {
            int physicalStress = 0;

            bool hasFood = Inventory.Exists(item => item.Category == ItemCategory.Food);
            if (!hasFood)
                physicalStress += SimulationConfig.DespairFromNoFoodInInventory;

            if (Stats.Satiety < SimulationConfig.CriticalHungerThreshold)
                physicalStress += SimulationConfig.DespairFromCriticalHunger;

            if (Stats.Blood < 70)
                physicalStress += (70 - Stats.Blood) / 2;

            foreach (var c in Conditions)
            {
                physicalStress += c.IsTreated ? c.Severity / 5 : c.Severity / 2;
            }

            physicalStress = Math.Min(100, physicalStress);

            if (Stats.Despair < physicalStress)
            {
                Stats.Despair = physicalStress;
            }
            else if (Stats.Despair > physicalStress)
            {
                int recovery = Role == PartyRole.Slave ? 1 : 3;
                Stats.Despair = Math.Max(physicalStress, Stats.Despair - recovery);
            }

            Stats.Courage = Math.Min(100, Stats.baseline_Courage + Stats.Despair);
        }

        public int GetCombatPower()
        {
            int totalPower = Stats.Strength;

            if (EquippedWeapon != null && !EquippedWeapon.IsBroken)
            {
                totalPower += EquippedWeapon.DamageBonus;
            }
            totalPower += Skills.Combat * 3;

            // Postihy z reálných zranění a nemocí
            double penaltyMultiplier = 1.0;

            if (Stats.Blood < 60) penaltyMultiplier -= 0.25;
            if (Conditions.Any(c => c.Type == ConditionType.Fracture)) penaltyMultiplier -= 0.35;
            if (Conditions.Any(c => c.Type == ConditionType.DeepWound)) penaltyMultiplier -= 0.30;
            if (Conditions.Any(c => c.Type == ConditionType.Illness || c.Type == ConditionType.Infection)) penaltyMultiplier -= 0.15;

            penaltyMultiplier = Math.Max(0.2, penaltyMultiplier);
            return Math.Max(1, (int)Math.Round(totalPower * penaltyMultiplier));
        }
        public NpcEntity(string name, NpcStats stats, int startX, int startY)
        {
            Id = Guid.NewGuid();
            Name = name;
            Stats = stats;
            ChunkX = startX;
            ChunkY = startY;

            FullPathHistory.Add((ChunkX, ChunkY));
        }

        // Nová hlavní metoda, kterou volá Party v každém ticku
        // ZMĚNA: Přidán parametr int globalTick


        private void PerformLocalAction(WorldMap map)
        {
            bool isAtOwnCamp = _currentParty != null && _currentParty.IsAtHome;
            if (isAtOwnCamp) return;

            var chunk = map.Chunks[ChunkX, ChunkY];
            ChunkType currentTerrain = chunk?.Type ?? ChunkType.Forest;
            List<Item> foundItems = LootDatabase.RollForLoot(_rnd, currentTerrain);

            bool foundNewGear = false;

            foreach (var found in foundItems)
            {
                TryAddItem(found);

                if (found is EquipmentItem)
                {
                    foundNewGear = true;
                }
            }

            if (foundNewGear)
            {
                EvaluateAndEquipBestGear();
            }

            // Riziko přepadení zombíkem při prohledávání ruin mimo vlastní tábor
            if (!isAtOwnCamp && (currentTerrain == ChunkType.City || currentTerrain == ChunkType.Town))
            {
                int ambushChance = currentTerrain == ChunkType.City ? 6 : 3;
                if (_rnd.Next(100) < ambushChance)
                {
                    int zombiePower = currentTerrain == ChunkType.City ? 28 : 20;
                    int myPower = GetCombatPower() + _rnd.Next(0, 15);

                    if (myPower >= zombiePower)
                    {
                        // Zombíka zneškodnil, jen malá šance na škrábnutí
                        if (_rnd.Next(100) < 25)
                        {
                            TakeCombatHit(_rnd.Next(6, 15), _currentTick);
                            SimulationLog.Add("HORDE", $"{Name} fought off a zombie in {currentTerrain} [{ChunkX}, {ChunkY}], taking a minor hit.");
                        }
                    }
                    else
                    {
                        TakeCombatHit(_rnd.Next(18, 35), _currentTick);
                        SimulationLog.Add("HORDE", $"{Name} was ambushed by a zombie while scavenging in {currentTerrain} [{ChunkX}, {ChunkY}]!");

                        if (CurrentState != EntityState.Dead && !Conditions.Any(c => c.Type == ConditionType.Infection) && _rnd.Next(100) < 30)
                        {
                            AddCondition(new HealthCondition(ConditionType.Infection, "Zombie Scratch Infection", 15));
                            SimulationLog.Add("HEALTH", $"{Name}'s zombie wound got infected!");
                        }
                    }
                }
            }
        }

        // Manuální akce pro konzolové testování zůstává
        public void ManualLoot(WorldMap map)
        {
            ChunkType currentTerrain = map.Chunks[ChunkX, ChunkY]?.Type ?? ChunkType.Forest;
            //Console.WriteLine($"[Manuální Akce] {Name} prohledává chunk [{ChunkX}, {ChunkY}] ({currentTerrain})...");

            List<Item> foundItems = LootDatabase.RollForLoot(_rnd, currentTerrain);

            if (foundItems.Count > 0)
            {
                foreach (var found in foundItems)
                {
                    TryAddItem(found);
                    //Console.WriteLine($" -> Úspěch! {Name} našel: {found.Name}.");
                }
            }
            else
            {
                //Console.WriteLine($" -> Nic nenalezeno.");
            }
        }

        public void AddMemory(int tick, string eventType, string description)
        {
            MemoryLog.Add(new MemoryEntry(tick, eventType, description));
            Console.WriteLine($"[PAMĚŤ] {Name} si zapsal(a): {description}");
        }

        public void ModifyRelationship(NpcEntity target, int trustChange, int respectChange)
        {
            if (target.Id == this.Id) return; // Nemůže mít vztah sám k sobě

            if (!Relationships.ContainsKey(target.Id))
            {
                Relationships[target.Id] = new Relationship(target.Id, target.Name);
            }

            var rel = Relationships[target.Id];
            rel.Trust = Math.Clamp(rel.Trust + trustChange, -100, 100);
            rel.Respect = Math.Clamp(rel.Respect + respectChange, -100, 100);
        }

        public void EquipWeapon(WeaponItem weapon)
        {
            var old = EquippedWeapon;
            Inventory.Remove(weapon);
            EquippedWeapon = weapon;
            if (old != null)
            {
                TryAddItem(old);
            }

            AddMemory(_currentTick, "EQUIP", $"I equipped a weapon: {weapon.Name}.");
        }

        public void EquipArmor(ArmorItem armor)
        {
            var old = EquippedArmor;
            Inventory.Remove(armor);
            EquippedArmor = armor;
            if (old != null)
            {
                TryAddItem(old);
            }

            AddMemory(_currentTick, "EQUIP", $"I put on armor: {armor.Name}.");
        }


        // Výpočet obrany (snižuje utržené poškození v boji)
        public int GetDefensePower()
        {
            if (EquippedArmor != null && !EquippedArmor.IsBroken)
            {
                return EquippedArmor.DefenseBonus;
            }
            return 0;
        }

        public void EvaluateAndEquipBestGear()
        {
            // --- 1. HLEDÁNÍ NEJLEPŠÍ ZBRANĚ ---
            var availableWeapons = Inventory.OfType<WeaponItem>().Where(w => !w.IsBroken).ToList();
            WeaponItem bestWeaponInBag = availableWeapons.OrderByDescending(w => w.DamageBonus).FirstOrDefault();

            // NOVÉ: Šikana v Autokracii! Pokud jsem Vůdce diktatury, beru si, co chci.
            if (Role == PartyRole.Leader && _currentParty != null && _currentParty.Governance == GovernanceType.Autocracy)
            {
                foreach (var subordinate in _currentParty.Members.Where(m => m != this && m.CurrentState != EntityState.Dead))
                {
                    // Koukneme mu do ruky i do batohu
                    var subBest = subordinate.Inventory.OfType<WeaponItem>().Where(w => !w.IsBroken).OrderByDescending(w => w.DamageBonus).FirstOrDefault();

                    // Zajímá nás ta lepší z obou (v ruce nebo v batohu)
                    WeaponItem targetWeapon = null;
                    if (subordinate.EquippedWeapon != null && !subordinate.EquippedWeapon.IsBroken) targetWeapon = subordinate.EquippedWeapon;
                    if (subBest != null && (targetWeapon == null || subBest.DamageBonus > targetWeapon.DamageBonus)) targetWeapon = subBest;

                    // Je to lepší než to nejlepší, co mám já?
                    int myBestDmg = Math.Max(EquippedWeapon?.DamageBonus ?? 0, bestWeaponInBag?.DamageBonus ?? 0);

                    if (targetWeapon != null && targetWeapon.DamageBonus > myBestDmg)
                    {
                        // KONFISKACE
                        if (targetWeapon == subordinate.EquippedWeapon) subordinate.EquippedWeapon = null;
                        else subordinate.Inventory.Remove(targetWeapon);

                        this.TryAddItem(targetWeapon);
                        bestWeaponInBag = targetWeapon; // Aktualizujeme si nejlepší zbraň v našem batohu

                        subordinate.Stats.Despair = Math.Min(100, subordinate.Stats.Despair + 20); // Podřízený je naštvaný
                        subordinate.ModifyRelationship(this, -30, +10); // Nenávidí ho, ale bojí se ho

                        SimulationLog.Add("TYRANNY", $"{Name} (Leader) confiscated {targetWeapon.Name} from {subordinate.Name}!");
                        AddMemory(_currentTick, "CONFISCATE", $"I took {targetWeapon.Name} from {subordinate.Name} because I am the leader.");
                        subordinate.AddMemory(_currentTick, "ROBBED", $"The leader {Name} took my {targetWeapon.Name}!");
                    }
                }
            }

            // Původní logika nasazení zbraně z vlastního batohu
            if (bestWeaponInBag != null && (EquippedWeapon == null || EquippedWeapon.IsBroken || bestWeaponInBag.DamageBonus > EquippedWeapon.DamageBonus))
            {
                EquipWeapon(bestWeaponInBag);
                //Console.WriteLine($"[EQUIP] {Name} equipped a better weapon: {bestWeaponInBag.Name} (+{bestWeaponInBag.DamageBonus} DMG).");
            }
            else if (EquippedWeapon != null && EquippedWeapon.IsBroken)
            {
                TryAddItem(EquippedWeapon);
                EquippedWeapon = null;
                //Console.WriteLine($"[EQUIP] {Name} discarded a broken weapon.");
            }

            // --- 2. HLEDÁNÍ NEJLEPŠÍ ZBROJE ---
            var availableArmor = Inventory.OfType<ArmorItem>().Where(a => !a.IsBroken).ToList();

            if (availableArmor.Count > 0)
            {
                ArmorItem bestArmorInBag = availableArmor.OrderByDescending(a => a.DefenseBonus).First();

                if (EquippedArmor == null || EquippedArmor.IsBroken || bestArmorInBag.DefenseBonus > EquippedArmor.DefenseBonus)
                {
                    EquipArmor(bestArmorInBag);
                    //Console.WriteLine($"[EQUIP] {Name} si oblékl/a lepší zbroj: {bestArmorInBag.Name} (+{bestArmorInBag.DefenseBonus} DEF).");
                }
            }
            else if (EquippedArmor != null && EquippedArmor.IsBroken)
            {
                TryAddItem(EquippedArmor);
                EquippedArmor = null;
                Console.WriteLine($"[EQUIP] {Name} sundal/a rozbitou zbroj.");
            }

            // --- 3. HLEDÁNÍ NEJLEPŠÍHO BATOHU ---
            var availableBackpacks = Inventory.OfType<BackpackItem>().Where(b => !b.IsBroken).ToList();

            if (availableBackpacks.Count > 0)
            {
                var bestPackInBag = availableBackpacks.OrderByDescending(b => b.CarryCapacityBonus).First();

                if (EquippedBackpack == null || EquippedBackpack.IsBroken || bestPackInBag.CarryCapacityBonus > EquippedBackpack.CarryCapacityBonus)
                {
                    EquipBackpack(bestPackInBag);
                }
            }
            else if (EquippedBackpack != null && EquippedBackpack.IsBroken)
            {
                TryAddItem(EquippedBackpack);
                EquippedBackpack = null;
            }
        }
        public bool HasUntreatedBleeding =>
            Conditions.Any(c => c.IsOpenWound && !c.IsTreated);

        public bool HasCriticalCondition =>
            Stats.Blood < 50
            || HasUntreatedBleeding
            || Conditions.Any(c => c.Severity >= 60);

        public bool CanGoOnExpedition =>
            CurrentState != EntityState.Dead
            && Stats.Blood >= 70
            && !HasUntreatedBleeding
            && !Conditions.Any(c =>
                c.Type == ConditionType.Fracture ||
                c.Type == ConditionType.DeepWound ||
                c.Severity >= 45);

        public void AddCondition(HealthCondition condition)
        {
            // Stejný typ nezdvojujeme u systémových stavů (infekce, nemoc, hladovění) – jen zhoršíme závažnost
            if (condition.Type is ConditionType.Infection or ConditionType.Illness or ConditionType.Starvation)
            {
                var existing = Conditions.FirstOrDefault(c => c.Type == condition.Type);
                if (existing != null)
                {
                    existing.Severity = Math.Min(100, existing.Severity + condition.Severity / 2);
                    return;
                }
            }
            Conditions.Add(condition);
        }

        public void Die(string cause, int tick)
        {
            if (CurrentState == EntityState.Dead) return;

            CurrentState = EntityState.Dead;
            CauseOfDeath = cause;
            SimulationLog.Add("DEATH", $"{Name} died ({cause}).", tick);
            AddMemory(tick, "DEATH", $"Died due to {cause}.");
        }

        public string GetHealthSummary()
        {
            if (CurrentState == EntityState.Dead)
                return $"DEAD ({CauseOfDeath ?? "Unknown"})";

            if (Conditions.Count == 0 && Stats.Blood >= 95)
                return "Healthy";

            string condText = Conditions.Count > 0
                ? string.Join(", ", Conditions.Select(c => c.GetLabel()))
                : "Weakened";

            return $"Blood:{Stats.Blood}% [{condText}]";
        }

    }
}
