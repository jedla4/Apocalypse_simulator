using zombie_hra.Entity;

namespace zombie_hra
{
    /// <summary>
    /// Přepočítá táborové role a obsazení budov jen ve chvíli, kdy se reálně změnila situace.
    /// </summary>
    public class CampRosterChangedEvent : GameEvent
    {
        public Camp Camp { get; }
        public Party? Owner { get; }

        public CampRosterChangedEvent(int tick, Camp camp, Party? owner) : base(tick)
        {
            Camp = camp;
            Owner = owner;
        }

        public override Task ExecuteAsync(GameEngine engine)
        {
            if (Camp.IsAbandoned) return Task.CompletedTask;

            bool ownerHomeAndAlive = Owner != null
                && engine.Parties.Contains(Owner)
                && Owner.IsAtHome
                && Owner.Members.Any(m => m.CurrentState != EntityState.Dead);

            if (ownerHomeAndAlive)
            {
                Camp.ReassignRoles(Owner!, engine.Parties);
                Camp.AssignWorkersToStructures(Owner!);
            }
            else
            {
                Camp.AssignWorkersToStructures(null);
            }

            EventDescription = $"Tick {TriggeredAtTick}: Updated camp roster for {Camp.Name}.";
            return Task.CompletedTask;
        }
    }
}