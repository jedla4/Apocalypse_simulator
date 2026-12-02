using zombie_hra.Entity;

namespace zombie_hra
{
    public class RaidersArrivedEvent : GameEvent
    {
        public Party RaiderParty { get; }

        public RaidersArrivedEvent(int tick, Party raiderParty) : base(tick)
        {
            RaiderParty = raiderParty;
        }

        public override Task ExecuteAsync(GameEngine engine)
        {
            if (RaiderParty.Behavior is not RaiderBehavior raider || raider.RaidCompleted)
                return Task.CompletedTask;

            var alive = RaiderParty.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (alive.Count == 0) return Task.CompletedTask;

            var targetCamp = engine.Map.GetChunk(raider.TargetCampX, raider.TargetCampY)?.Camp;
            if (targetCamp == null)
            {
                raider.RaidCompleted = true;
                return Task.CompletedTask;
            }

            var defender = engine.Parties.FirstOrDefault(p =>
                !p.IsSameFactionAs(RaiderParty)
                && p.CurrentChunkX == raider.TargetCampX
                && p.CurrentChunkY == raider.TargetCampY
                && p.Members.Any(m => m.CurrentState != EntityState.Dead));

            // Tábor je bráněný -> spustíme boj přes EncounterEvent
            if (defender != null)
            {
                RaiderParty.CancelDestination();
                defender.CancelDestination();

                foreach (var m in alive) m.CurrentState = EntityState.Confrontation;
                foreach (var m in defender.Members.Where(m => m.CurrentState != EntityState.Dead))
                    m.CurrentState = EntityState.Confrontation;

                engine.EventQueue.Enqueue(new EncounterEvent(TriggeredAtTick, RaiderParty, defender));
                return Task.CompletedTask;
            }

            // Tábor je prázdný -> rovnou rabují sklad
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
            SimulationLog.Add("COMBAT", $"Raiders led by {alive.First().Name} pillaged undefended {targetCamp.Name} and stole {stolen} item(s)!", TriggeredAtTick);
            EventDescription = $"Tick {TriggeredAtTick}: Raiders pillaged {targetCamp.Name}.";
            return Task.CompletedTask;
        }
    }
}