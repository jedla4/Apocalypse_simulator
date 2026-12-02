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

            // 1. Fyzika a biologie: pohyb, osobní metabolismus, zdraví, lokální akce
            foreach (var party in Parties.ToList())
            {
                party.UpdateShortTermGoal(GlobalTick, Parties, Map);
                party.ProcessTick(Map, GlobalTick);
                party.ApplyPartySkillEffects(GlobalTick);
            }

            // 2. Události na mapě (vymřelé skupiny, vzpoury, příjezdy, opuštěné tábory, setkání, hordy)
            DetectWipedOutParties();
            DetectMutinies();
            DetectSpecialDetachmentArrivals();
            DetectAbandonedCampEntries();
            DetectEncounters();
            DetectZombieHordes();

            await DrainEventQueueAsync();

            // Úklid skupin, které případně vymřely během bojů/hord/vzpour
            DetectWipedOutParties();
            await DrainEventQueueAsync();

            // 3. Spojité procesy v táborech + emise logistických eventů (elektřina, role, zásoby, příležitosti)
            ProcessCamps();
            await DrainEventQueueAsync();

            // 4. Návraty výprav/karavan/nájezdníků (při sloučení rovnou vyvolají přepočet rolí)
            DetectDetachmentReturns();
            await DrainEventQueueAsync();

            // 5. Dlouhodobé strategické cíle (při startu projektu rovnou vyvolají přepočet rolí a logistiku)
            DetectLongTermGoalDecisions();
            await DrainEventQueueAsync();
        }

        private void DetectWipedOutParties()
        {
            foreach (var party in Parties.ToList())
            {
                if (party.Members.All(m => m.CurrentState == EntityState.Dead))
                {
                    EnqueueIfMissing(
                        new PartyWipedOutEvent(GlobalTick, party),
                        e => e.WipedParty == party);
                }
            }
        }

        private void ProcessCamps()
        {
            for (int x = 0; x < WorldMap.MAP_SIZE; x++)
            {
                for (int y = 0; y < WorldMap.MAP_SIZE; y++)
                {
                    var chunk = Map.Chunks[x, y];
                    var camp = chunk.Camp;
                    if (camp == null) continue;

                    var owner = Parties.FirstOrDefault(p =>
                        p.Id == camp.OwnerPartyId &&
                        p.Members.Any(m => m.CurrentState != EntityState.Dead));

                    // Pojistka pro tábory, jejichž majitel zmizel jinou cestou (např. zotročením celé posádky)
                    if (owner == null && !camp.IsAbandoned)
                    {
                        EnqueueIfMissing(
                            new PartyWipedOutEvent(GlobalTick, null, camp),
                            e => e.OrphanedCamp?.Id == camp.Id);
                        continue;
                    }

                    if (camp.IsAbandoned)
                    {
                        camp.ProcessFoodSpoilage(GlobalTick);
                        camp.ProcessAbandonedDecay(GlobalTick);

                        if (camp.Structures.Count == 0 && camp.Storage.Count == 0)
                            chunk.Camp = null;

                        continue;
                    }

                    bool ownerAtHome = owner != null && owner.IsAtHome;

                    // 1. Změna stavu posádky / potřeb -> přepočet rolí a pracovníků přes event
                    if (camp.HasRosterStateChanged(owner, Parties))
                    {
                        EnqueueIfMissing(
                            new CampRosterChangedEvent(GlobalTick, camp, owner),
                            e => e.Camp.Id == camp.Id);
                    }

                    if (ownerAtHome)
                    {
                        // 2. Elektřina a palivo -> při změně stavu sítě okamžitý event
                        bool powerChanged = camp.ProcessPowerUpkeep(GlobalTick);
                        if (powerChanged)
                        {
                            EnqueueIfMissing(
                                new CampPowerChangedEvent(GlobalTick, camp, owner),
                                e => e.Camp.Id == camp.Id);
                        }

                        camp.ProcessFoodSpoilage(GlobalTick);
                        camp.ProcessMaintenance(GlobalTick, owner!);
                        camp.ProcessFarmerProduction(GlobalTick, owner!);
                        camp.ProcessContagion(GlobalTick, owner!);

                        // 3. Logistika a příležitostné výpravy (jen pokud není jiný oddíl venku)
                        bool hasDetachmentOut = Parties.Any(p =>
                            p.ParentPartyId == owner!.Id &&
                            p.Members.Any(m => m.CurrentState != EntityState.Dead));

                        if (!hasDetachmentOut)
                        {
                            string? shortage = camp.GetActiveLogisticsShortage(owner!);
                            if (shortage != null)
                            {
                                EnqueueIfMissing(
                                    new CampResourceLowEvent(GlobalTick, camp, owner!, shortage),
                                    e => e.Camp.Id == camp.Id);
                            }
                            else if (camp.CanConsiderOpportunityDispatch(owner!, GlobalTick))
                            {
                                EnqueueIfMissing(
                                    new CampOpportunityDispatchEvent(GlobalTick, camp, owner!),
                                    e => e.Camp.Id == camp.Id);
                            }
                        }
                    }
                    else
                    {
                        camp.ProcessFoodSpoilage(GlobalTick);
                    }

                    if (camp.Structures.Count > 0)
                    {
                        var partiesHere = Parties
                            .Where(p => p.CurrentChunkX == x && p.CurrentChunkY == y)
                            .ToList();
                        camp.ProcessStructureEffects(GlobalTick, partiesHere, owner);
                    }
                }
            }
        }

        private async Task DrainEventQueueAsync()
        {
            while (EventQueue.Count > 0)
            {
                var ev = EventQueue.Dequeue();
                await ev.ExecuteAsync(this);
            }
        }

       

        private void DetectSpecialDetachmentArrivals()
        {
            foreach (var party in Parties.ToList())
            {
                if (!party.Members.Any(m => m.CurrentState != EntityState.Dead)) continue;

                if (party.Behavior is TradeCaravanBehavior caravan && !caravan.TradeCompleted &&
                    party.CurrentChunkX == caravan.TargetCampX && party.CurrentChunkY == caravan.TargetCampY)
                {
                    EventQueue.Enqueue(new CaravanArrivedEvent(GlobalTick, party));
                }
                else if (party.Behavior is RaiderBehavior raider && !raider.RaidCompleted &&
                         party.CurrentChunkX == raider.TargetCampX && party.CurrentChunkY == raider.TargetCampY)
                {
                    EventQueue.Enqueue(new RaidersArrivedEvent(GlobalTick, party));
                }
            }
        }

        private void DetectAbandonedCampEntries()
        {
            foreach (var party in Parties.ToList())
            {
                if (!party.Members.Any(m => m.CurrentState != EntityState.Dead)) continue;
                if (party.Members.Any(m => m.CurrentState == EntityState.Confrontation || m.CurrentState == EntityState.Fleeing)) continue;

                var chunk = Map.GetChunk(party.CurrentChunkX, party.CurrentChunkY);
                if (chunk?.Camp != null && chunk.Camp.IsAbandoned)
                {
                    EventQueue.Enqueue(new AbandonedCampEnteredEvent(GlobalTick, party, chunk));
                }
            }
        }

        private void DetectDetachmentReturns()
        {
            foreach (var party in Parties.ToList())
            {
                if (!party.IsExpedition) continue;

                var parent = Parties.FirstOrDefault(p => p.Id == party.ParentPartyId);
                bool parentAlive = parent != null && parent.Members.Any(m => m.CurrentState != EntityState.Dead);

                if (!parentAlive)
                {
                    party.ParentPartyId = null;
                    party.SetBehavior(new NomadBehavior());
                    party.UpdatePartyStructure();
                    continue;
                }

                if (party.IsAtHome && party.ShortTermGoal.Type == ShortTermGoalType.ReturnToCamp)
                {
                    EventQueue.Enqueue(new DetachmentReturnedEvent(GlobalTick, party, parent!));
                }
            }
        }

        private void DetectLongTermGoalDecisions()
        {
            foreach (var party in Parties.ToList())
            {
                if (party.IsExpedition) continue;
                if (!party.Members.Any(m => m.CurrentState != EntityState.Dead)) continue;
                if (party.Members.Any(m => m.CurrentState == EntityState.Confrontation)) continue;
                if (party.CurrentProject != null) continue;
                if (GlobalTick < party.LongTermGoal.ExpiresAtTick) continue;

                EventQueue.Enqueue(new ChooseLongTermGoalEvent(GlobalTick, party));
            }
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

                        bool isCaravanAtTargetHost =
                            (partyA.Behavior is TradeCaravanBehavior cA && partyA.CurrentChunkX == cA.TargetCampX && partyA.CurrentChunkY == cA.TargetCampY && partyB.HomeCampId == Map.GetChunk(cA.TargetCampX, cA.TargetCampY)?.Camp?.Id) ||
                            (partyB.Behavior is TradeCaravanBehavior cB && partyB.CurrentChunkX == cB.TargetCampX && partyB.CurrentChunkY == cB.TargetCampY && partyA.HomeCampId == Map.GetChunk(cB.TargetCampX, cB.TargetCampY)?.Camp?.Id);

                        bool isRaiderAtTarget =
                            (partyA.Behavior is RaiderBehavior rA && !rA.RaidCompleted && partyA.CurrentChunkX == rA.TargetCampX && partyA.CurrentChunkY == rA.TargetCampY) ||
                            (partyB.Behavior is RaiderBehavior rB && !rB.RaidCompleted && partyB.CurrentChunkX == rB.TargetCampX && partyB.CurrentChunkY == rB.TargetCampY);

                        if (isCaravanAtTargetHost || isRaiderAtTarget) continue;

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
        public void EnqueueIfMissing<T>(T ev, Func<T, bool> predicate) where T : GameEvent
        {
            if (EventQueue.OfType<T>().Any(predicate)) return;
            EventQueue.Enqueue(ev);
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
                    if (camp == null || camp.IsAbandoned) continue;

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