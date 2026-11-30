using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using zombie_hra.Config;
using zombie_hra.Entity;
using zombie_hra.items;
using zombie_hra.map;

namespace zombie_hra
{
    public class GameEngine
    {
        public int GlobalTick { get; private set; } = 0;
        public WorldMap Map { get; private set; }
        public List<Party> Parties { get; private set; } = new List<Party>();
        public Queue<GameEvent> EventQueue { get; private set; } = new Queue<GameEvent>();
        public Random Random { get; private set; } = new Random();

        public GameEngine(int? seed = null)
        {
            if (seed.HasValue)
            {
                Random = new Random(seed.Value);
            }

            // Pokud tvůj konstruktor WorldMap bere parametry (např. mapSize), doplň je sem
            Map = new WorldMap(12345);
        }

        public GameEngine(WorldMap map)
        {
            Map = map;
        }

        public void Reset(int? seed = null)
        {
            GlobalTick = 0;
            Parties.Clear();
            EventQueue.Clear();
            SimulationLog.Clear();

            for (int x = 0; x < WorldMap.MAP_SIZE; x++)
                for (int y = 0; y < WorldMap.MAP_SIZE; y++)
                    Map.Chunks[x, y].Camp = null;

            if (seed.HasValue)
            {
                Random = new Random(seed.Value);
            }
            else
            {
                Random = new Random();
            }
        }

