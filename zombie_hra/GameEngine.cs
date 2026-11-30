using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using zombie_hra.Config;
using zombie_hra.Entity;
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
                        chunk.Camp.ProcessMaintenance(GlobalTick, owner);
                        chunk.Camp.ProcessFarmerProduction(GlobalTick, owner);
                        chunk.Camp.ProcessContagion(GlobalTick, owner);
                    }
                    else
                    {
                        // Pokud je posádka pryč, obsluhované budovy nefungují
                        chunk.Camp.AssignWorkersToStructures(null);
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
                    // Mateřská skupina může vyslat novou výpravu
                    var exp = party.TrySpawnExpedition(Map, Parties, GlobalTick);
                    if (exp != null) newExpeditions.Add(exp);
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
    }
}