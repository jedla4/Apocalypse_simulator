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

            if (string.Equals(bp.StaffingRole, "Medic", StringComparison.OrdinalIgnoreCase))
                return hasInjured ? 100 : 40;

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

        // 1. PRŮCHOD: 1 člověk do každé obsluhované budovy (aby fungovala)
        foreach (var item in staffedStructures)
        {
            var worker = PickWorkerFor(item.Blueprint!);
            if (worker != null)
            {
                item.Structure.AssignedWorkerIds.Add(worker.Id);
                item.Structure.IsStaffed = true;
                availableWorkers.Remove(worker);
            }
        }

        // 2. PRŮCHOD: zbývající volné lidi doplníme až do MaxWorkers (znásobí efekt/produkci)
        bool assignedAny;
        do
        {
            assignedAny = false;
            foreach (var item in staffedStructures)
            {
                if (item.Structure.AssignedWorkersCount >= item.Blueprint!.MaxWorkers) continue;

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
        foreach (var s in Structures.Where(x => x.Integrity > 0 && x.IsStaffed))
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
            if (s.Integrity <= 0 || !s.IsStaffed)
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
            foreach (var trap in bp.Components.OfType<DefenseTrapComponent>())
                damage += trap.IntegrityWearPerAttack;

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

        // 2. PRODUKČNÍ BUDOVY (násobeno přesně počtem přidělených lidí v dané budově)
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

                int toProduce = Math.Min(prod.OutputCount * workerMult, cap - currentInStorage);
                for (int i = 0; i < toProduce; i++)
                {
                    Item created = cat switch
                    {
                        ItemCategory.Food => new FoodItem(prod.OutputName, 20, prod.NutritionValue, 9999),
                        ItemCategory.Medical => new MedicalItem(prod.OutputName, 30, 30),
                        _ => MaterialDatabase.CreateItem(prod.OutputItemKey)
                    };
                    Storage.Add(created);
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

        int targetGuards = totalFactionSize >= 4 ? (ownerParty.Governance == GovernanceType.Autocracy ? 1 : 2) : 0;
        int targetFarmers = foodLow ? Math.Max(1, totalFactionSize / 3) : 1;
        int targetCrafters = hasActiveProject && !projectNeedsMaterials ? Math.Max(2, totalFactionSize / 3) : 1;
        int targetLooters = projectNeedsMaterials ? Math.Max(2, totalFactionSize / 3) : (totalFactionSize >= 3 ? 2 : 1);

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

        AssignBest(CampRole.Crafter, targetCrafters, m => m.Skills.Crafting * 3 + m.Stats.Intelligence / 10);
        AssignBest(CampRole.Looter, targetLooters, m => m.Skills.Scavenging * 3 + m.Skills.Combat + (m.CanGoOnExpedition ? 5 : -25));
        AssignBest(CampRole.Guard, targetGuards, m => m.GetCombatPower() + m.Skills.Medicine * 4);
        AssignBest(CampRole.Farmer, targetFarmers, m => m.Skills.Medicine * 2 + m.Skills.Crafting + m.Stats.Strength / 10);

        foreach (var leftover in pool)
        {
            if (leftover.Skills.Scavenging >= 4) Roster[leftover.Id] = CampRole.Looter;
            else if (leftover.Skills.Crafting >= 4) Roster[leftover.Id] = CampRole.Crafter;
            else if (leftover.Skills.Combat >= 4) Roster[leftover.Id] = CampRole.Guard;
            else Roster[leftover.Id] = CampRole.Farmer;
        }
    }
}