        public async Task AdvanceTurnAsync()
        {
            GlobalTick++;
            SimulationLog.CurrentTick = GlobalTick;

            // 1. Pohyb a lokální akce všech existujících skupin
            foreach (var party in Parties.ToList())
            {

                party.UpdateShortTermGoal(GlobalTick, Parties, Map);
                party.ProcessTick(Map, GlobalTick);
                party.ApplyPartySkillEffects(GlobalTick);

                if (party.IsAtHome)
                {
                    var homeChunk = Map.Chunks[party.CurrentChunkX, party.CurrentChunkY];
                }
            }


            // 2. Detekce vzpour v autokraciích
            DetectMutinies();

            ProcessSpecialDetachmentArrivals();

            // 3. Detekce setkání dvou skupin na stejném chunku
            DetectEncounters();

            // 3b. Detekce útoků zombíků na tábory
            DetectZombieHordes();

            // 4. Vykonání všech naplánovaných událostí (včetně async LLM volání)
            while (EventQueue.Count > 0)
            {
                var ev = EventQueue.Dequeue();
                await ev.ExecuteAsync(this);
            }
            // 1. Pohyb, taktický cíl a lokální akce všech skupin


            // 1b. Táborové role, obsluha budov, infrastruktura, opravy, produkce a šíření nákazy
            for (int x = 0; x < WorldMap.MAP_SIZE; x++)
            {
                for (int y = 0; y < WorldMap.MAP_SIZE; y++)
                {
                    var chunk = Map.Chunks[x, y];
                    if (chunk.Camp == null) continue;

                    var owner = Parties.FirstOrDefault(p => p.Id == chunk.Camp.OwnerPartyId);
                    if (owner != null && owner.IsAtHome)
                    {
                        if (GlobalTick % 5 == 0 || owner.Members.Any(m => m.CurrentState != EntityState.Dead && chunk.Camp.GetRole(m.Id) == CampRole.Unassigned))
                        {
                            chunk.Camp.ReassignRoles(owner, Parties);
                        }

                        chunk.Camp.AssignWorkersToStructures(owner);
                        chunk.Camp.ProcessPowerUpkeep(GlobalTick);
                        chunk.Camp.ProcessFoodSpoilage(GlobalTick);
                        chunk.Camp.ProcessMaintenance(GlobalTick, owner);
                        chunk.Camp.ProcessFarmerProduction(GlobalTick, owner);
                        chunk.Camp.ProcessContagion(GlobalTick, owner);
                    }
                    else
                    {
                        // Pokud je posádka pryč, obsluhované budovy nefungují
                        chunk.Camp.AssignWorkersToStructures(null);
                        chunk.Camp.ProcessFoodSpoilage(GlobalTick);
                    }

                    if (chunk.Camp.Structures.Count > 0)
                    {
                        var partiesHere = Parties
                            .Where(p => p.CurrentChunkX == x && p.CurrentChunkY == y)
                            .ToList();
                        chunk.Camp.ProcessStructureEffects(GlobalTick, partiesHere, owner);
                    }
                }
            }

            foreach (var party in Parties.ToList())
            {
                bool hasAlive = party.Members.Any(m => m.CurrentState != EntityState.Dead);
                bool isBusy = party.Members.Any(m => m.CurrentState == EntityState.Confrontation);

                if (party.IsExpedition) continue;
                if (!hasAlive || isBusy || party.CurrentProject != null) continue;
                if (GlobalTick < party.LongTermGoal.ExpiresAtTick) continue;

                int siteX = party.HomeChunkX ?? party.CurrentChunkX;
                int siteY = party.HomeChunkY ?? party.CurrentChunkY;
                var siteChunk = Map.GetChunk(siteX, siteY);
                if (siteChunk == null) continue;

                // Vyfiltrujeme jen stavby, které skupina zná, zvládne skillem, ještě tu nestojí a sedí na okolí
                /*
                var availableBlueprints = BlueprintDatabase
                    .GetAvailableForParty(party, BlueprintCategory.Structure)
                    .Where(bp => siteChunk.Camp == null || !siteChunk.Camp.HasStructure(bp.Id))
                    .Where(bp => bp.RequiredBiome != "River" || Map.IsAdjacentTo(siteX, siteY, ChunkType.Water))
                    .Where(bp => bp.RequiredStations.All(st => siteChunk.Camp != null && siteChunk.Camp.HasStation(st)))
                    .ToList();*/

                int factionSize = Parties
                    .Where(p => p.IsSameFactionAs(party))
                    .Sum(p => p.Members.Count(m => m.CurrentState != EntityState.Dead));

                bool campHasSpace = siteChunk.Camp == null || siteChunk.Camp.Structures.Count < siteChunk.Camp.GetMaxStructures(factionSize);

                var allAvailableStructures = campHasSpace
                    ? BlueprintDatabase
                        .GetAvailableForParty(party, BlueprintCategory.Structure)
                        .Where(bp => siteChunk.Camp == null || !siteChunk.Camp.HasStructure(bp.Id))
                        .Where(bp => bp.RequiredBiome != "River" || Map.IsAdjacentTo(siteX, siteY, ChunkType.Water))
                        .Where(bp => bp.RequiredStations.All(st => siteChunk.Camp != null && siteChunk.Camp.HasStation(st)))
                        .ToList()
                    : new List<Blueprint>();

                var availableBlueprints = BlueprintRecommender.SelectTopCandidates(party, siteChunk.Camp, allAvailableStructures, maxCount: 6);

                int otherPartiesCount = Parties.Count(p => p != party && p.Members.Any(m => m.CurrentState != EntityState.Dead));


                var decision = await LlmService.DecidePartyGoalAsync(
                    party,
                    availableBlueprints,
                    otherPartiesCount,
                    siteChunk.Type.ToString());

                party.ApplyGoalDecision(decision, availableBlueprints, Map, GlobalTick);
            }

            var newExpeditions = new List<Party>();
            var toRemove = new List<Party>();

            foreach (var party in Parties.ToList())
            {
                if (party.IsExpedition)
                {
                    var parent = Parties.FirstOrDefault(p => p.Id == party.ParentPartyId);
                    bool parentAlive = parent != null && parent.Members.Any(m => m.CurrentState != EntityState.Dead);

                    // Pokud mateřská skupina zemřela, výprava se osamostatní
                    if (!parentAlive)
                    {
                        party.ParentPartyId = null;
                        party.SetBehavior(new NomadBehavior());
                        party.UpdatePartyStructure();
                        continue;
                    }

                    // Návrat domů -> sloučení zpět
                    if (party.IsAtHome && party.ShortTermGoal.Type == ShortTermGoalType.ReturnToCamp)
                    {
                        var homeChunk = Map.GetChunk(party.CurrentChunkX, party.CurrentChunkY);
                        if (homeChunk != null)
                        {
                            parent!.AbsorbExpedition(party, homeChunk, GlobalTick);
                            toRemove.Add(party);
                        }
                    }
                }
                else
                {
                    var detachment = party.TrySpawnRaiders(Map, Parties, GlobalTick)
                                  ?? party.TrySpawnCaravan(Map, Parties, GlobalTick)
                                  ?? party.TrySpawnExpedition(Map, Parties, GlobalTick);
                    if (detachment != null) newExpeditions.Add(detachment);
                }
            }

            foreach (var deadExp in toRemove) Parties.Remove(deadExp);
            Parties.AddRange(newExpeditions);
        }

