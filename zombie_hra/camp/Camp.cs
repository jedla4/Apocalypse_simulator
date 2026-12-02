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
    public int LastCaravanTick { get; set; } = -50;
    public int LastRaidTick { get; set; } = -30;
    public bool IsAbandoned { get; private set; } = false;
    public int? AbandonedAtTick { get; private set; } = null;
    public int LastScoutExpeditionTick { get; set; } = -50;
    private string _lastRosterSignature = "";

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

        // Pokud jde o upgrade, odstraníme původní starší budovu
        if (bp != null && !string.IsNullOrEmpty(bp.ReplacesStructureId))
        {
            var oldStructure = Structures.FirstOrDefault(s =>
                string.Equals(s.BlueprintId, bp.ReplacesStructureId, StringComparison.OrdinalIgnoreCase));

            if (oldStructure != null)
            {
                Structures.Remove(oldStructure);
            }
        }

        var fueledGrid = bp?.Components
            .OfType<PowerGridComponent>()
            .FirstOrDefault(p => !string.IsNullOrEmpty(p.FuelItemKey) && p.FuelIntervalTicks > 0);

        var structure = new CampStructure(blueprintId)
        {
            IsStaffed = !(bp?.RequiresStaffing ?? false),
            FuelMaxTicks = fueledGrid?.FuelIntervalTicks ?? 0,
            FuelTicksRemaining = fueledGrid?.FuelIntervalTicks ?? 0
        };

        Structures.Add(structure);
        RecalculateMetrics();
    }

    /// <summary>
    /// Vrátí true jen tehdy, pokud se změnil stav posádky, budov nebo potřeb tábora a má smysl přepočítat role.
    /// </summary>
    public bool HasRosterStateChanged(Party? owner, List<Party> allParties)
    {
        bool ownerAtHome = owner != null && owner.IsAtHome;
        int aliveAtHome = owner?.Members.Count(m => m.CurrentState != EntityState.Dead) ?? 0;
        int injuredAtHome = owner?.Members.Count(m => m.CurrentState != EntityState.Dead && (m.Conditions.Count > 0 || m.Stats.Blood < 85)) ?? 0;
        bool hasUnassigned = ownerAtHome && owner!.Members.Any(m => m.CurrentState != EntityState.Dead && GetRole(m.Id) == CampRole.Unassigned);

        int factionSize = owner != null
            ? allParties.Where(p => p.IsSameFactionAs(owner)).Sum(p => p.Members.Count(m => m.CurrentState != EntityState.Dead))
            : 0;

        string? projectId = owner?.CurrentProject?.BlueprintId;
        bool projectNeedsMats = false;
        if (owner?.CurrentProject != null && projectId != null)
        {
            var bp = BlueprintDatabase.Get(projectId);
            if (bp != null)
                projectNeedsMats = owner.CurrentProject.GetMissingMaterials(bp).Count > 0;
        }

        bool lowFuel = GetLowFuelItemKey() != null;
        bool lowInput = GetMissingProducerInputKey() != null;
        bool lowFood = Storage.Count(i => i.Category == ItemCategory.Food) < Math.Max(1, factionSize) * 2;
        int unfueledCount = Structures.Count(s => !s.HasFuel && s.Integrity > 0);

        string signature = $"{owner?.Id}|{ownerAtHome}|{aliveAtHome}|{factionSize}|{injuredAtHome}|{Structures.Count}|{unfueledCount}|{projectId}|{projectNeedsMats}|{lowFuel}|{lowInput}|{lowFood}";

        if (hasUnassigned || signature != _lastRosterSignature)
        {
            _lastRosterSignature = signature;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Vrátí důvod akutního nedostatku zásob v táboře, nebo null pokud je vše pokryto.
    /// </summary>
    public string? GetActiveLogisticsShortage(Party owner)
    {
        if (GetLowFuelItemKey() != null) return "fuel";

        if (owner.CurrentProject != null)
        {
            var bp = BlueprintDatabase.Get(owner.CurrentProject.BlueprintId);
            if (bp != null && owner.CurrentProject.GetMissingMaterials(bp).Count > 0)
                return "project_materials";
        }

        if (GetMissingProducerInputKey() != null) return "producer_input";

        int aliveCount = owner.Members.Count(m => m.CurrentState != EntityState.Dead);
        if (Storage.Count(i => i.Category == ItemCategory.Food) < aliveCount * 2)
            return "food";

        return null;
    }

    /// <summary>
    /// Vrátí true, pokud je tábor připraven zvážit proaktivní nájezd nebo mírový průzkum.
    /// </summary>
    public bool CanConsiderOpportunityDispatch(Party owner, int currentTick)
    {
        var alive = owner.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        if (alive.Count < 4) return false;

        var leader = alive.FirstOrDefault(m => m.Role == PartyRole.Leader) ?? alive.First();
        bool isAggressive = owner.Governance == GovernanceType.Autocracy
            || owner.LongTermGoal.Type == LongTermGoalType.RaidAndDominate
            || leader.HasTrait(NpcTrait.Ruthless);

        bool raidReady = isAggressive && (currentTick - LastRaidTick >= 30);
        bool scoutReady = alive.Count >= 5 && (currentTick - LastScoutExpeditionTick >= 25);

        return raidReady || scoutReady;
    }

    /// <summary>
    /// Vrátí ItemKey paliva, pokud některému generátoru došlo palivo nebo rezerva ve skladu klesla pod minReserve.
    /// </summary>
    public string? GetLowFuelItemKey(int minReserve = 3)
    {
        foreach (var s in Structures.Where(x => x.Integrity > 0))
        {
            var fueledGrid = BlueprintDatabase.Get(s.BlueprintId)?
                .Components.OfType<PowerGridComponent>()
                .FirstOrDefault(p => !string.IsNullOrEmpty(p.FuelItemKey) && p.FuelIntervalTicks > 0);

            if (fueledGrid == null) continue;

            int inStorage = Storage.Count(i => string.Equals(i.ItemKey, fueledGrid.FuelItemKey, StringComparison.OrdinalIgnoreCase));
            if (!s.HasFuel || inStorage < minReserve)
                return fueledGrid.FuelItemKey;
        }
        return null;
    }

    /// <summary>
    /// Vrátí ItemKey vstupní suroviny, která dochází některé obsluhované produkční budově (např. dřevo pro udírnu).
    /// </summary>
    public string? GetMissingProducerInputKey()
    {
        foreach (var s in Structures.Where(x => x.Integrity > 0 && x.IsStaffed))
        {
            var bp = BlueprintDatabase.Get(s.BlueprintId);
            if (bp == null) continue;

            foreach (var prod in bp.Components.OfType<ProducerComponent>())
            {
                foreach (var req in prod.InputMaterials)
                {
                    int have = Storage.Count(i => string.Equals(i.ItemKey, req.Key, StringComparison.OrdinalIgnoreCase));
                    if (have < Math.Max(4, req.Value * 4))
                        return req.Key;
                }
            }
        }
        return null;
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
    public bool ProcessPowerUpkeep(int currentTick)
    {
        int prevProduced = Metrics.PowerProduced;
        int prevConsumed = Metrics.PowerConsumed;
        bool anyFuelStateToggled = false;

        bool anyGeneratorOutOfFuel = Structures.Any(s => s.Integrity > 0 && !s.HasFuel);

        int neededPower = Structures
            .Where(s => s.Integrity > 0 && (s.IsStaffed || anyGeneratorOutOfFuel))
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

        bool needsGenerator = neededPower > renewablePower;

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

            s.FuelMaxTicks = fueledGrid.FuelIntervalTicks;

            if (!needsGenerator) continue;

            if (s.FuelTicksRemaining > 0)
                s.FuelTicksRemaining--;

            if (s.FuelTicksRemaining <= 0)
            {
                var fuelItem = Storage.FirstOrDefault(i =>
                    string.Equals(i.ItemKey, fueledGrid.FuelItemKey, StringComparison.OrdinalIgnoreCase));

                if (fuelItem != null)
                {
                    Storage.Remove(fuelItem);
                    s.FuelTicksRemaining = fueledGrid.FuelIntervalTicks;
                    if (!s.HasFuel)
                    {
                        SimulationLog.Add("CAMP", $"{bp.Name} in {Name} was refueled and restarted.", currentTick);
                        anyFuelStateToggled = true;
                    }
                    s.HasFuel = true;
                }
                else
                {
                    if (s.HasFuel)
                    {
                        SimulationLog.Add("CAMP", $"{bp.Name} in {Name} ran out of {fueledGrid.FuelItemKey} and shut down!", currentTick);
                        anyFuelStateToggled = true;
                    }
                    s.HasFuel = false;
                }
            }
            else
            {
                s.HasFuel = true;
            }
        }

        RecalculateMetrics();
        return anyFuelStateToggled || Metrics.PowerProduced != prevProduced || Metrics.PowerConsumed != prevConsumed;
    }

    public void ClaimBy(Party newOwner, int currentTick)
    {
        var leader = newOwner.Members.FirstOrDefault(m => m.CurrentState != EntityState.Dead);
        string oldName = Name;

        IsAbandoned = false;
        AbandonedAtTick = null;
        OwnerPartyId = newOwner.Id;
        Roster.Clear();

        if (leader != null)
            Name = $"{leader.Name}'s Camp";

        newOwner.HomeChunkX = ChunkX;
        newOwner.HomeChunkY = ChunkY;
        newOwner.HomeCampId = Id;

        if (newOwner.CurrentProject != null &&
            (newOwner.CurrentProject.TargetChunkX != ChunkX || newOwner.CurrentProject.TargetChunkY != ChunkY))
        {
            newOwner.CurrentProject = null;
        }

        RecalculateMetrics();
        SimulationLog.Add("CAMP", $"{leader?.Name ?? "Survivors"}'s party claimed abandoned camp '{oldName}' at [{ChunkX}, {ChunkY}] (now {Name}, {Structures.Count} structure(s), {Storage.Count} item(s))!", currentTick);
    }
    /// <summary>
    /// Označí tábor jako opuštěný (všichni majitelé zemřeli).
    /// </summary>
    public void MarkAbandoned(int currentTick)
    {
        if (IsAbandoned) return;

        IsAbandoned = true;
        AbandonedAtTick = currentTick;
        OwnerPartyId = Guid.Empty;
        Roster.Clear();
        AssignWorkersToStructures(null);

        SimulationLog.Add("CAMP", $"{Name} at [{ChunkX}, {ChunkY}] has been abandoned.", currentTick);
    }

    /// <summary>
    /// Opuštěné budovy postupně chátrají, dokud je někdo neobsadí a neopraví.
    /// </summary>
    public void ProcessAbandonedDecay(int currentTick)
    {
        if (!IsAbandoned || currentTick % 10 != 0) return;

        for (int i = Structures.Count - 1; i >= 0; i--)
        {
            Structures[i].Integrity = Math.Max(0, Structures[i].Integrity - 3);
            if (Structures[i].Integrity == 0)
            {
                var bp = BlueprintDatabase.Get(Structures[i].BlueprintId);
                SimulationLog.Add("CAMP", $"{bp?.Name ?? Structures[i].BlueprintId} collapsed in abandoned {Name}.", currentTick);
                Structures.RemoveAt(i);
            }
        }

        RecalculateMetrics();
    }
    /// <summary>
    /// Vrátí true, pokud v táboře už stojí novější verze dané budovy (přímá nebo přes celý řetězec).
    /// </summary>
    public bool HasBetterReplacement(string blueprintId)
    {
        foreach (var s in Structures)
        {
            var cursor = BlueprintDatabase.Get(s.BlueprintId);
            int guard = 0;
            while (cursor != null && !string.IsNullOrEmpty(cursor.ReplacesStructureId) && guard++ < 10)
            {
                if (string.Equals(cursor.ReplacesStructureId, blueprintId, StringComparison.OrdinalIgnoreCase))
                    return true;

                cursor = BlueprintDatabase.Get(cursor.ReplacesStructureId);
            }
        }
        return false;
    }

    /// <summary>
    /// Ověří, zda lze budovu postavit (buď je volný slot, nebo jde o upgrade existující budovy).
    /// </summary>
    public bool CanBuildStructure(Blueprint bp, int factionSize)
    {
        if (HasStructure(bp.Id)) return false;
        if (HasBetterReplacement(bp.Id)) return false;

        bool isUpgrade = !string.IsNullOrEmpty(bp.ReplacesStructureId) && HasStructure(bp.ReplacesStructureId);
        if (isUpgrade) return true;

        return Structures.Count < GetMaxStructures(factionSize);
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

        bool needsFuel = GetLowFuelItemKey() != null;
        bool needsProducerInput = GetMissingProducerInputKey() != null;
        bool needsExpedition = projectNeedsMaterials || needsFuel || needsProducerInput || foodLow;

        int targetFarmers = foodLow
            ? Math.Max(1, (int)Math.Ceiling(totalFactionSize / 2.5))
            : Math.Max(1, totalFactionSize / 3);
        int targetCrafters = hasActiveProject && !projectNeedsMaterials ? Math.Max(2, totalFactionSize / 3) : 1;
        int targetLooters = needsExpedition
            ? (totalFactionSize >= 5 ? 2 : (totalFactionSize >= 3 ? 1 : 0))
            : 0;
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

        if (targetLooters > 0)
        {
            int alreadyLooters = Roster.Count(kv => kv.Value == CampRole.Looter && factionIds.Contains(kv.Key));
            int neededLooters = Math.Max(0, targetLooters - alreadyLooters);

            var pickedLooters = pool
                .Where(m => m.CanGoOnExpedition)
                .OrderByDescending(m => m.Skills.Scavenging * 3 + m.Skills.Combat)
                .Take(neededLooters)
                .ToList();

            foreach (var npc in pickedLooters)
            {
                Roster[npc.Id] = CampRole.Looter;
                pool.Remove(npc);
            }
        }

        AssignBest(CampRole.Guard, targetGuards, m => m.GetCombatPower() + m.Skills.Medicine * 4);

        foreach (var leftover in pool)
        {
            if (needsExpedition && leftover.Skills.Scavenging >= 4 && leftover.CanGoOnExpedition)
                Roster[leftover.Id] = CampRole.Looter;
            else if (leftover.Skills.Crafting >= 4) Roster[leftover.Id] = CampRole.Crafter;
            else if (leftover.Skills.Combat >= 4) Roster[leftover.Id] = CampRole.Guard;
            else Roster[leftover.Id] = CampRole.Farmer;
        }
    }
}