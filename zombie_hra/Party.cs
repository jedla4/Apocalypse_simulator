using System;
using System.Collections.Generic;
using System.Linq;
using zombie_hra.Behaviors;
using zombie_hra.Config;
using zombie_hra.Entity;
using zombie_hra.items;
using zombie_hra.map;

namespace zombie_hra
{
    public enum GovernanceType
    {
        Solo,
        Democracy,
        Autocracy
    }

    public enum PartyRole
    {
        Leader,  // Vůdce
        Member,  // Běžný, svobodný člen
        Slave    // Otrok / nosič
    }

    public class Party
    {
        public Guid Id { get; private set; }
        public List<NpcEntity> Members { get; private set; } = new List<NpcEntity>();
        public IPartyBehavior Behavior { get; private set; } = new NomadBehavior();

        // Navigace skupiny
        public bool HasDestination { get; private set; } = false;
        public int TargetChunkX { get; private set; }
        public int TargetChunkY { get; private set; }
        public int CurrentChunkX { get; set; }
        public int CurrentChunkY { get; set; }
        private Queue<(int X, int Y)> _visitedChunks = new Queue<(int X, int Y)>();

        // Politika, cíle, projekty a tábor
        public GovernanceType Governance { get; private set; } = GovernanceType.Solo;
        public HashSet<string> KnownBlueprints { get; set; } = new();
        public LongTermGoal LongTermGoal { get; set; } = new();
        public ShortTermGoal ShortTermGoal { get; set; } = new();
        public ActiveProject? CurrentProject { get; set; } = null;
        public int? HomeChunkX { get; set; } = null;
        public int? HomeChunkY { get; set; } = null;
        public Guid? HomeCampId { get; set; } = null;
        public Guid? ParentPartyId { get; set; } = null;

        public bool IsExpedition => Behavior is ExpeditionBehavior || ParentPartyId.HasValue;
        public bool IsSettled => HomeChunkX.HasValue && HomeChunkY.HasValue;
        public bool IsAtHome => IsSettled && CurrentChunkX == HomeChunkX && CurrentChunkY == HomeChunkY;


        public bool IsCaravan => Behavior is TradeCaravanBehavior;
        public bool IsRaider => Behavior is RaiderBehavior;
        public string DetachmentType => IsCaravan ? "Caravan" : IsRaider ? "Raider" : IsExpedition ? "Expedition" : "Main";

        // Souhrnná nosnost celé skupiny
        public double TotalCarryWeight => Members.Where(m => m.CurrentState != EntityState.Dead).Sum(m => m.CurrentCarryWeight);
        public double TotalMaxCarryWeight => Members.Where(m => m.CurrentState != EntityState.Dead).Sum(m => m.MaxCarryWeight);
        public bool IsNearlyOverloaded => TotalMaxCarryWeight > 0 && (TotalCarryWeight / TotalMaxCarryWeight) >= 0.85;

        public Party(NpcEntity founder)
        {
            Id = Guid.NewGuid();
            Members.Add(founder);

            CurrentChunkX = founder.ChunkX;
            CurrentChunkY = founder.ChunkY;
        }

        public void SetBehavior(IPartyBehavior behavior)
        {
            Behavior = behavior;
        }

        private void SyncBehavior(List<NpcEntity> alive, List<Party>? allParties)
        {
            if (ParentPartyId.HasValue)
            {
                if (Behavior is not ExpeditionBehavior && Behavior is not TradeCaravanBehavior && Behavior is not RaiderBehavior)
                    Behavior = new ExpeditionBehavior();
                return;
            }

            bool hasExpeditionOut = allParties != null &&
                allParties.Any(p => p.ParentPartyId == Id && p.Members.Any(m => m.CurrentState != EntityState.Dead));

            bool shouldBeGarrison = IsAtHome && (hasExpeditionOut || alive.Count >= 3);

            if (shouldBeGarrison)
            {
                if (Behavior is not GarrisonBehavior)
                    Behavior = new GarrisonBehavior();
            }
            else if (Behavior is not NomadBehavior)
            {
                Behavior = new NomadBehavior();
            }
        }

        // --- HLAVNÍ TAH A TAKTICKÉ ROZHODOVÁNÍ ---

        public void UpdateShortTermGoal(int currentTick, List<Party>? allParties = null, WorldMap? map = null)
        {
            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count == 0) return;

            SyncBehavior(alive, allParties);

            // Společná pojistka pro všechny režimy: prchající skupině nepřepisujeme cíl útěku
            if (alive.Any(m => m.CurrentState == EntityState.Fleeing))
            {
                if (HasDestination && (TargetChunkX != CurrentChunkX || TargetChunkY != CurrentChunkY))
                {
                    ShortTermGoal = new ShortTermGoal
                    {
                        Type = ShortTermGoalType.Explore,
                        DisplayText = $"Moving away to [{TargetChunkX}, {TargetChunkY}]"
                    };
                    return;
                }

                foreach (var m in alive.Where(m => m.CurrentState == EntityState.Fleeing))
                    m.CurrentState = EntityState.Exploring;
            }

            Behavior.UpdateShortTermGoal(this, currentTick, allParties, map);
        }

        public void ProcessTick(WorldMap map, int globalTick)
        {
            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count == 0) return;

            // 1. Osobní potřeby členů (hlad, zranění, jídlo z batohu...)
            foreach (var member in alive)
            {
                member.ProcessPersonalTick(map, this, globalTick);
            }

            if (Members.All(m => m.CurrentState == EntityState.Dead))
            {
                UpdatePartyStructure();
                return;
            }

            // 2. Pokud někdo bojuje, skupina tento tah stojí
            if (Members.Any(m => m.CurrentState == EntityState.Confrontation))
            {
                UpdatePartyStructure();
                return;
            }

            var currentChunk = map.GetChunk(CurrentChunkX, CurrentChunkY);

            // 3. Práce na velkém projektu (skupina stojí na staveništi a staví)
            if (ShortTermGoal.Type == ShortTermGoalType.WorkOnProject && CurrentProject != null && currentChunk != null)
            {
                var bp = BlueprintDatabase.Get(CurrentProject.BlueprintId);
                if (bp != null)
                {
                    AdvanceProjectWork(bp, currentChunk, globalTick);
                }

                if (Behavior.CanUseHomeStorage)
                    InteractWithHomeStorage(currentChunk);

                UpdatePartyStructure();
                return;
            }

            // 4. Rozhodování o cíli cesty (delegováno na aktuální Behavior)
            bool hasTacticalDestination =
                ShortTermGoal.Type == ShortTermGoalType.TravelToProject ||
                ShortTermGoal.Type == ShortTermGoalType.MoveToTargetParty ||
                ShortTermGoal.Type == ShortTermGoalType.ReturnToCamp ||
                ShortTermGoal.Type == ShortTermGoalType.GuardCamp ||
                ShortTermGoal.Type == ShortTermGoalType.TradeAtCamp ||
                ShortTermGoal.Type == ShortTermGoalType.RaidCamp;

            if (!hasTacticalDestination)
            {
                Behavior.DecideDestination(this, map);
            }

            // 5. Pohyb svázaný s globálním taktem simulace
            if (HasDestination && globalTick % SimulationConfig.TicksPerChunkMove == 0)
            {
                MoveGroup();
                currentChunk = map.GetChunk(CurrentChunkX, CurrentChunkY);
            }

            // 6. Lokální sběr surovin a rychlý crafting
            if (currentChunk != null &&
                (ShortTermGoal.Type == ShortTermGoalType.GatherMaterial || ShortTermGoal.Type == ShortTermGoalType.Explore))
            {
                TryScavengeMaterials(currentChunk, globalTick);
            }

            TryQuickCraft(currentChunk, globalTick);


            // 7. Práce se staveništěm a domácím skladem
            if (CurrentProject != null && currentChunk != null &&
                CurrentChunkX == CurrentProject.TargetChunkX && CurrentChunkY == CurrentProject.TargetChunkY)
            {
                var bp = BlueprintDatabase.Get(CurrentProject.BlueprintId);
                if (bp != null)
                {
                    DeliverMaterialsToProject(bp, currentChunk);
                }
            }