        private void DetectMutinies()
        {
            foreach (var party in Parties.Where(p => p.Governance == GovernanceType.Autocracy).ToList())
            {
                var leader = party.Members.FirstOrDefault(m => m.Role == PartyRole.Leader && m.CurrentState != EntityState.Dead);
                var subordinates = party.Members.Where(m => m.Role != PartyRole.Leader && m.CurrentState != EntityState.Dead).ToList();

                if (leader == null || subordinates.Count == 0) continue;

                // Pokud už skupina řeší jinou konfrontaci, vzpouru nespouštíme
                if (party.Members.Any(m => m.CurrentState == EntityState.Confrontation)) continue;

                double avgDespair = subordinates.Average(m => m.Stats.Despair);

                if (avgDespair >= SimulationConfig.MutinyDespairThreshold)
                {
                    int rebelPower = subordinates.Sum(m => m.GetCombatPower());

                    if (rebelPower > leader.GetCombatPower())
                    {
                        party.CancelDestination();
                        foreach (var m in party.Members.Where(m => m.CurrentState != EntityState.Dead))
                        {
                            m.CurrentState = EntityState.Confrontation;
                        }

                        EventQueue.Enqueue(new MutinyEvent(GlobalTick, party));
                    }
                }
            }
        }

        private void DetectEncounters()
        {
            // Vyfiltrujeme jen živé skupiny, které momentálně nebojují a neutíkají
            var activeParties = Parties.Where(p =>
                p.Members.Any(m => m.CurrentState != EntityState.Dead) &&
                !p.Members.Any(m => m.CurrentState == EntityState.Confrontation || m.CurrentState == EntityState.Fleeing)
            ).ToList();

            var engagedIds = new HashSet<Guid>();

            for (int i = 0; i < activeParties.Count; i++)
            {
                var partyA = activeParties[i];
                if (engagedIds.Contains(partyA.Id)) continue;

                for (int j = i + 1; j < activeParties.Count; j++)
                {
                    var partyB = activeParties[j];

                    if (engagedIds.Contains(partyB.Id)) continue;

                    if (partyA.CurrentChunkX == partyB.CurrentChunkX && partyA.CurrentChunkY == partyB.CurrentChunkY)
                    {
                        if (partyA.IsSameFactionAs(partyB)) continue;

                        if ((partyA.Behavior is TradeCaravanBehavior cA && cA.TradeCompleted && partyB.HomeCampId == Map.GetChunk(cA.TargetCampX, cA.TargetCampY)?.Camp?.Id) ||
                            (partyB.Behavior is TradeCaravanBehavior cB && cB.TradeCompleted && partyA.HomeCampId == Map.GetChunk(cB.TargetCampX, cB.TargetCampY)?.Camp?.Id))
                            continue;

                        partyA.CancelDestination();
                        partyB.CancelDestination();

                        foreach (var m in partyA.Members.Where(m => m.CurrentState != EntityState.Dead))
                            m.CurrentState = EntityState.Confrontation;

                        foreach (var m in partyB.Members.Where(m => m.CurrentState != EntityState.Dead))
                            m.CurrentState = EntityState.Confrontation;

                        engagedIds.Add(partyA.Id);
                        engagedIds.Add(partyB.Id);

                        EventQueue.Enqueue(new EncounterEvent(GlobalTick, partyA, partyB));
                        break; // PartyA už je v konfrontaci, hledáme dál pro ostatní
                    }
                }
            }
        }

