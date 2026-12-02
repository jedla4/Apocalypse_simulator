using zombie_hra.Entity;

namespace zombie_hra
{
    /// <summary>
    /// Reaguje na změnu výkonu sítě (výpadek nebo restart generátoru).
    /// Okamžitě přepočítá obsluhu budov a při nízkém palivu vyvolá zásobování.
    /// </summary>
    public class CampPowerChangedEvent : GameEvent
    {
        public Camp Camp { get; }
        public Party? Owner { get; }

        public CampPowerChangedEvent(int tick, Camp camp, Party? owner) : base(tick)
        {
            Camp = camp;
            Owner = owner;
        }

        public override Task ExecuteAsync(GameEngine engine)
        {
            if (Camp.IsAbandoned) return Task.CompletedTask;

            var activeOwner = (Owner != null && Owner.IsAtHome && Owner.Members.Any(m => m.CurrentState != EntityState.Dead))
                ? Owner
                : null;

            Camp.AssignWorkersToStructures(activeOwner);

            if (activeOwner != null && Camp.GetLowFuelItemKey() != null)
            {
                engine.EnqueueIfMissing(
                    new CampRosterChangedEvent(TriggeredAtTick, Camp, activeOwner),
                    e => e.Camp.Id == Camp.Id);

                engine.EnqueueIfMissing(
                    new CampResourceLowEvent(TriggeredAtTick, Camp, activeOwner, "fuel"),
                    e => e.Camp.Id == Camp.Id);
            }

            EventDescription = $"Tick {TriggeredAtTick}: Power grid updated in {Camp.Name}.";
            return Task.CompletedTask;
        }
    }
}