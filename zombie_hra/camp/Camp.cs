using zombie_hra;
using zombie_hra.Entity;
using zombie_hra.items;
using zombie_hra.map;

public class Camp
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Name { get; set; }
    public int ChunkX { get; }
    public int ChunkY { get; }
    public Guid OwnerPartyId { get; set; }
    public int EstablishedAtTick { get; }
    public int LastHordeTick { get; set; } = -20;

    public List<Item> Storage { get; } = new();
    public List<CampStructure> Structures { get; } = new();
    public CampMetrics Metrics { get; private set; } = new();
    public Dictionary<Guid, CampRole> Roster { get; } = new();
    public int LastCaravanTick { get; set; } = -25;
    public Camp(string name, int chunkX, int chunkY, Guid ownerPartyId, int currentTick)
    {
        Name = name;
        ChunkX = chunkX;
        ChunkY = chunkY;
        OwnerPartyId = ownerPartyId;
        EstablishedAtTick = currentTick;
    }

    public CampRole GetRole(Guid npcId) =>
        Roster.TryGetValue(npcId, out var role) ? role : CampRole.Unassigned;

    public List<NpcEntity> GetMembersByRole(Party party, CampRole role) =>
        party.Members
            .Where(m => m.CurrentState != EntityState.Dead && GetRole(m.Id) == role)
            .ToList();

    public bool HasStructure(string structureId) =>
        Structures.Any(s => string.Equals(s.BlueprintId, structureId, StringComparison.OrdinalIgnoreCase));

    public int GetMaxStructures(int factionSize) => Math.Max(4, factionSize + 3);

    public bool HasStation(string stationId) =>
        Metrics.Stations.Contains(stationId);

    public void AddStructure(string blueprintId)
    {
        if (HasStructure(blueprintId)) return;

        var bp = BlueprintDatabase.Get(blueprintId);
        var structure = new CampStructure(blueprintId)
        {
            IsStaffed = !(bp?.RequiresStaffing ?? false)
        };

        Structures.Add(structure);
        RecalculateMetrics();
    }
    /// <summary>
    /// Rozdělí volné lidi doma do obsluhovaných budov (každý člověk max. 1 budovu).
    /// 1. průchod: obsadí každou budovu alespoň 1 člověkem. 2. průchod: doplní do MaxWorkers.
    /// </summary>
    public void AssignWorkersToStructures(Party? ownerParty)
    {
        foreach (var s in Structures)
        {
            s.AssignedWorkerIds.Clear();
            var bp = BlueprintDatabase.Get(s.BlueprintId);
            s.IsStaffed = !(bp?.RequiresStaffing ?? false);
        }

        if (ownerParty == null || !ownerParty.IsAtHome)
        {
            RecalculateMetrics();
            return;
        }

        // Looteri jsou vyhrazeni pro výpravy, ostatní doma mohou obsluhovat budovy
        var availableWorkers = ownerParty.Members
            .Where(m => m.CurrentState != EntityState.Dead && GetRole(m.Id) != CampRole.Looter)
            .ToList();

        bool hasInjured = ownerParty.Members.Any(m => m.CurrentState != EntityState.Dead && (m.Conditions.Count > 0 || m.Stats.Blood < 85));
        int foodCount = Storage.Count(i => i.Category == ItemCategory.Food);
        bool foodLow = foodCount < ownerParty.Members.Count * 2;

        int GetPriority(CampStructure s)
        {
            var bp = BlueprintDatabase.Get(s.BlueprintId);
            if (bp == null) return 0;

            if (string.Equals(bp.StaffingRole, "Medic", StringComparison.OrdinalIgnoreCase) && !hasInjured)
                return 0;

            if (bp.Components.OfType<ProducerComponent>().Any(p => string.Equals(p.OutputCategory, "Food", StringComparison.OrdinalIgnoreCase)))
                return foodLow ? 95 : 70;

            if (string.Equals(bp.StaffingRole, "Guard", StringComparison.OrdinalIgnoreCase))
                return 80;

            if (bp.Components.OfType<StationProviderComponent>().Any())
                return 75;

            return 50;
        }

        var staffedStructures = Structures
            .Where(s => s.Integrity > 0)
            .Select(s => new { Structure = s, Blueprint = BlueprintDatabase.Get(s.BlueprintId) })
            .Where(x => x.Blueprint != null && x.Blueprint.RequiresStaffing)
            .OrderByDescending(x => GetPriority(x.Structure))
            .ToList();

        NpcEntity? PickWorkerFor(Blueprint bp)
        {
            if (availableWorkers.Count == 0) return null;

            string role = bp.StaffingRole ?? "Any";

            if (string.Equals(role, "Medic", StringComparison.OrdinalIgnoreCase))
            {
                if (!hasInjured) return null;
                return availableWorkers
                    .Where(m => m.Skills.Medicine >= 3)
                    .OrderByDescending(m => m.Skills.Medicine)
                    .FirstOrDefault()
                    ?? availableWorkers.OrderByDescending(m => m.Skills.Medicine).FirstOrDefault();
            }

            if (Enum.TryParse<CampRole>(role, true, out var campRole))
            {
                return availableWorkers
                    .Where(m => GetRole(m.Id) == campRole)
                    .OrderByDescending(m => campRole switch
                    {
                        CampRole.Crafter => m.Skills.Crafting,
                        CampRole.Guard => m.GetCombatPower(),
                        CampRole.Farmer => m.Skills.Medicine + m.Skills.Crafting,
                        _ => m.Stats.Intelligence
                    })
                    .FirstOrDefault();
            }

            return availableWorkers.FirstOrDefault();
        }

        // Volný výkon po odečtení pasivních spotřebičů (lednice, mrazák, elektrický plot)
        int totalPower = Structures
            .Where(s => s.Integrity > 0 && s.HasFuel)
            .Sum(s => BlueprintDatabase.Get(s.BlueprintId)?.Components.OfType<PowerGridComponent>().Sum(p => p.Produces) ?? 0);

        int passiveConsumed = Structures
            .Where(s => s.Integrity > 0 && s.HasFuel)
            .Where(s => !(BlueprintDatabase.Get(s.BlueprintId)?.RequiresStaffing ?? false))
            .Sum(s => BlueprintDatabase.Get(s.BlueprintId)?.Components.OfType<PowerGridComponent>().Sum(p => p.Consumes) ?? 0);

        int freePowerForStaffed = Math.Max(0, totalPower - passiveConsumed);

        // 1. PRŮCHOD: 1 člověk do každé obsluhované budovy (jen pokud má dost proudu)
        foreach (var item in staffedStructures)
        {
            int consumes = item.Blueprint!.Components.OfType<PowerGridComponent>().Sum(p => p.Consumes);
            if (consumes > 0 && freePowerForStaffed < consumes)
                continue;

            var worker = PickWorkerFor(item.Blueprint!);
            if (worker != null)
            {
                item.Structure.AssignedWorkerIds.Add(worker.Id);
                item.Structure.IsStaffed = true;
                availableWorkers.Remove(worker);
                if (consumes > 0) freePowerForStaffed -= consumes;
            }
        }

        // 2. PRŮCHOD: doplnit do MaxWorkers jen u budov, které už v 1. průchodu dostaly obsluhu
        bool assignedAny;
        do
        {
            assignedAny = false;
            foreach (var item in staffedStructures)
            {
                if (!item.Structure.IsStaffed || item.Structure.AssignedWorkersCount >= item.Blueprint!.MaxWorkers)
                    continue;

                var worker = PickWorkerFor(item.Blueprint);
                if (worker != null)
                {
                    item.Structure.AssignedWorkerIds.Add(worker.Id);
                    availableWorkers.Remove(worker);
                    assignedAny = true;
                }
            }
        } while (assignedAny && availableWorkers.Count > 0);

        RecalculateMetrics();
    }

    /// <summary>
    /// Přepočítá elektřinu, obranu, hygienu, ošetřovnu a dostupné stanice ze všech funkčních budov.
    /// Obsluhované budovy násobí své aktivní efekty počtem přidělených lidí.
    /// </summary>
    public void RecalculateMetrics()
    {
        var m = new CampMetrics();

        // 1. Průchod: celková výroba elektřiny z nepoškozených a obsloužených zdrojů
        foreach (var s in Structures.Where(x => x.Integrity > 0 && x.IsStaffed && x.HasFuel))
        {
            var bp = BlueprintDatabase.Get(s.BlueprintId);
            if (bp == null) continue;

            int workerMult = bp.RequiresStaffing ? s.AssignedWorkersCount : 1;
            foreach (var pg in bp.Components.OfType<PowerGridComponent>())
            {
                m.PowerProduced += pg.Produces * workerMult;
            }
        }

        // 2. Průchod: přidělení elektřiny spotřebičům (neobsloužené budovy elektřinu zbytečně nežerou)
        int availablePower = m.PowerProduced;
        foreach (var s in Structures)
        {
            if (s.Integrity <= 0 || !s.IsStaffed || !s.HasFuel)
            {
                s.IsPowered = false;
                continue;
            }

            var bp = BlueprintDatabase.Get(s.BlueprintId);
            int consumes = bp?.Components.OfType<PowerGridComponent>().Sum(p => p.Consumes) ?? 0;

            if (consumes <= 0)
            {
                s.IsPowered = true;
            }
            else if (availablePower >= consumes)
            {
                s.IsPowered = true;
                availablePower -= consumes;
                m.PowerConsumed += consumes;
            }
            else
            {
                s.IsPowered = false;
            }
        }

        // 3. Průchod: sečtení efektů všech funkčních, napájených a obsloužených budov
        foreach (var s in Structures.Where(x => x.IsFunctional))
        {
            var bp = BlueprintDatabase.Get(s.BlueprintId);
            if (bp == null) continue;

            double integrityFactor = s.Integrity / 100.0;
            int workerMult = bp.RequiresStaffing ? s.AssignedWorkersCount : 1;

            foreach (var comp in bp.Components)
            {
                switch (comp)
                {
                    case StatModifierComponent stat:
                        switch (stat.Stat.ToLowerInvariant())
                        {
                            case "defense":
                                m.DefenseBonus += (int)Math.Round(stat.Value * workerMult * integrityFactor);
                                break;
                            case "medicallevel":
                                m.MedicalLevel += stat.Value * workerMult;
                                break;
                            case "hygiene":
                                m.HygieneLevel += stat.Value;
                                break;
                            case "bedcapacity":
                                m.BedCapacity += stat.Value;
                                break;
                            case "comfort":
                                m.Comfort += stat.Value;
                                break;
                            case "coldstorage":
                                m.ColdStorageLevel += stat.Value;
                                break;
                        }
                        break;

                    case StationProviderComponent sp:
                        foreach (var st in sp.Stations)
                            m.Stations.Add(st);
                        break;

                    case HealthAuraComponent aura:
                        m.HealBonus += aura.HealBonus * workerMult;
                        m.ContagionReductionPercent = Math.Min(85, m.ContagionReductionPercent + aura.ContagionReductionPercent);
                        m.SatietyBonus += aura.SatietyBonus;
                        m.DespairRelief += aura.DespairRelief;
                        break;

                    case DefenseTrapComponent trap:
                        m.HordeReduction += (int)Math.Round(trap.HordeStrengthReduction * workerMult * integrityFactor);
                        break;
                }
            }
        }

        Metrics = m;
    }

    /// <summary>
    /// Spotřebovává palivo u generátorů (např. diesel_generator). Bez paliva se zdroj vypne.
    /// </summary>
    public void ProcessPowerUpkeep(int currentTick)
    {
        int neededPower = Structures
    .Where(s => s.Integrity > 0 && s.IsStaffed)
    .Sum(s => BlueprintDatabase.Get(s.BlueprintId)?.Components.OfType<PowerGridComponent>().Sum(p => p.Consumes) ?? 0);

        int renewablePower = Structures
            .Where(s => s.Integrity > 0 && s.IsStaffed)
            .Sum(s =>
            {
                var bp = BlueprintDatabase.Get(s.BlueprintId);
                if (bp == null) return 0;
                int mult = bp.RequiresStaffing ? s.AssignedWorkersCount : 1;
                return bp.Components.OfType<PowerGridComponent>()
                    .Where(p => string.IsNullOrEmpty(p.FuelItemKey))
                    .Sum(p => p.Produces * mult);
            });

        // Pokud nic nežere proud (nebo vše utáhnou soláry/vodní elektrárna), generátor zůstane ve standby a nepálí palivo
        if (neededPower <= renewablePower)
        {
            RecalculateMetrics();
            return;
        }

        foreach (var s in Structures.Where(x => x.Integrity > 0 && x.IsStaffed))
        {
            var bp = BlueprintDatabase.Get(s.BlueprintId);
            if (bp == null) continue;

            var fueledGrid = bp.Components
                .OfType<PowerGridComponent>()
                .FirstOrDefault(p => !string.IsNullOrEmpty(p.FuelItemKey) && p.FuelIntervalTicks > 0);

            if (fueledGrid == null)
            {
                s.HasFuel = true;
                continue;
            }

            // Pokud běží, palivo pálí jen v intervalu; pokud stojí bez paliva, každý tah zkusí nastartovat
            bool needsFuelNow = !s.HasFuel || (currentTick % fueledGrid.FuelIntervalTicks == 0);
            if (!needsFuelNow) continue;

            var fuelItem = Storage.FirstOrDefault(i => string.Equals(i.ItemKey, fueledGrid.FuelItemKey, StringComparison.OrdinalIgnoreCase));
            if (fuelItem != null)
            {
                Storage.Remove(fuelItem);
                if (!s.HasFuel)
                {
                    SimulationLog.Add("CAMP", $"{bp.Name} in {Name} was refueled and restarted.", currentTick);
                }
                s.HasFuel = true;
            }
            else
            {
                if (s.HasFuel)
                {
                    SimulationLog.Add("CAMP", $"{bp.Name} in {Name} ran out of {fueledGrid.FuelItemKey} and shut down!", currentTick);
                }
                s.HasFuel = false;
            }
        }

        RecalculateMetrics();
    }

    /// <summary>
    /// Odpočítává trvanlivost jídla ve skladu podle úrovně chlazení (ColdStorageLevel).
    /// </summary>
    public void ProcessFoodSpoilage(int currentTick)
    {
        RecalculateMetrics();

        // Úroveň 3+ (mrazák pod proudem) zcela zastaví kažení
        if (Metrics.ColdStorageLevel >= 3) return;

        // Úroveň 2 (lednice): 5x pomaleji | Úroveň 1 (sklep): 2x pomaleji | Úroveň 0: každý tah
        bool shouldDecay = Metrics.ColdStorageLevel switch
        {
            2 => currentTick % 5 == 0,
            1 => currentTick % 2 == 0,
            _ => true
        };

        if (!shouldDecay) return;

        int spoiledCount = 0;
        for (int i = Storage.Count - 1; i >= 0; i--)
        {
            if (Storage[i] is FoodItem food && !food.IsNonPerishable)
            {
                food.TickSpoilage(1);
                if (food.IsSpoiled)
                {
                    Storage.RemoveAt(i);
                    spoiledCount++;
                }
            }
        }

        if (spoiledCount > 0)
        {
            SimulationLog.Add("CAMP", $"{spoiledCount} perishable food item(s) spoiled in {Name}'s storage.", currentTick);
        }
    }
    public int GetDefenseRating(IEnumerable<Party> partiesAtCamp)
    {
        RecalculateMetrics();
        int defense = 10 + Metrics.DefenseBonus;

        foreach (var party in partiesAtCamp.Where(p => p.CurrentChunkX == ChunkX && p.CurrentChunkY == ChunkY))
        {
            foreach (var member in party.Members.Where(x => x.CurrentState != EntityState.Dead))
            {
                int power = member.GetCombatPower();
                if (GetRole(member.Id) == CampRole.Guard)
                    power = (int)Math.Round(power * 1.5);

                defense += power;
            }
        }

        return defense;
    }

    public int GetHordeChancePercent(ChunkType biome, int alivePopulation)
    {
        int biomeThreat = biome switch
        {
            ChunkType.City => 10,
            ChunkType.Town => 7,
            ChunkType.Village => 4,
            ChunkType.Forest => 2,
            _ => 1
        };

        int noiseBonus = (alivePopulation / 2) + Structures.Count;
        return Math.Clamp(biomeThreat + noiseBonus, 2, 25);
    }

    /// <summary>
    /// Opotřebí aktivní pasti při jakémkoli útoku hordy a poškodí opevnění při prolomení.
    /// Vrátí názvy zcela zničených budov.
    /// </summary>
    public List<string> ApplyHordeDamage(int breachOverrun, Random rnd)
    {
        var destroyedNames = new List<string>();

        for (int i = Structures.Count - 1; i >= 0; i--)
        {
            var s = Structures[i];
            var bp = BlueprintDatabase.Get(s.BlueprintId);
            if (bp == null) continue;

            int damage = 0;

            // Aktivní pasti se opotřebí při každém útoku
            if (s.IsFunctional)
            {
                foreach (var trap in bp.Components.OfType<DefenseTrapComponent>())
                    damage += trap.IntegrityWearPerAttack;
            }

            // Při prolomení dostane zásah každá obranná budova
            bool isDefense = bp.Components.OfType<StatModifierComponent>()
                .Any(c => string.Equals(c.Stat, "defense", StringComparison.OrdinalIgnoreCase));

            if (breachOverrun > 0 && isDefense)
            {
                damage += Math.Clamp(25 + breachOverrun / 2 + rnd.Next(0, 16), 25, 75);
            }

            if (damage > 0)
            {
                s.Integrity = Math.Max(0, s.Integrity - damage);
                if (s.Integrity == 0)
                {
                    destroyedNames.Add(bp.Name);
                    Structures.RemoveAt(i);
                }
            }
        }

        RecalculateMetrics();
        return destroyedNames;
    }

    /// <summary>
    /// Vykoná obecné efekty všech funkčních staveb (HealthAura + Producer).
    /// </summary>
    public void ProcessStructureEffects(int currentTick, List<Party> partiesHere, Party? ownerParty)
        {
        RecalculateMetrics();
        if (Structures.Count == 0) return;

        // 1. AURA EFEKTY
        int totalHealAura = Metrics.HealBonus + Metrics.MedicalLevel;
        if (Metrics.SatietyBonus > 0 || Metrics.DespairRelief > 0 || totalHealAura > 0)
        {
            foreach (var party in partiesHere)
            {
                foreach (var member in party.Members.Where(x => x.CurrentState != EntityState.Dead))
                {
                    if (Metrics.SatietyBonus > 0)
                        member.Stats.Satiety = Math.Min(100, member.Stats.Satiety + Metrics.SatietyBonus);

                    if (Metrics.DespairRelief > 0)
                        member.Stats.Despair = Math.Max(0, member.Stats.Despair - Metrics.DespairRelief);

                    if (totalHealAura > 0)
                    {
                        foreach (var cond in member.Conditions.Where(c => c.IsTreated))
                            cond.Severity = Math.Max(1, cond.Severity - totalHealAura);
                    }
                }
            }
        }

        // 2. PRODUKČNÍ BUDOVY (násobeno počtem přidělených lidí + spotřeba případných vstupů)
        foreach (var s in Structures.Where(x => x.IsFunctional))
        {
            var bp = BlueprintDatabase.Get(s.BlueprintId);
            if (bp == null) continue;

            int workerMult = bp.RequiresStaffing ? s.AssignedWorkersCount : 1;
            if (workerMult <= 0) continue;

            foreach (var prod in bp.Components.OfType<ProducerComponent>())
            {
                if (prod.IntervalTicks <= 0 || currentTick % prod.IntervalTicks != 0) continue;

                ItemCategory cat = Enum.TryParse<ItemCategory>(prod.OutputCategory, true, out var parsed)
                    ? parsed
                    : ItemCategory.Material;

                int currentInStorage = cat == ItemCategory.Food
                    ? Storage.Count(i => i.Category == ItemCategory.Food)
                    : Storage.Count(i => i.ItemKey == prod.OutputItemKey);

                int cap = Math.Max(prod.MaxStorageCap, (ownerParty?.Members.Count ?? 3) * 4);
                if (currentInStorage >= cap) continue;

                for (int batch = 0; batch < workerMult && currentInStorage < cap; batch++)
                {
                    // Ověření a spotřebování vstupních surovin pro 1 dávku
                    if (prod.InputMaterials.Count > 0)
                    {
                        bool hasInputs = prod.InputMaterials.All(req =>
                            Storage.Count(i => string.Equals(i.ItemKey, req.Key, StringComparison.OrdinalIgnoreCase)) >= req.Value);

                        if (!hasInputs) break;

                        foreach (var req in prod.InputMaterials)
                        {
                            int toRemove = req.Value;
                            for (int idx = Storage.Count - 1; idx >= 0 && toRemove > 0; idx--)
                            {
                                if (string.Equals(Storage[idx].ItemKey, req.Key, StringComparison.OrdinalIgnoreCase))
                                {
                                    Storage.RemoveAt(idx);
                                    toRemove--;
                                }
                            }
                        }
                    }

                    int toProduce = Math.Min(prod.OutputCount, cap - currentInStorage);
                    for (int i = 0; i < toProduce; i++)
                    {
                        Item created = cat switch
                        {
                            ItemCategory.Food => new FoodItem(prod.OutputName, 20, prod.NutritionValue, prod.ExpirationTicks),
                            ItemCategory.Medical => new MedicalItem(prod.OutputName, 30, 30),
                            _ => MaterialDatabase.CreateItem(prod.OutputItemKey)
                        };
                        Storage.Add(created);
                        currentInStorage++;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Crafteri v klidných tazích opravují poškozené budovy.
    /// </summary>
    public void ProcessMaintenance(int currentTick, Party ownerParty)
    {
        if (ownerParty.ShortTermGoal.Type == ShortTermGoalType.WorkOnProject) return;

        var damaged = Structures
            .Where(s => s.Integrity < 100)
            .OrderBy(s => s.Integrity)
            .FirstOrDefault();

        if (damaged == null) return;

        var crafters = GetMembersByRole(ownerParty, CampRole.Crafter);
        var worker = crafters.FirstOrDefault()
            ?? ownerParty.Members.Where(m => m.CurrentState != EntityState.Dead).OrderByDescending(m => m.Skills.Crafting).FirstOrDefault();

        if (worker == null) return;

        // Pokud je ve skladu dřevo nebo šrot, oprava je výrazně rychlejší
        var repairMat = Storage.FirstOrDefault(i => i.ItemKey == "wood" || i.ItemKey == "scrap_metal");
        int repairAmount = 8 + worker.Skills.Crafting * 2;
        if (repairMat != null)
        {
            Storage.Remove(repairMat);
            repairAmount += 15;
        }

        damaged.Integrity = Math.Min(100, damaged.Integrity + repairAmount);
        RecalculateMetrics();

        if (damaged.Integrity == 100)
        {
            var bp = BlueprintDatabase.Get(damaged.BlueprintId);
            SimulationLog.Add("CAMP", $"{worker.Name} fully repaired {bp?.Name ?? damaged.BlueprintId} in {Name}.", currentTick);
        }
    }

    /// <summary>
    /// Základní sběr/políčka zemědělců v táborech, které ještě nemají žádnou budovu vyrábějící jídlo.
    /// </summary>
    public void ProcessFarmerProduction(int currentTick, Party ownerParty)
    {
        // Pokud už tábor má funkční produkční budovu na jídlo (např. Greenhouse), obsluhuje ji ProducerComponent
        bool hasFoodProducer = Structures.Where(s => s.IsFunctional).Any(s =>
            BlueprintDatabase.Get(s.BlueprintId)?.Components.OfType<ProducerComponent>()
                .Any(p => string.Equals(p.OutputCategory, "Food", StringComparison.OrdinalIgnoreCase)) ?? false);

        if (hasFoodProducer) return;

        var farmers = GetMembersByRole(ownerParty, CampRole.Farmer);
        if (farmers.Count == 0) return;

        int foodInStorage = Storage.Count(i => i.Category == ItemCategory.Food);
        int cap = Math.Max(15, ownerParty.Members.Count * 4);
        if (foodInStorage >= cap) return;

        if (currentTick % 4 == 0)
        {
            int produced = Math.Min(farmers.Count, cap - foodInStorage);
            for (int i = 0; i < produced; i++)
            {
                Storage.Add(new FoodItem("Foraged Roots & Berries", 10, 20, 60));
            }
        }
    }

    /// <summary>
    /// Šíření neléčené nakažlivé nemoci mezi lidmi v táboře (tlumené hygienou a ošetřovnou).
    /// </summary>
    public void ProcessContagion(int currentTick, Party ownerParty)
    {
        var alive = ownerParty.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        var sick = alive.Where(m => m.Conditions.Any(c => c.IsContagious && !c.IsTreated)).ToList();
        if (sick.Count == 0) return;

        var healthy = alive.Where(m => !m.Conditions.Any(c => c.Type == ConditionType.Illness)).ToList();
        if (healthy.Count == 0) return;

        int baseChance = 8 * sick.Count;
        int totalReduction = Math.Min(85, Metrics.ContagionReductionPercent + Metrics.HygieneLevel * 10);
        int finalChance = Math.Max(1, (int)Math.Round(baseChance * (1.0 - totalReduction / 100.0)));

        foreach (var target in healthy)
        {
            if (Random.Shared.Next(100) < finalChance)
            {
                var sourceIllness = sick[0].Conditions.First(c => c.IsContagious);
                target.AddCondition(new HealthCondition(ConditionType.Illness, sourceIllness.Name, 15, isContagious: true));
                SimulationLog.Add("HEALTH", $"{target.Name} caught {sourceIllness.Name} in {Name}!");
                target.AddMemory(currentTick, "HEALTH", $"I caught {sourceIllness.Name} from someone in camp.");
                break;
            }
        }
    }

    public void ReassignRoles(Party ownerParty, List<Party> allParties)
    {
        var aliveAtHome = ownerParty.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        if (aliveAtHome.Count == 0) return;

        var factionIds = allParties
            .Where(p => p.IsSameFactionAs(ownerParty))
            .SelectMany(p => p.Members)
            .Where(m => m.CurrentState != EntityState.Dead)
            .Select(m => m.Id)
            .ToHashSet();

        foreach (var id in Roster.Keys.Where(id => !factionIds.Contains(id)).ToList())
            Roster.Remove(id);

        foreach (var expMember in allParties
            .Where(p => p.ParentPartyId == ownerParty.Id)
            .SelectMany(p => p.Members)
            .Where(m => m.CurrentState != EntityState.Dead))
        {
            Roster[expMember.Id] = CampRole.Looter;
        }

        var pool = new List<NpcEntity>(aliveAtHome);
        int totalFactionSize = factionIds.Count;

        if (ownerParty.Governance == GovernanceType.Autocracy)
        {
            var tyrant = pool.FirstOrDefault(m => m.Role == PartyRole.Leader);
            if (tyrant != null)
            {
                Roster[tyrant.Id] = CampRole.Guard;
                pool.Remove(tyrant);
            }
        }

        int foodInStorage = Storage.Count(i => i.Category == ItemCategory.Food);
        bool foodLow = foodInStorage < totalFactionSize * 2;
        bool hasActiveProject = ownerParty.CurrentProject != null;
        bool projectNeedsMaterials = false;

        if (hasActiveProject)
        {
            var bp = BlueprintDatabase.Get(ownerParty.CurrentProject!.BlueprintId);
            if (bp != null)
                projectNeedsMaterials = ownerParty.CurrentProject.GetMissingMaterials(bp).Count > 0;
        }

        int targetFarmers = foodLow
            ? Math.Max(1, (int)Math.Ceiling(totalFactionSize / 2.5))
            : Math.Max(1, totalFactionSize / 3);
        int targetCrafters = hasActiveProject && !projectNeedsMaterials ? Math.Max(2, totalFactionSize / 3) : 1;
        int targetLooters = totalFactionSize >= 5 ? 2 : (totalFactionSize >= 3 ? 1 : 0);
        int targetGuards = totalFactionSize >= 5 ? (ownerParty.Governance == GovernanceType.Autocracy ? 1 : 2) : (totalFactionSize >= 4 ? 1 : 0);

        void AssignBest(CampRole role, int count, Func<NpcEntity, int> scoreFunc)
        {
            int alreadyAssigned = Roster.Count(kv => kv.Value == role && factionIds.Contains(kv.Key));
            int needed = Math.Max(0, count - alreadyAssigned);

            var picked = pool.OrderByDescending(scoreFunc).Take(needed).ToList();
            foreach (var npc in picked)
            {
                Roster[npc.Id] = role;
                pool.Remove(npc);
            }
        }

        // Jídlo má vždy přednost před zbytkem
        AssignBest(CampRole.Farmer, targetFarmers, m => m.Skills.Medicine * 2 + m.Skills.Crafting + m.Stats.Strength / 10);
        AssignBest(CampRole.Crafter, targetCrafters, m => m.Skills.Crafting * 3 + m.Stats.Intelligence / 10);
        AssignBest(CampRole.Looter, targetLooters, m => m.Skills.Scavenging * 3 + m.Skills.Combat + (m.CanGoOnExpedition ? 5 : -25));
        AssignBest(CampRole.Guard, targetGuards, m => m.GetCombatPower() + m.Skills.Medicine * 4);

        foreach (var leftover in pool)
        {
            if (leftover.Skills.Scavenging >= 4) Roster[leftover.Id] = CampRole.Looter;
            else if (leftover.Skills.Crafting >= 4) Roster[leftover.Id] = CampRole.Crafter;
            else if (leftover.Skills.Combat >= 4) Roster[leftover.Id] = CampRole.Guard;
            else Roster[leftover.Id] = CampRole.Farmer;
        }
    }
}