        private void DetectZombieHordes()
        {
            const int hordeCooldownTicks = 12;

            for (int x = 0; x < WorldMap.MAP_SIZE; x++)
            {
                for (int y = 0; y < WorldMap.MAP_SIZE; y++)
                {
                    var chunk = Map.Chunks[x, y];
                    var camp = chunk.Camp;
                    if (camp == null) continue;

                    if (GlobalTick - camp.LastHordeTick < hordeCooldownTicks) continue;

                    var partiesHere = Parties
                        .Where(p => p.CurrentChunkX == x && p.CurrentChunkY == y
                                 && p.Members.Any(m => m.CurrentState != EntityState.Dead)
                                 && !p.Members.Any(m => m.CurrentState == EntityState.Confrontation))
                        .ToList();

                    if (partiesHere.Count == 0) continue;

                    int alivePop = partiesHere.Sum(p => p.Members.Count(m => m.CurrentState != EntityState.Dead));
                    int chance = camp.GetHordeChancePercent(chunk.Type, alivePop);

                    if (Random.Next(100) < chance)
                    {
                        camp.LastHordeTick = GlobalTick;
                        EventQueue.Enqueue(new ZombieHordeEvent(GlobalTick, camp, chunk.Type));
                    }
                }
            }
        }
        private void ProcessSpecialDetachmentArrivals()
        {
            foreach (var party in Parties.ToList())
            {
                var alive = party.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
                if (alive.Count == 0) continue;

                // 1. PŘÍJEZD OBCHODNÍ KARAVANY DO CÍLOVÉHO TÁBORA
                if (party.Behavior is TradeCaravanBehavior caravan && !caravan.TradeCompleted &&
                    party.CurrentChunkX == caravan.TargetCampX && party.CurrentChunkY == caravan.TargetCampY)
                {
                    var targetCamp = Map.GetChunk(caravan.TargetCampX, caravan.TargetCampY)?.Camp;
                    if (targetCamp == null)
                    {
                        caravan.TradeCompleted = true;
                        continue;
                    }

                    var targetOwner = Parties.FirstOrDefault(p => p.Id == targetCamp.OwnerPartyId);
                    bool hasLivingHosts = targetOwner != null
                        && targetOwner.IsAtHome
                        && targetOwner.Members.Any(m => m.CurrentState != EntityState.Dead);

                    if (!hasLivingHosts)
                    {
                        caravan.TradeCompleted = true;
                        SimulationLog.Add("TRADE", $"Caravan led by {alive.First().Name} arrived at {targetCamp.Name}, but the camp is abandoned. Returning home.", GlobalTick);
                        continue;
                    }
                    bool hostIsHostile = targetOwner != null && targetOwner.Governance == GovernanceType.Autocracy
                        && targetOwner.Members.Any(m => m.HasTrait(NpcTrait.Ruthless));

                    // Pokud je cílový tábor nepřátelský, karavanu neřešíme tady -> propadne do EncounterEvent
                    if (hostIsHostile && targetOwner!.IsAtHome) continue;

                    int swaps = 0;
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        Item? desired = !string.IsNullOrEmpty(caravan.WantedItemKey)
                            ? targetCamp.Storage.FirstOrDefault(i => string.Equals(i.ItemKey, caravan.WantedItemKey, StringComparison.OrdinalIgnoreCase))
                            : null;

                        desired ??= targetCamp.Storage.FirstOrDefault(i => i.Category == zombie_hra.items.ItemCategory.Material || i.Category == zombie_hra.items.ItemCategory.Medical);
                        if (desired == null) break;

                        // Najdeme zboží u karavany, které může nabídnout (nechává si aspoň 1 jídlo na zpáteční cestu)
                        NpcEntity? seller = null;
                        Item? offered = null;
                        foreach (var trader in alive)
                        {
                            int foodCount = trader.Inventory.Count(i => i.Category == zombie_hra.items.ItemCategory.Food);
                            offered = trader.Inventory.FirstOrDefault(i =>
                                !string.Equals(i.ItemKey, caravan.WantedItemKey, StringComparison.OrdinalIgnoreCase) &&
                                (i.Category != zombie_hra.items.ItemCategory.Food || foodCount > 1));

                            if (offered != null)
                            {
                                seller = trader;
                                break;
                            }
                        }

                        if (seller == null || offered == null) break;

                        seller.Inventory.Remove(offered);
                        targetCamp.Storage.Add(offered);

                        targetCamp.Storage.Remove(desired);
                        if (!seller.TryAddItem(desired))
                            alive.OrderByDescending(m => m.RemainingCarryWeight).First().TryAddItem(desired);

                        swaps++;
                    }

                    caravan.TradeCompleted = true;
                    var leadTrader = alive.First();

                    if (swaps > 0)
                    {
                        SimulationLog.Add("TRADE", $"Caravan led by {leadTrader.Name} completed {swaps} trade(s) with {targetCamp.Name}!", GlobalTick);
                        if (targetOwner != null)
                        {
                            var hostLeader = targetOwner.Members.FirstOrDefault(m => m.CurrentState != EntityState.Dead);
                            if (hostLeader != null)
                            {
                                leadTrader.ModifyRelationship(hostLeader, +15, +10);
                                hostLeader.ModifyRelationship(leadTrader, +15, +10);
                            }
                        }
                    }
                    else
                    {
                        SimulationLog.Add("TRADE", $"Caravan led by {leadTrader.Name} visited {targetCamp.Name} but found nothing to swap.", GlobalTick);
                    }
                }

                // 2. PŘÍJEZD NÁJEZDNÍKŮ DO NEBRÁNĚNÉHO TÁBORA
                if (party.Behavior is RaiderBehavior raider && !raider.RaidCompleted &&
                    party.CurrentChunkX == raider.TargetCampX && party.CurrentChunkY == raider.TargetCampY)
                {
                    var targetCamp = Map.GetChunk(raider.TargetCampX, raider.TargetCampY)?.Camp;
                    if (targetCamp == null)
                    {
                        raider.RaidCompleted = true;
                        continue;
                    }

                    bool hasDefenders = Parties.Any(p => !p.IsSameFactionAs(party)
                        && p.CurrentChunkX == raider.TargetCampX && p.CurrentChunkY == raider.TargetCampY
                        && p.Members.Any(m => m.CurrentState != EntityState.Dead));

                    // Pokud jsou tam obránci, vyřeší to EncounterEvent; pokud je tábor prázdný, rovnou rabují
                    if (hasDefenders) continue;

                    int stolen = 0;
                    for (int i = targetCamp.Storage.Count - 1; i >= 0 && stolen < 6; i--)
                    {
                        var loot = targetCamp.Storage[i];
                        var carrier = alive.OrderByDescending(m => m.RemainingCarryWeight).FirstOrDefault(m => m.TryAddItem(loot));
                        if (carrier != null)
                        {
                            targetCamp.Storage.RemoveAt(i);
                            stolen++;
                        }
                    }

                    raider.RaidCompleted = true;
                    SimulationLog.Add("COMBAT", $"Raiders led by {alive.First().Name} pillaged undefended {targetCamp.Name} and stole {stolen} item(s)!", GlobalTick);
                }
            }
        }
    }
}