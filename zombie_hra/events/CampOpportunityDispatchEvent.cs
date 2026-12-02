using zombie_hra.Entity;

namespace zombie_hra
{
    /// <summary>
    /// Proaktivní vyslání oddílu po uplynutí cooldownu (nájezdníci nebo mírový průzkum pro blueprinty/výbavu).
    /// </summary>
    public class CampOpportunityDispatchEvent : GameEvent
    {
        public Camp Camp { get; }
        public Party Owner { get; }

        public CampOpportunityDispatchEvent(int tick, Camp camp, Party owner) : base(tick)
        {
            Camp = camp;
            Owner = owner;
        }

        public override Task ExecuteAsync(GameEngine engine)
        {
            if (Camp.IsAbandoned || !engine.Parties.Contains(Owner)) return Task.CompletedTask;
            if (Owner.IsExpedition || !Owner.IsAtHome) return Task.CompletedTask;
            if (!Owner.Members.Any(m => m.CurrentState != EntityState.Dead)) return Task.CompletedTask;

            if (engine.Parties.Any(p => p.ParentPartyId == Owner.Id && p.Members.Any(m => m.CurrentState != EntityState.Dead)))
                return Task.CompletedTask;

            var detachment = Owner.TrySpawnRaiders(engine.Map, engine.Parties, TriggeredAtTick)
                          ?? Owner.TrySpawnExpedition(engine.Map, engine.Parties, TriggeredAtTick);

            if (detachment != null)
            {
                engine.Parties.Add(detachment);
                engine.EnqueueIfMissing(
                    new CampRosterChangedEvent(TriggeredAtTick, Camp, Owner),
                    e => e.Camp.Id == Camp.Id);

                EventDescription = $"Tick {TriggeredAtTick}: {Camp.Name} dispatched proactive {detachment.DetachmentType}.";
            }

            return Task.CompletedTask;
        }
    }
}