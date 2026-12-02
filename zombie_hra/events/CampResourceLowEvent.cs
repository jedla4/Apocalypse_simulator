using zombie_hra.Entity;

namespace zombie_hra
{
    /// <summary>
    /// Sjednocená logistika při nedostatku paliva, jídla, vstupů pro výrobu nebo surovin projektu.
    /// Zkusí nejdřív obchodní karavanu, jinak vyšle výpravu.
    /// </summary>
    public class CampResourceLowEvent : GameEvent
    {
        public Camp Camp { get; }
        public Party Owner { get; }
        public string ShortageType { get; }

        public CampResourceLowEvent(int tick, Camp camp, Party owner, string shortageType) : base(tick)
        {
            Camp = camp;
            Owner = owner;
            ShortageType = shortageType;
        }

        public override Task ExecuteAsync(GameEngine engine)
        {
            if (Camp.IsAbandoned || !engine.Parties.Contains(Owner)) return Task.CompletedTask;
            if (Owner.IsExpedition || !Owner.IsAtHome) return Task.CompletedTask;
            if (!Owner.Members.Any(m => m.CurrentState != EntityState.Dead)) return Task.CompletedTask;

            // Pokud už je venku jiný oddíl téže frakce, nic dalšího nevysíláme
            if (engine.Parties.Any(p => p.ParentPartyId == Owner.Id && p.Members.Any(m => m.CurrentState != EntityState.Dead)))
                return Task.CompletedTask;

            var detachment = Owner.TrySpawnCaravan(engine.Map, engine.Parties, TriggeredAtTick)
                          ?? Owner.TrySpawnExpedition(engine.Map, engine.Parties, TriggeredAtTick);

            if (detachment != null)
            {
                engine.Parties.Add(detachment);
                // Zbytek posádky doma si hned přerozdělí uvolněná místa v budovách
                engine.EnqueueIfMissing(
                    new CampRosterChangedEvent(TriggeredAtTick, Camp, Owner),
                    e => e.Camp.Id == Camp.Id);

                EventDescription = $"Tick {TriggeredAtTick}: {Camp.Name} dispatched {detachment.DetachmentType} due to {ShortageType} shortage.";
            }

            return Task.CompletedTask;
        }
    }
}