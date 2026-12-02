using zombie_hra.Entity;

namespace zombie_hra
{
    public class DetachmentReturnedEvent : GameEvent
    {
        public Party Detachment { get; }
        public Party ParentParty { get; }

        public DetachmentReturnedEvent(int tick, Party detachment, Party parentParty) : base(tick)
        {
            Detachment = detachment;
            ParentParty = parentParty;
        }

        public override Task ExecuteAsync(GameEngine engine)
        {
            if (!engine.Parties.Contains(Detachment) || !engine.Parties.Contains(ParentParty))
                return Task.CompletedTask;

            bool parentAlive = ParentParty.Members.Any(m => m.CurrentState != EntityState.Dead);
            if (!parentAlive) return Task.CompletedTask;

            var homeChunk = engine.Map.GetChunk(Detachment.CurrentChunkX, Detachment.CurrentChunkY);
            if (homeChunk == null) return Task.CompletedTask;

            ParentParty.AbsorbExpedition(Detachment, homeChunk, TriggeredAtTick);
            if (homeChunk.Camp != null)
            {
                engine.EnqueueIfMissing(
                    new CampRosterChangedEvent(TriggeredAtTick, homeChunk.Camp, ParentParty),
                    e => e.Camp.Id == homeChunk.Camp.Id);
            }
            engine.Parties.Remove(Detachment);

            EventDescription = $"Tick {TriggeredAtTick}: Detachment merged back into camp.";
            return Task.CompletedTask;
        }
    }
}