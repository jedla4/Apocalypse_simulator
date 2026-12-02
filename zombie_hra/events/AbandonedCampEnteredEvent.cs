using zombie_hra.map;

namespace zombie_hra
{
    public class AbandonedCampEnteredEvent : GameEvent
    {
        public Party EnteringParty { get; }
        public MapChunk Chunk { get; }

        public AbandonedCampEnteredEvent(int tick, Party party, MapChunk chunk) : base(tick)
        {
            EnteringParty = party;
            Chunk = chunk;
        }

        public override Task ExecuteAsync(GameEngine engine)
        {
            if (!engine.Parties.Contains(EnteringParty)) return Task.CompletedTask;
            if (Chunk.Camp == null || !Chunk.Camp.IsAbandoned) return Task.CompletedTask;

            EnteringParty.HandleAbandonedCampInteraction(Chunk, TriggeredAtTick);

            if (!Chunk.Camp.IsAbandoned && Chunk.Camp.OwnerPartyId == EnteringParty.Id)
            {
                engine.EnqueueIfMissing(
                    new CampRosterChangedEvent(TriggeredAtTick, Chunk.Camp, EnteringParty),
                    e => e.Camp.Id == Chunk.Camp.Id);
            }

            EventDescription = $"Tick {TriggeredAtTick}: Party interacted with abandoned camp.";
            return Task.CompletedTask;
        }
    }
}