            if (IsAtHome && Behavior.CanUseHomeStorage)
            {
                InteractWithHomeStorage(currentChunk);
            }

            UpdatePartyStructure();
        }
        public Party? TrySpawnCaravan(WorldMap map, List<Party> allParties, int currentTick)
        {
            const int caravanCooldownTicks = 25;

            if (!IsSettled || IsExpedition || !IsAtHome) return null;
            if (Governance == GovernanceType.Autocracy && LongTermGoal.Type == LongTermGoalType.RaidAndDominate) return null;

            if (allParties.Any(p => p.ParentPartyId == Id && p.Members.Any(m => m.CurrentState != EntityState.Dead)))
                return null;

            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count < 4) return null;

            var homeChunk = map.GetChunk(CurrentChunkX, CurrentChunkY);
            var homeCamp = homeChunk?.Camp;
            if (homeCamp == null || homeCamp.Storage.Count < 6) return null;

            // 1. Cooldown, aby tábor neposílal karavany každý tah
            if (currentTick - homeCamp.LastCaravanTick < caravanCooldownTicks) return null;

            // 2. Zjistíme konkrétní důvod pro obchod (projekt, palivo nebo hlad)
            string? wantedKey = null;
            if (CurrentProject != null)
            {
                var bp = BlueprintDatabase.Get(CurrentProject.BlueprintId);
                var missing = bp != null ? CurrentProject.GetMissingMaterials(bp) : null;
                if (missing != null && missing.Count > 0)
                    wantedKey = missing.OrderByDescending(kv => kv.Value).First().Key;
            }

            wantedKey ??= homeCamp.GetLowFuelItemKey();

            int foodReserve = alive.Count * 2;
            bool needsFood = homeCamp.Storage.Count(i => i.Category == ItemCategory.Food) < foodReserve;

            // Pokud tábor nic konkrétního nepotřebuje, karavanu nevysílá
            if (wantedKey == null && !needsFood) return null;

            // Ověříme, že máme ve skladu vůbec co nabídnout k výměně
            bool hasTradableGoods = homeCamp.Storage.Any(item =>
                (wantedKey == null || !string.Equals(item.ItemKey, wantedKey, StringComparison.OrdinalIgnoreCase)) &&
                (item.Category != ItemCategory.Food || homeCamp.Storage.Count(x => x.Category == ItemCategory.Food) > foodReserve));

            if (!hasTradableGoods) return null;

            // 3. Najdeme nejbližší ŽIVÝ a osídlený cizí tábor, který má to, co potřebujeme
            Camp? targetCamp = null;
            int bestDist = int.MaxValue;

            for (int x = 0; x < WorldMap.MAP_SIZE; x++)
            {
                for (int y = 0; y < WorldMap.MAP_SIZE; y++)
                {
                    var c = map.Chunks[x, y].Camp;
                    if (c == null || c.Id == HomeCampId || c.Storage.Count < 2) continue;

                    // V táboře musí žít jeho majitelé a být doma (ne zaniklý tábor duchů)
                    var targetOwner = allParties.FirstOrDefault(p => p.Id == c.OwnerPartyId);
                    bool hasLivingResidentsAtHome = targetOwner != null
                        && targetOwner.IsAtHome
                        && targetOwner.Members.Any(m => m.CurrentState != EntityState.Dead);

                    if (!hasLivingResidentsAtHome) continue;

                    // Neposíláme karavanu do agresivní autokracie
                    if (targetOwner!.Governance == GovernanceType.Autocracy &&
                        targetOwner.LongTermGoal.Type == LongTermGoalType.RaidAndDominate)
                        continue;

                    if (wantedKey != null)
                    {
                        bool hasWanted = c.Storage.Any(i => string.Equals(i.ItemKey, wantedKey, StringComparison.OrdinalIgnoreCase));
                        if (!hasWanted) continue;
                    }
                    else if (needsFood)
                    {
                        int targetPop = targetOwner.Members.Count(m => m.CurrentState != EntityState.Dead);
                        int targetFood = c.Storage.Count(i => i.Category == ItemCategory.Food);
                        if (targetFood <= targetPop * 2) continue;
                    }

                    int dist = Math.Abs(x - CurrentChunkX) + Math.Abs(y - CurrentChunkY);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        targetCamp = c;
                    }
                }
            }

            if (targetCamp == null) return null;

            // 4. Výběr obchodníků
            var traders = alive
                .Where(m => m.CanGoOnExpedition && m.Role != PartyRole.Slave)
                .OrderByDescending(m => m.Skills.Charisma * 3 + m.Skills.Scavenging)
                .Take(alive.Count >= 6 ? 2 : 1)
                .ToList();

            if (traders.Count == 0 || alive.Count - traders.Count < 2) return null;

            // Nabalíme svačinu + přebytečné zboží na obchod (max 4 ks)
            foreach (var t in traders)
            {
                while (t.Inventory.Count(i => i.Category == ItemCategory.Food) < 2)
                {
                    var ration = homeCamp.Storage.OfType<FoodItem>().Where(f => !f.IsSpoiled).OrderByDescending(f => f.ExpirationTime).FirstOrDefault();
                    if (ration == null || !t.TryAddItem(ration)) break;
                    homeCamp.Storage.Remove(ration);
                }

                int loadedGoods = 0;
                for (int i = homeCamp.Storage.Count - 1; i >= 0 && loadedGoods < 4; i--)
                {
                    var item = homeCamp.Storage[i];
                    if (wantedKey != null && string.Equals(item.ItemKey, wantedKey, StringComparison.OrdinalIgnoreCase)) continue;
                    if (item.Category == ItemCategory.Food && homeCamp.Storage.Count(x => x.Category == ItemCategory.Food) <= foodReserve) continue;

                    if (t.TryAddItem(item))
                    {
                        homeCamp.Storage.RemoveAt(i);
                        loadedGoods++;
                    }
                }
            }

            homeCamp.LastCaravanTick = currentTick;

            var caravan = new Party(traders[0])
            {
                CurrentChunkX = CurrentChunkX,
                CurrentChunkY = CurrentChunkY,
                HomeChunkX = HomeChunkX,
                HomeChunkY = HomeChunkY,
                HomeCampId = HomeCampId,
                ParentPartyId = Id,
                KnownBlueprints = new HashSet<string>(KnownBlueprints)
            };
            caravan.SetBehavior(new TradeCaravanBehavior(targetCamp.ChunkX, targetCamp.ChunkY, wantedKey));

            Members.Remove(traders[0]);
            for (int i = 1; i < traders.Count; i++)
            {
                Members.Remove(traders[i]);
                caravan.Members.Add(traders[i]);
            }

            caravan.UpdatePartyStructure();
            string names = string.Join(", ", traders.Select(t => t.Name));
            SimulationLog.Add("TRADE", $"{homeCamp.Name} dispatched a trade caravan ({names}) to {targetCamp.Name} for {(wantedKey ?? "food")}.", currentTick);
            return caravan;
        }

        public Party? TrySpawnRaiders(WorldMap map, List<Party> allParties, int currentTick)
        {
            const int raidCooldownTicks = 30;

            if (!IsSettled || IsExpedition || !IsAtHome) return null;

            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count < 4) return null;

            var leader = alive.FirstOrDefault(m => m.Role == PartyRole.Leader) ?? alive.First();
            bool isAggressiveCamp = Governance == GovernanceType.Autocracy
                || LongTermGoal.Type == LongTermGoalType.RaidAndDominate
                || leader.HasTrait(NpcTrait.Ruthless);

            if (!isAggressiveCamp) return null;

            if (allParties.Any(p => p.ParentPartyId == Id && p.Members.Any(m => m.CurrentState != EntityState.Dead)))
                return null;

            var homeCamp = map.GetChunk(CurrentChunkX, CurrentChunkY)?.Camp;
            if (homeCamp == null) return null;

            if (currentTick - homeCamp.LastRaidTick < raidCooldownTicks) return null;

            Camp? targetCamp = null;
            int bestDist = int.MaxValue;

            for (int x = 0; x < WorldMap.MAP_SIZE; x++)
            {
                for (int y = 0; y < WorldMap.MAP_SIZE; y++)
                {
                    var c = map.Chunks[x, y].Camp;
                    if (c == null || c.Id == HomeCampId || c.Storage.Count < 3) continue;

                    int dist = Math.Abs(x - CurrentChunkX) + Math.Abs(y - CurrentChunkY);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        targetCamp = c;
                    }
                }
            }

            if (targetCamp == null) return null;

            int raidSize = Math.Min(3, Math.Max(2, alive.Count / 2));
            if (alive.Count - raidSize < 2) raidSize = alive.Count - 2;
            if (raidSize < 1) return null;

            var raiders = alive
                .Where(m => m.CanGoOnExpedition && m.Role != PartyRole.Slave)
                .OrderByDescending(m => m.GetCombatPower())
                .Take(raidSize)
                .ToList();

            if (raiders.Count == 0) return null;

            foreach (var r in raiders)
            {
                while (r.Inventory.Count(i => i.Category == ItemCategory.Food) < 2)
                {
                    var ration = homeCamp.Storage.OfType<FoodItem>().Where(f => !f.IsSpoiled).OrderByDescending(f => f.ExpirationTime).FirstOrDefault();
                    if (ration == null || !r.TryAddItem(ration)) break;
                    homeCamp.Storage.Remove(ration);
                }
            }

            homeCamp.LastRaidTick = currentTick;

            var raidParty = new Party(raiders[0])
            {
                CurrentChunkX = CurrentChunkX,
                CurrentChunkY = CurrentChunkY,
                HomeChunkX = HomeChunkX,
                HomeChunkY = HomeChunkY,
                HomeCampId = HomeCampId,
                ParentPartyId = Id,
                KnownBlueprints = new HashSet<string>(KnownBlueprints)
            };
            raidParty.SetBehavior(new RaiderBehavior(targetCamp.ChunkX, targetCamp.ChunkY));

            Members.Remove(raiders[0]);
            for (int i = 1; i < raiders.Count; i++)
            {
                Members.Remove(raiders[i]);
                raidParty.Members.Add(raiders[i]);
            }

            raidParty.UpdatePartyStructure();
            string names = string.Join(", ", raiders.Select(r => r.Name));
            SimulationLog.Add("COMBAT", $"{homeCamp.Name} launched a raiding party ({names}) against {targetCamp.Name}!", currentTick);
            return raidParty;
        }

        public void AbsorbExpedition(Party expedition, MapChunk homeChunk, int currentTick)
        {
            var returning = expedition.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();

            if (homeChunk.Camp != null)
            {
                if (expedition.IsCaravan) homeChunk.Camp.LastCaravanTick = currentTick;
                else if (expedition.IsRaider) homeChunk.Camp.LastRaidTick = currentTick;
                else homeChunk.Camp.LastScoutExpeditionTick = currentTick;
            }

            int beforeBpCount = KnownBlueprints.Count;
            foreach (var bpId in expedition.KnownBlueprints)
                KnownBlueprints.Add(bpId);

            if (KnownBlueprints.Count > beforeBpCount && CurrentProject == null)
                LongTermGoal.ExpiresAtTick = currentTick;

            if (expedition.IsRaider && homeChunk.Camp != null)
                homeChunk.Camp.LastRaidTick = currentTick;

            foreach (var bpId in expedition.KnownBlueprints)
                KnownBlueprints.Add(bpId);

            foreach (var m in returning)
            {
                Members.Add(m);
                m.AddMemory(currentTick, "EXPEDITION", "Returned safely to camp with supplies.");
            }

            expedition.Members.Clear();

            if (CurrentProject != null && homeChunk.Camp != null)
            {
                var bp = BlueprintDatabase.Get(CurrentProject.BlueprintId);
                if (bp != null) DeliverMaterialsToProject(bp, homeChunk);
            }

            InteractWithHomeStorage(homeChunk);
            UpdatePartyStructure();

            SimulationLog.Add("CAMP", $"Expedition ({returning.Count} member(s)) returned safely to [{CurrentChunkX}, {CurrentChunkY}].", currentTick);
        }

        // --- SPRÁVA ČLENŮ A TÁBORA ---

        public void AddMember(NpcEntity member)
        {
            Members.Add(member);
            UpdatePartyStructure();
        }

        public void RemoveMember(NpcEntity member)
        {
            Members.Remove(member);
            UpdatePartyStructure();
        }

        public Camp? SettleHere(WorldMap map, int currentTick)
        {
            var chunk = map.GetChunk(CurrentChunkX, CurrentChunkY);
            if (chunk == null || chunk.Type == ChunkType.Water) return null;

            // Pokud na políčku už stojí cizí aktivní tábor, nemůžeme se tu usadit
            if (chunk.Camp != null && chunk.Camp.Id != HomeCampId)
            {
                if (chunk.Camp.IsAbandoned)
                {
                    chunk.Camp.ClaimBy(this, currentTick);
                    return chunk.Camp;
                }
                return null;
            }

            var leader = Members.FirstOrDefault(m => m.CurrentState != EntityState.Dead);
            string campName = leader != null ? $"{leader.Name}'s Camp" : $"Camp [{CurrentChunkX},{CurrentChunkY}]";

            if (chunk.Camp == null)
            {
                chunk.Camp = new Camp(campName, CurrentChunkX, CurrentChunkY, Id, currentTick);
                SimulationLog.Add("CAMP", $"{campName} was established at [{CurrentChunkX}, {CurrentChunkY}].", currentTick);
            }

            HomeChunkX = CurrentChunkX;
            HomeChunkY = CurrentChunkY;
            HomeCampId = chunk.Camp.Id;
            return chunk.Camp;
        }
        public void HandleAbandonedCampInteraction(MapChunk chunk, int currentTick)
        {
            var camp = chunk.Camp;
            if (camp == null || !camp.IsAbandoned) return;

            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count == 0) return;

            // 1. Neusazení kočovníci (hlavní skupina, ne výprava) tábor rovnou převezmou
            if (!IsSettled && !IsExpedition)
            {
                camp.ClaimBy(this, currentTick);
                foreach (var m in alive)
                {
                    m.Stats.Despair = Math.Max(0, m.Stats.Despair - 15);
                    m.AddMemory(currentTick, "CAMP", $"We moved into an abandoned camp at [{camp.ChunkX}, {camp.ChunkY}].");
                }
                InteractWithHomeStorage(chunk);
                return;
            }

            // 2. Výprava nebo cizí usazená skupina vyrabuje opuštěný sklad
            if (camp.Storage.Count == 0) return;

            int looted = 0;
            for (int i = camp.Storage.Count - 1; i >= 0 && looted < 5; i--)
            {
                var item = camp.Storage[i];
                var carrier = alive.OrderByDescending(m => m.RemainingCarryWeight).FirstOrDefault(m => m.TryAddItem(item));
                if (carrier != null)
                {
                    camp.Storage.RemoveAt(i);
                    looted++;
                }
            }

            if (looted > 0)
            {
                SimulationLog.Add("CAMP", $"{alive.First().Name}'s party salvaged {looted} item(s) from abandoned {camp.Name}.", currentTick);
            }
        }

        public Party? TrySpawnExpedition(WorldMap map, List<Party> allParties, int currentTick)
        {
            const int scoutCooldownTicks = 25;

            if (!IsSettled || IsExpedition || !IsAtHome) return null;

            if (allParties.Any(p => p.ParentPartyId == Id && p.Members.Any(m => m.CurrentState != EntityState.Dead)))
                return null;

            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count < 3) return null;

            var homeChunk = map.GetChunk(CurrentChunkX, CurrentChunkY);
            if (homeChunk?.Camp == null) return null;

            var camp = homeChunk.Camp;
            string? targetMaterial = null;

            // 1. Nízká rezerva paliva pro generátor má přednost před stavbou
            targetMaterial = camp.GetLowFuelItemKey();
            if (targetMaterial == null && CurrentProject != null)
            {
                var bp = BlueprintDatabase.Get(CurrentProject.BlueprintId);
                var missing = bp != null ? CurrentProject.GetMissingMaterials(bp) : null;
                if (missing != null && missing.Count > 0)
                    targetMaterial = missing.OrderByDescending(kv => kv.Value).First().Key;
            }
            targetMaterial ??= camp.GetMissingProducerInputKey();

            // 3. Chybějící vstupní surovina pro produkční budovy (např. dřevo pro udírnu)
            targetMaterial ??= camp.GetMissingProducerInputKey();

            // 4. Nedostatek jídla ve skladu
            int campFood = camp.Storage.Count(i => i.Category == ItemCategory.Food);
            bool lowFood = campFood < alive.Count * 2;

            // 5. Mírové průzkumné výpravy (jen u větších táborů 5+ lidí a po cooldownu)
            bool seekingBlueprints = false;
            bool isPeacetimeScout = false;
            string missionLabel = targetMaterial ?? "supplies";

            if (targetMaterial == null && !lowFood)
            {
                if (alive.Count < 5 || currentTick - camp.LastScoutExpeditionTick < scoutCooldownTicks)
                    return null;

                bool hasUnknownBlueprints = BlueprintDatabase.GetAll()
                    .Any(bp => bp.Category != BlueprintCategory.Component && !KnownBlueprints.Contains(bp.Id));

                int medCount = camp.Storage.Count(i => i.Category == ItemCategory.Medical);
                bool needsGearOrMeds = medCount < 3 || alive.Any(m =>
                    m.Role != PartyRole.Slave &&
                    ((m.EquippedWeapon?.DamageBonus ?? 0) < 15 || m.EquippedArmor == null || m.EquippedBackpack == null));

                if (hasUnknownBlueprints)
                {
                    seekingBlueprints = true;
                    isPeacetimeScout = true;
                    missionLabel = "unknown blueprints";
                }
                else if (needsGearOrMeds)
                {
                    isPeacetimeScout = true;
                    missionLabel = "medical supplies & gear";
                }
                else
                {
                    return null;
                }
            }

            InteractWithHomeStorage(homeChunk);

            List<NpcEntity> scouts;
            if (isPeacetimeScout)
            {
                // Mírová výprava nedrží lidi zbytečně v roli Looter -> vybere 1–2 nejlepší průzkumníky, doma nechá min. 3 lidi
                int scoutCount = alive.Count >= 7 ? 2 : 1;
                scouts = alive
                    .Where(m => m.CanGoOnExpedition && m.Role != PartyRole.Slave)
                    .OrderByDescending(m => m.Skills.Scavenging * 3 + m.Skills.Combat)
                    .Take(scoutCount)
                    .ToList();

                if (scouts.Count == 0 || alive.Count - scouts.Count < 3) return null;
                camp.LastScoutExpeditionTick = currentTick;
            }
            else
            {
                scouts = camp.GetMembersByRole(this, CampRole.Looter)
                    .Where(m => m.CanGoOnExpedition)
                    .ToList();

                if (scouts.Count == 0)
                {
                    camp.ReassignRoles(this, allParties);
                    scouts = camp.GetMembersByRole(this, CampRole.Looter)
                        .Where(m => m.CanGoOnExpedition)
                        .ToList();
                }

                if (scouts.Count == 0 || alive.Count - scouts.Count < 1) return null;
            }

            foreach (var scout in scouts)
            {
                while (scout.Inventory.Count(i => i.Category == ItemCategory.Food) < 2)
                {
                    var ration = camp.Storage
                        .OfType<FoodItem>()
                        .Where(f => !f.IsSpoiled)
                        .OrderByDescending(f => f.ExpirationTime)
                        .FirstOrDefault();

                    if (ration == null || !scout.TryAddItem(ration)) break;
                    camp.Storage.Remove(ration);
                }
            }

            var expedition = new Party(scouts[0])
            {
                CurrentChunkX = CurrentChunkX,
                CurrentChunkY = CurrentChunkY,
                HomeChunkX = HomeChunkX,
                HomeChunkY = HomeChunkY,
                HomeCampId = HomeCampId,
                ParentPartyId = Id,
                KnownBlueprints = new HashSet<string>(KnownBlueprints)
            };
            expedition.SetBehavior(new ExpeditionBehavior(currentTick, seekingBlueprints, KnownBlueprints.Count));

            Members.Remove(scouts[0]);
            for (int i = 1; i < scouts.Count; i++)
            {
                Members.Remove(scouts[i]);
                expedition.Members.Add(scouts[i]);
            }

            expedition.UpdatePartyStructure();

            expedition.ShortTermGoal = targetMaterial != null
                ? new ShortTermGoal
                {
                    Type = ShortTermGoalType.GatherMaterial,
                    TargetItemKey = targetMaterial,
                    DisplayText = $"Expedition: Gathering {targetMaterial}"
                }
                : new ShortTermGoal
                {
                    Type = ShortTermGoalType.Explore,
                    DisplayText = seekingBlueprints
                        ? "Expedition: Searching cities for blueprints"
                        : $"Expedition: Scavenging {missionLabel}"
                };

            string names = string.Join(", ", scouts.Select(s => s.Name));
            SimulationLog.Add("CAMP", $"{camp.Name} sent an expedition ({names}) to search for {missionLabel}.", currentTick);
            return expedition;
        }

        public void InteractWithHomeStorage(MapChunk? homeChunk)
        {
            if (!IsAtHome || homeChunk?.Camp == null) return;

            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();

            foreach (var m in alive)
            {
                // Pokud je ve skladu lepší batoh, než má postava na zádech, vezme si ho
                var bestStoredPack = homeChunk.Camp.Storage
                    .OfType<BackpackItem>()
                    .Where(b => !b.IsBroken)
                    .OrderByDescending(b => b.CarryCapacityBonus)
                    .FirstOrDefault();

                if (bestStoredPack != null &&
                    (m.EquippedBackpack == null || m.EquippedBackpack.IsBroken || bestStoredPack.CarryCapacityBonus > m.EquippedBackpack.CarryCapacityBonus))
                {
                    homeChunk.Camp.Storage.Remove(bestStoredPack);
                    m.Inventory.Add(bestStoredPack);
                    m.EvaluateAndEquipBestGear();
                }

                int keptFood = 0;
                int keptMed = 0;

                for (int i = m.Inventory.Count - 1; i >= 0; i--)
                {
                    var item = m.Inventory[i];

                    bool shouldStore =
                        item.Category == ItemCategory.Material ||
                        item.Category == ItemCategory.Weapon ||
                        item.Category == ItemCategory.Armor ||
                        item is BackpackItem ||
                        (item.Category == ItemCategory.Food && ++keptFood > 2) ||
                        (item.Category == ItemCategory.Medical && ++keptMed > 1);

                    if (shouldStore)
                    {
                        homeChunk.Camp.Storage.Add(item);
                        m.Inventory.RemoveAt(i);
                    }
                }
            }

            // Jídlo ze skladu nejdřív rozdělíme nejhladovějším členům
            foreach (var m in alive.OrderBy(x => x.Stats.Satiety))
            {
                if (m.Stats.Satiety <= SimulationConfig.AutoEatSatietyThreshold &&
                    !m.Inventory.Any(i => i.Category == ItemCategory.Food))
                {
                    var food = homeChunk.Camp.Storage
                        .OfType<FoodItem>()
                        .Where(f => !f.IsSpoiled)
                        .OrderBy(f => f.ExpirationTime)
                        .FirstOrDefault();

                    if (food != null && m.TryAddItem(food))
                    {
                        homeChunk.Camp.Storage.Remove(food);
                    }
                }
            }
        }

        // --- NAVIGACE ---

        public void SetDestination(int targetX, int targetY)
        {
            TargetChunkX = targetX;
            TargetChunkY = targetY;
            HasDestination = true;
        }

        public void CancelDestination()
        {
            HasDestination = false;
        }

        internal void FindAndSetNearestChunk(WorldMap map, ChunkType targetType, bool excludeHomeChunk = false)
        {
            int bestX = -1;
            int bestY = -1;
            int shortestDistance = int.MaxValue;

            for (int x = 0; x < SimulationConfig.MapSize; x++)
            {
                for (int y = 0; y < SimulationConfig.MapSize; y++)
                {
                    if (map.Chunks[x, y]?.Type == targetType)
                    {
                        if (_visitedChunks.Contains((x, y))) continue;
                        if (excludeHomeChunk && HomeChunkX == x && HomeChunkY == y) continue;

                        int distance = Math.Abs(CurrentChunkX - x) + Math.Abs(CurrentChunkY - y);
                        if (distance > 0 && distance < shortestDistance)
                        {
                            shortestDistance = distance;
                            bestX = x;
                            bestY = y;
                        }
                    }
                }
            }

            if (bestX != -1 && bestY != -1)
            {
                SetDestination(bestX, bestY);
            }
            else if (_visitedChunks.Count > 0)
            {
                _visitedChunks.Clear();
                FindAndSetNearestChunk(map, targetType, excludeHomeChunk);
            }
        }

        private void MoveGroup()
        {
            int diffX = TargetChunkX - CurrentChunkX;
            int diffY = TargetChunkY - CurrentChunkY;

            if (diffX == 0 && diffY == 0)
            {
                HasDestination = false;
                foreach (var member in Members.Where(m => m.CurrentState == EntityState.Fleeing))
                {
                    member.CurrentState = EntityState.Exploring;
                }
                return;
            }

            if (!_visitedChunks.Contains((CurrentChunkX, CurrentChunkY)))
            {
                _visitedChunks.Enqueue((CurrentChunkX, CurrentChunkY));
                if (_visitedChunks.Count > SimulationConfig.VisitedChunksMemoryLimit)
                    _visitedChunks.Dequeue();
            }

            if (diffX != 0) CurrentChunkX += Math.Sign(diffX);
            else if (diffY != 0) CurrentChunkY += Math.Sign(diffY);

            foreach (var member in Members.Where(m => m.CurrentState != EntityState.Dead))
            {
                member.ChunkX = CurrentChunkX;
                member.ChunkY = CurrentChunkY;
                member.FullPathHistory.Add((CurrentChunkX, CurrentChunkY));

                double loadRatio = member.MaxCarryWeight > 0 ? member.CurrentCarryWeight / member.MaxCarryWeight : 0;
                if (loadRatio >= 0.80)
                {
                    member.Stats.Satiety = Math.Max(0, member.Stats.Satiety - 3);
                }
            }

            if (CurrentChunkX == TargetChunkX && CurrentChunkY == TargetChunkY)
            {
                HasDestination = false;
                foreach (var member in Members.Where(m => m.CurrentState == EntityState.Fleeing))
                {
                    member.CurrentState = EntityState.Exploring;
                }
            }
        }

        internal Party? FindTargetParty(List<Party> allParties)
        {
            return allParties
                .Where(p => !IsSameFactionAs(p)
                    && p.Members.Any(m => m.CurrentState != EntityState.Dead)
                    && !p.Members.Any(m => m.CurrentState == EntityState.Fleeing))
                .OrderBy(p => Math.Abs(p.CurrentChunkX - CurrentChunkX) + Math.Abs(p.CurrentChunkY - CurrentChunkY))
                .FirstOrDefault();
        }

        public bool IsSameFactionAs(Party other)
        {
            if (other == this) return true;
            if (ParentPartyId == other.Id || other.ParentPartyId == Id) return true;
            if (HomeCampId.HasValue && HomeCampId == other.HomeCampId) return true;
            return false;
        }

        internal static ChunkType GetPreferredBiomeForMaterial(string itemKey)
        {
            return MaterialDatabase.GetPreferredBiome(itemKey);
        }

        // --- SBĚR, CRAFTING A PROJEKTY ---

        private void TryScavengeMaterials(MapChunk currentChunk, int globalTick)
        {
            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count == 0) return;

            int bestScavenging = alive.Max(m => m.Skills.Scavenging);

            if (currentChunk.Type == ChunkType.City || currentChunk.Type == ChunkType.Town)
            {
                TryDiscoverBlueprint(currentChunk.Type, alive, bestScavenging, globalTick);
            }

            int chance = ShortTermGoal.Type == ShortTermGoalType.GatherMaterial
                ? 35 + (bestScavenging * 8)
                : 15 + (bestScavenging * 5);

            if (Random.Shared.Next(100) >= chance) return;

            string biomeName = currentChunk.Type.ToString();
            string? wantedKey = ShortTermGoal.Type == ShortTermGoalType.GatherMaterial
                ? ShortTermGoal.TargetItemKey
                : null;

            var found = MaterialLootTable.RollMaterial(biomeName, Random.Shared, wantedKey);

            HashSet<string>? neededKeys = null;
            if (CurrentProject != null)
            {
                var bp = BlueprintDatabase.Get(CurrentProject.BlueprintId);
                if (bp != null)
                    neededKeys = CurrentProject.GetMissingMaterials(bp).Keys.ToHashSet();
            }

            alive
                .OrderByDescending(m => m.RemainingCarryWeight)
                .FirstOrDefault(m => m.TryAddItem(found, neededKeys));
        }

        private void TryDiscoverBlueprint(ChunkType chunkType, List<NpcEntity> alive, int bestScavenging, int globalTick)
        {
            int discoverChance = chunkType == ChunkType.City
                ? 8 + (bestScavenging * 2)
                : 4 + bestScavenging;

            if (Random.Shared.Next(100) >= discoverChance) return;

            // Objevují se QuickCraft a Structure recepty; high-tech plány (skill 4+) jen ve velkém městě
            var unknown = BlueprintDatabase.GetAll()
                .Where(bp => bp.Category != BlueprintCategory.Component)
                .Where(bp => !KnownBlueprints.Contains(bp.Id))
                .Where(bp => chunkType == ChunkType.City || bp.MinCraftingSkill < 4)
                .ToList();

            if (unknown.Count == 0) return;

            var foundBp = unknown[Random.Shared.Next(unknown.Count)];
            KnownBlueprints.Add(foundBp.Id);

            var finder = alive.OrderByDescending(m => m.Skills.Scavenging).First();
            SimulationLog.Add("DISCOVERY", $"{finder.Name} found schematics for {foundBp.Name} in {chunkType} [{CurrentChunkX}, {CurrentChunkY}]!");

            foreach (var m in alive)
            {
                m.Stats.Despair = Math.Max(0, m.Stats.Despair - 5);
                m.AddMemory(globalTick, "BLUEPRINT", $"We recovered blueprints for {foundBp.Name}.");
            }

            if (CurrentProject == null && LongTermGoal.Type == LongTermGoalType.SurviveAndExplore)
            {
                LongTermGoal.ExpiresAtTick = globalTick;
            }
        }

        internal void DeliverMaterialsToProject(Blueprint bp, MapChunk? siteChunk)
        {
            var project = CurrentProject!;
            var missing = project.GetMissingMaterials(bp);
            int deliveredNow = 0;

            foreach (var member in Members.Where(m => m.CurrentState != EntityState.Dead))
            {
                for (int i = member.Inventory.Count - 1; i >= 0; i--)
                {
                    var item = member.Inventory[i];
                    if (missing.TryGetValue(item.ItemKey, out int needed) && needed > 0)
                    {
                        member.Inventory.RemoveAt(i);
                        project.DeliveredMaterials[item.ItemKey] = project.DeliveredMaterials.GetValueOrDefault(item.ItemKey, 0) + 1;
                        missing[item.ItemKey] = needed - 1;
                        deliveredNow++;
                    }
                }
            }

            if (siteChunk?.Camp != null)
            {
                for (int i = siteChunk.Camp.Storage.Count - 1; i >= 0; i--)
                {
                    var item = siteChunk.Camp.Storage[i];
                    if (missing.TryGetValue(item.ItemKey, out int needed) && needed > 0)
                    {
                        siteChunk.Camp.Storage.RemoveAt(i);
                        project.DeliveredMaterials[item.ItemKey] = project.DeliveredMaterials.GetValueOrDefault(item.ItemKey, 0) + 1;
                        missing[item.ItemKey] = needed - 1;
                        deliveredNow++;
                    }
                }
            }

            if (deliveredNow > 0)
            {
                var leader = Members.First(m => m.CurrentState != EntityState.Dead);
                SimulationLog.Add("PROJECT", $"{leader.Name}'s party delivered {deliveredNow} material(s) to {bp.Name} ({project.GetProgressPercent(bp)}%).");
            }
        }

        private void AdvanceProjectWork(Blueprint bp, MapChunk targetChunk, int currentTick)
        {
            var project = CurrentProject!;
            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count == 0) return;

            var crafters = targetChunk.Camp != null
                ? targetChunk.Camp.GetMembersByRole(this, CampRole.Crafter)
                : alive;

            var workers = crafters.Count > 0 ? crafters : alive;

            bool hasToolkit = alive.Any(m => m.Inventory.Any(i => i.ItemKey == "precision_toolkit"))
                           || (targetChunk.Camp?.Storage.Any(i => i.ItemKey == "precision_toolkit") ?? false);

            int workStep = workers.Sum(w => 1 + (w.Skills.Crafting >= 4 ? 1 : 0)) + (hasToolkit ? 1 : 0);
            project.WorkDone = Math.Min(bp.RequiredWorkTicks, project.WorkDone + workStep);

            if (project.IsCompleted(bp))
            {
                var leader = alive.First();
                bool wasUpgrade = bp.Category == BlueprintCategory.Structure
                    && !string.IsNullOrEmpty(bp.ReplacesStructureId)
                    && targetChunk.Camp != null
                    && targetChunk.Camp.HasStructure(bp.ReplacesStructureId);

                string oldName = wasUpgrade
                    ? (BlueprintDatabase.Get(bp.ReplacesStructureId!)?.Name ?? bp.ReplacesStructureId!)
                    : "";

                string logMsg = wasUpgrade
                    ? $"{leader.Name}'s party UPGRADED {oldName} to {bp.Name} at [{project.TargetChunkX}, {project.TargetChunkY}]!"
                    : $"{leader.Name}'s party COMPLETED {bp.Name} at [{project.TargetChunkX}, {project.TargetChunkY}]!";

                SimulationLog.Add("PROJECT", logMsg, currentTick);
                // ... zbytek metody zůstane stejný (AddStructure starou budovu automaticky vymaže)

                foreach (var m in alive)
                {
                    m.Stats.Despair = Math.Max(0, m.Stats.Despair - 20);
                    m.AddMemory(currentTick, "PROJECT_DONE", $"We finished building {bp.Name}.");
                }

                if (bp.Category == BlueprintCategory.Structure)
                {
                    targetChunk.Camp ??= new Camp($"{leader.Name}'s Camp", project.TargetChunkX, project.TargetChunkY, Id, currentTick);
                    targetChunk.Camp.AddStructure(bp.Id);

                    HomeChunkX = project.TargetChunkX;
                    HomeChunkY = project.TargetChunkY;
                    HomeCampId = targetChunk.Camp.Id;
                }

                CurrentProject = null;
                LongTermGoal = new LongTermGoal
                {
                    Type = LongTermGoalType.SurviveAndExplore,
                    Reason = $"Completed {bp.Name}, deciding next move.",
                    StartedAtTick = currentTick,
                    ExpiresAtTick = currentTick
                };
            }
        }
        private bool TryCraftMissingProjectComponent(List<NpcEntity> alive, MapChunk? storageChunk, int globalTick)
        {
            if (CurrentProject == null) return false;

            var projBp = BlueprintDatabase.Get(CurrentProject.BlueprintId);
            if (projBp == null) return false;

            var missing = CurrentProject.GetMissingMaterials(projBp);
            if (missing.Count == 0) return false;

            var componentBlueprints = BlueprintDatabase.GetAll()
                .Where(b => b.Category == BlueprintCategory.Component)
                .ToList();

            foreach (var missingKey in missing.Keys)
            {
                var compBp = componentBlueprints.FirstOrDefault(b =>
                    b.Components.OfType<ItemOutputComponent>()
                        .Any(o => string.Equals(o.ItemKey, missingKey, StringComparison.OrdinalIgnoreCase)));

                if (compBp == null) continue;

                // Kontrola stanic v táboře
                if (compBp.RequiredStations.Any(st => storageChunk?.Camp == null || !storageChunk.Camp.HasStation(st)))
                    continue;

                // Najdeme člena, který splňuje Crafting i Medicine skill
                var specialist = alive
                    .Where(m => m.Skills.Crafting >= compBp.MinCraftingSkill && m.Skills.Medicine >= compBp.MinMedicineSkill)
                    .OrderByDescending(m => m.Skills.Crafting + m.Skills.Medicine)
                    .FirstOrDefault();

                if (specialist == null) continue;

                // Ověření dostupnosti základních surovin (rezervujeme si to, co projekt sám přímo potřebuje)
                bool hasAll = true;
                foreach (var req in compBp.RequiredMaterials)
                {
                    int available = alive.Sum(m => m.Inventory.Count(i => i.ItemKey == req.Key))
                                  + (storageChunk?.Camp?.Storage.Count(i => i.ItemKey == req.Key) ?? 0);

                    int reserved = missing.GetValueOrDefault(req.Key, 0);
                    if (available - reserved < req.Value)
                    {
                        hasAll = false;
                        break;
                    }
                }

                if (!hasAll) continue;

                // Spotřebování základních surovin
                foreach (var req in compBp.RequiredMaterials)
                {
                    int toRemove = req.Value;
                    if (storageChunk?.Camp != null)
                    {
                        for (int i = storageChunk.Camp.Storage.Count - 1; i >= 0 && toRemove > 0; i--)
                        {
                            if (storageChunk.Camp.Storage[i].ItemKey == req.Key)
                            {
                                storageChunk.Camp.Storage.RemoveAt(i);
                                toRemove--;
                            }
                        }
                    }

                    foreach (var m in alive)
                    {
                        for (int i = m.Inventory.Count - 1; i >= 0 && toRemove > 0; i--)
                        {
                            if (m.Inventory[i].ItemKey == req.Key)
                            {
                                m.Inventory.RemoveAt(i);
                                toRemove--;
                            }
                        }
                    }
                }

                var crafted = MaterialDatabase.CreateItem(missingKey);
                if (storageChunk?.Camp != null)
                    storageChunk.Camp.Storage.Add(crafted);
                else
                    specialist.TryAddItem(crafted);

                SimulationLog.Add("CRAFT", $"{specialist.Name} crafted {crafted.Name} from basic scrap for {projBp.Name}!", globalTick);
                return true;
            }

            return false;
        }
        private void TryQuickCraft(MapChunk? currentChunk, int globalTick)
        {
            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count == 0) return;

            var crafterPool = (IsAtHome && currentChunk?.Camp != null)
                ? currentChunk.Camp.GetMembersByRole(this, CampRole.Crafter)
                : alive;

            var crafter = (crafterPool.Count > 0 ? crafterPool : alive)
                .OrderByDescending(m => m.Skills.Crafting)
                .First();

            int maxMedicine = alive.Max(m => m.Skills.Medicine);
            var storageChunk = (IsAtHome && Behavior.CanUseHomeStorage) ? currentChunk : null;
            var camp = storageChunk?.Camp;

            // Všechny dostupné QuickCraft recepty, které skupina zvládne (základní skill <= 2 znají všichni)
            var quickBlueprints = BlueprintDatabase.GetAll()
                .Where(bp => bp.Category == BlueprintCategory.QuickCraft)
                .Where(bp => bp.MinCraftingSkill <= 2 || KnownBlueprints.Contains(bp.Id))
                .Where(bp => crafter.Skills.Crafting >= bp.MinCraftingSkill && maxMedicine >= bp.MinMedicineSkill)
                .Where(bp => bp.RequiredStations.All(st => camp != null && camp.HasStation(st)))
                .Select(bp => new { Blueprint = bp, Output = bp.Components.OfType<ItemOutputComponent>().FirstOrDefault() })
                .Where(x => x.Output != null)
                .ToList();

            // 1. PRIORITA: LÉKY NA AKUTNÍ NEOŠETŘENÉ STAVY (rány, zlomeniny, infekce, nemoci)
            var injured = alive
                .FirstOrDefault(m => m.Conditions.Any(c => !c.IsTreated && c.Type != ConditionType.Starvation));

            if (injured != null)
            {
                var urgentCond = injured.Conditions
                    .Where(c => !c.IsTreated && c.Type != ConditionType.Starvation)
                    .OrderByDescending(c => c.IsOpenWound ? 100 + c.Severity : c.Severity)
                    .First();

                string condName = urgentCond.Type.ToString();
                var medRecipe = quickBlueprints
                    .Where(x => string.Equals(x.Output!.ItemType, "Medical", StringComparison.OrdinalIgnoreCase))
                    .Where(x => x.Output!.TreatsConditions.Any(tc => string.Equals(tc, condName, StringComparison.OrdinalIgnoreCase)))
                    .FirstOrDefault(x => TryExecuteQuickCraft(x.Blueprint, crafter, storageChunk, ignoreProjectReserve: true));

                if (medRecipe != null)
                {
                    urgentCond.IsTreated = true;
                    SimulationLog.Add("CRAFT", $"{crafter.Name} crafted {medRecipe.Output!.Name} and treated {injured.Name}'s {urgentCond.Name}.", globalTick);
                    injured.AddMemory(globalTick, "CRAFT", $"{crafter.Name} crafted {medRecipe.Output.Name} and treated my {urgentCond.Name}.");
                    if (injured != crafter) injured.ModifyRelationship(crafter, trustChange: +4, respectChange: +3);
                    return;
                }
            }

            // 1b. PRIORITA: VÝROBA VZÁCNÉ KOMPONENTY PRO AKTIVNÍ PROJEKT
            if (TryCraftMissingProjectComponent(alive, storageChunk, globalTick))
                return;

            // 2. PRIORITA: NEJLEPŠÍ ZBRAŇ PRO NEJSLABŠÍHO SVOBODNÉHO ČLENA
            var weaponRecipes = quickBlueprints
                .Where(x => string.Equals(x.Output!.ItemType, "Weapon", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Output!.DamageBonus)
                .ToList();

            var weakestArmed = alive
                .Where(m => m.Role != PartyRole.Slave)
                .OrderBy(m => m.EquippedWeapon?.DamageBonus ?? 0)
                .FirstOrDefault();

            if (weakestArmed != null)
            {
                int currentDmg = weakestArmed.EquippedWeapon?.DamageBonus ?? 0;
                var betterWeapon = weaponRecipes
                    .Where(x => x.Output!.DamageBonus > currentDmg)
                    .FirstOrDefault(x => TryExecuteQuickCraft(x.Blueprint, crafter, storageChunk));

                if (betterWeapon != null)
                {
                    var o = betterWeapon.Output!;
                    var wpn = new WeaponItem(o.Name, o.Value, o.DamageBonus, o.MaxDurability)
                    {
                        Weight = o.Weight,
                        ItemKey = string.IsNullOrWhiteSpace(o.ItemKey) ? o.Name.ToLowerInvariant().Replace(" ", "_") : o.ItemKey
                    };
                    weakestArmed.Inventory.Add(wpn);
                    weakestArmed.EvaluateAndEquipBestGear();
                    SimulationLog.Add("CRAFT", $"{crafter.Name} crafted {o.Name} (+{o.DamageBonus} dmg) for {weakestArmed.Name}.", globalTick);
                    return;
                }
            }

            // 3. PRIORITA: NEJLEPŠÍ ZBROJ PRO NEJMÉNĚ CHRÁNĚNÉHO SVOBODNÉHO ČLENA
            var armorRecipes = quickBlueprints
                .Where(x => string.Equals(x.Output!.ItemType, "Armor", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Output!.DefenseBonus)
                .ToList();

            var weakestArmored = alive
                .Where(m => m.Role != PartyRole.Slave)
                .OrderBy(m => m.EquippedArmor?.DefenseBonus ?? 0)
                .FirstOrDefault();

            if (weakestArmored != null)
            {
                int currentDef = weakestArmored.EquippedArmor?.DefenseBonus ?? 0;
                var betterArmor = armorRecipes
                    .Where(x => x.Output!.DefenseBonus > currentDef)
                    .FirstOrDefault(x => TryExecuteQuickCraft(x.Blueprint, crafter, storageChunk));

                if (betterArmor != null)
                {
                    var o = betterArmor.Output!;
                    var arm = new ArmorItem(o.Name, o.Value, o.DefenseBonus, o.MaxDurability)
                    {
                        Weight = o.Weight,
                        ItemKey = string.IsNullOrWhiteSpace(o.ItemKey) ? o.Name.ToLowerInvariant().Replace(" ", "_") : o.ItemKey
                    };
                    weakestArmored.Inventory.Add(arm);
                    weakestArmored.EvaluateAndEquipBestGear();
                    SimulationLog.Add("CRAFT", $"{crafter.Name} forged {o.Name} (+{o.DefenseBonus} def) for {weakestArmored.Name}.", globalTick);
                    return;
                }
            }

            // 3b. PRIORITA: BATOH PRO ČLENA S NEJMENŠÍ NOSNOSTÍ
            var backpackRecipes = quickBlueprints
                .Where(x => string.Equals(x.Output!.ItemType, "Backpack", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Output!.CarryCapacityBonus)
                .ToList();

            var leastPacked = alive
                .Where(m => m.Role != PartyRole.Slave)
                .OrderBy(m => m.EquippedBackpack?.CarryCapacityBonus ?? 0)
                .FirstOrDefault();

            if (leastPacked != null && backpackRecipes.Count > 0)
            {
                double currentBonus = leastPacked.EquippedBackpack?.CarryCapacityBonus ?? 0;
                var betterPack = backpackRecipes
                    .Where(x => x.Output!.CarryCapacityBonus > currentBonus)
                    .FirstOrDefault(x => TryExecuteQuickCraft(x.Blueprint, crafter, storageChunk));

                if (betterPack != null)
                {
                    var o = betterPack.Output!;
                    var pack = new BackpackItem(o.Name, o.Value, o.CarryCapacityBonus, o.MaxDurability, o.Weight, o.ItemKey);
                    leastPacked.Inventory.Add(pack);
                    leastPacked.EvaluateAndEquipBestGear();
                    SimulationLog.Add("CRAFT", $"{crafter.Name} crafted {o.Name} (+{o.CarryCapacityBonus} kg) for {leastPacked.Name}.", globalTick);
                    return;
                }
            }
            // 4. PRIORITA: PRECIZNÍ NÁŘADÍ (1 ks pro skupinu)
            bool hasToolkit = alive.Any(m => m.Inventory.Any(i => i.ItemKey == "precision_toolkit"))
                           || (camp?.Storage.Any(i => i.ItemKey == "precision_toolkit") ?? false);

            var toolkitRecipe = quickBlueprints.FirstOrDefault(x => x.Blueprint.Id == "precision_toolkit");
            if (!hasToolkit && toolkitRecipe != null && TryExecuteQuickCraft(toolkitRecipe.Blueprint, crafter, storageChunk))
            {
                var toolkit = new MaterialItem("Precision Toolkit", "precision_toolkit", weight: 2.0, value: 60);
                if (!crafter.TryAddItem(toolkit) && camp != null)
                    camp.Storage.Add(toolkit);

                SimulationLog.Add("CRAFT", $"{crafter.Name} assembled a Precision Toolkit (faster future construction).", globalTick);
            }
        }

        private bool TryExecuteQuickCraft(Blueprint bp, NpcEntity crafter, MapChunk? storageChunk, bool ignoreProjectReserve = false)
        {
            if (bp.Category != BlueprintCategory.QuickCraft) return false;

            Dictionary<string, int>? projectMissing = null;
            if (!ignoreProjectReserve && CurrentProject != null)
            {
                var projBp = BlueprintDatabase.Get(CurrentProject.BlueprintId);
                if (projBp != null) projectMissing = CurrentProject.GetMissingMaterials(projBp);
            }

            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();

            foreach (var req in bp.RequiredMaterials)
            {
                int available = alive.Sum(m => m.Inventory.Count(i => i.ItemKey == req.Key))
                              + (storageChunk?.Camp?.Storage.Count(i => i.ItemKey == req.Key) ?? 0);

                int reserved = projectMissing != null ? projectMissing.GetValueOrDefault(req.Key, 0) : 0;
                if (available - reserved < req.Value) return false;
            }

            foreach (var req in bp.RequiredMaterials)
            {
                int toRemove = req.Value;

                if (storageChunk?.Camp != null)
                {
                    for (int i = storageChunk.Camp.Storage.Count - 1; i >= 0 && toRemove > 0; i--)
                    {
                        if (storageChunk.Camp.Storage[i].ItemKey == req.Key)
                        {
                            storageChunk.Camp.Storage.RemoveAt(i);
                            toRemove--;
                        }
                    }
                }

                foreach (var m in alive)
                {
                    for (int i = m.Inventory.Count - 1; i >= 0 && toRemove > 0; i--)
                    {
                        if (m.Inventory[i].ItemKey == req.Key)
                        {
                            m.Inventory.RemoveAt(i);
                            toRemove--;
                        }
                    }
                }
            }

            return true;
        }

        // --- PASIVNÍ EFEKTY, POLITIKA A STRATEGICKÉ CÍLE ---

        public void ApplyPartySkillEffects(int currentTick)
        {
            var alive = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count == 0) return;

            var medic = alive
                .Where(m => m.Skills.Medicine >= 3 && m.CurrentState != EntityState.Confrontation)
                .OrderByDescending(m => m.Skills.Medicine)
                .FirstOrDefault();

            if (medic != null)
            {
                var urgentPatient = alive
                    .FirstOrDefault(m => m.Conditions.Any(c => !c.IsTreated && (c.IsOpenWound || c.Type == ConditionType.Fracture)));

                if (urgentPatient != null)
                {
                    var wound = urgentPatient.Conditions
                        .Where(c => !c.IsTreated && (c.IsOpenWound || c.Type == ConditionType.Fracture))
                        .OrderByDescending(c => c.Severity)
                        .First();

                    wound.IsTreated = true;
                    SimulationLog.Add("HEALTH", $"Medic {medic.Name} stabilized {urgentPatient.Name}'s {wound.Name}.");

                    if (urgentPatient != medic)
                        urgentPatient.ModifyRelationship(medic, trustChange: +4, respectChange: +3);
                }
                else
                {
                    var recovering = alive
                        .SelectMany(m => m.Conditions.Where(c => c.IsTreated).Select(c => (Member: m, Condition: c)))
                        .OrderByDescending(x => x.Condition.Severity)
                        .FirstOrDefault();

                    if (recovering.Member != null)
                    {
                        recovering.Condition.Severity = Math.Max(0, recovering.Condition.Severity - medic.Skills.Medicine);
                        if (recovering.Member != medic)
                            recovering.Member.ModifyRelationship(medic, trustChange: +1, respectChange: +1);
                    }
                }
            }

            if (Governance == GovernanceType.Democracy)
            {
                int maxCharisma = alive.Max(m => m.Skills.Charisma);
                if (maxCharisma >= 4)
                {
                    foreach (var m in alive)
                    {
                        m.Stats.Despair = Math.Max(0, m.Stats.Despair - (maxCharisma - 2));
                    }
                }
            }
        }

        public void UpdatePartyStructure()
        {
            var aliveMembers = Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (aliveMembers.Count == 0) return;

            if (aliveMembers.Count == 1)
            {
                if (Governance != GovernanceType.Solo)
                {
                    SimulationLog.Add("POLITICS", $"{aliveMembers[0].Name} is now alone (Solo).");
                }

                Governance = GovernanceType.Solo;
                aliveMembers[0].Role = PartyRole.Leader;
                return;
            }

            var freeMembers = aliveMembers.Where(m => m.Role != PartyRole.Slave).ToList();

            if (freeMembers.Count == 0)
            {
                foreach (var slave in aliveMembers) slave.Role = PartyRole.Member;
                freeMembers = aliveMembers;
                SimulationLog.Add("POLITICS", $"All masters are dead. The slaves in party {Id} are now free!");
            }

            var sortedByPower = freeMembers.OrderByDescending(m => m.GetCombatPower()).ToList();
            var strongest = sortedByPower.First();

            if (freeMembers.Count > 1)
            {
                var secondStrongest = sortedByPower[1];

                if (strongest.GetCombatPower() >= secondStrongest.GetCombatPower() * 1.5)
                {
                    if (Governance != GovernanceType.Autocracy)
                        SimulationLog.Add("POLITICS", $"{strongest.Name} seized absolute control! Party is now an Autocracy.");

                    Governance = GovernanceType.Autocracy;
                }
                else
                {
                    if (Governance != GovernanceType.Democracy)
                        SimulationLog.Add("POLITICS", $"Power is balanced. Party led by {strongest.Name} is now a Democracy.");

                    Governance = GovernanceType.Democracy;
                }
            }
            else
            {
                if (Governance != GovernanceType.Autocracy)
                    SimulationLog.Add("POLITICS", $"{strongest.Name} rules over slaves alone. Party is an Autocracy.");

                Governance = GovernanceType.Autocracy;
            }

            foreach (var m in freeMembers)
            {
                m.Role = (m == strongest) ? PartyRole.Leader : PartyRole.Member;
            }
        }

        public void ApplyGoalDecision(PartyGoalDecision decision, List<Blueprint> availableBlueprints, WorldMap map, int currentTick)
        {
            if (!Enum.TryParse<LongTermGoalType>(decision.Goal, true, out var goalType))
            {
                goalType = LongTermGoalType.SurviveAndExplore;
            }

            var leader = Members.FirstOrDefault(m => m.CurrentState != EntityState.Dead);
            string partyName = leader != null ? $"{leader.Name}'s party" : $"Party {Id}";

            if (goalType == LongTermGoalType.BuildProject)
            {
                var bp = availableBlueprints.FirstOrDefault(b =>
                    string.Equals(b.Id, decision.BlueprintId, StringComparison.OrdinalIgnoreCase));

                if (bp != null)
                {
                    int targetX = HomeChunkX ?? CurrentChunkX;
                    int targetY = HomeChunkY ?? CurrentChunkY;

                    if (!IsSettled)
                    {
                        SettleHere(map, currentTick);
                    }

                    CurrentProject = new ActiveProject(bp.Id, targetX, targetY);
                    LongTermGoal = new LongTermGoal
                    {
                        Type = LongTermGoalType.BuildProject,
                        TargetBlueprintId = bp.Id,
                        Reason = decision.Reason,
                        StartedAtTick = currentTick,
                        ExpiresAtTick = currentTick + 120
                    };

                    SimulationLog.Add("GOAL", $"{partyName} started project {bp.Name} at [{targetX}, {targetY}]: \"{decision.Reason}\"");
                    return;
                }

                goalType = LongTermGoalType.SurviveAndExplore;
            }

            if (goalType == LongTermGoalType.SettleDown)
            {
                var chunk = map.GetChunk(CurrentChunkX, CurrentChunkY);
                if (chunk != null && chunk.Type != ChunkType.Water)
                {
                    SettleHere(map, currentTick);
                }
            }

            LongTermGoal = new LongTermGoal
            {
                Type = goalType,
                Reason = decision.Reason,
                StartedAtTick = currentTick,
                ExpiresAtTick = currentTick + 20
            };

            SimulationLog.Add("GOAL", $"{partyName} chose goal {goalType}: \"{decision.Reason}\"");
        }
    }
}