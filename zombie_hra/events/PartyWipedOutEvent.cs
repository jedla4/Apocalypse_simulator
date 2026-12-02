using zombie_hra.Entity;

namespace zombie_hra
{
    /// <summary>
    /// Řeší vymření skupiny nebo ztrátu majitele tábora (dědění přeživším oddílem, nebo opuštění tábora)
    /// a uklidí mrtvou skupinu ze seznamu Parties.
    /// </summary>
    public class PartyWipedOutEvent : GameEvent
    {
        public Party? WipedParty { get; }
        public Camp? OrphanedCamp { get; }

        public PartyWipedOutEvent(int tick, Party? wipedParty, Camp? orphanedCamp = null) : base(tick)
        {
            WipedParty = wipedParty;
            OrphanedCamp = orphanedCamp;
        }

        public override Task ExecuteAsync(GameEngine engine)
        {
            Camp? camp = OrphanedCamp;

            if (camp == null && WipedParty != null && WipedParty.HomeChunkX.HasValue && WipedParty.HomeChunkY.HasValue)
            {
                var candidate = engine.Map.GetChunk(WipedParty.HomeChunkX.Value, WipedParty.HomeChunkY.Value)?.Camp;
                if (candidate != null && candidate.OwnerPartyId == WipedParty.Id)
                    camp = candidate;
            }

            if (camp != null && !camp.IsAbandoned)
            {
                var survivingDetachment = engine.Parties.FirstOrDefault(p =>
                    p != WipedParty &&
                    p.HomeCampId == camp.Id &&
                    p.Members.Any(m => m.CurrentState != EntityState.Dead));

                if (survivingDetachment != null)
                {
                    survivingDetachment.ParentPartyId = null;
                    survivingDetachment.SetBehavior(new NomadBehavior());
                    survivingDetachment.SetDestination(camp.ChunkX, camp.ChunkY);
                    camp.OwnerPartyId = survivingDetachment.Id;
                    SimulationLog.Add("CAMP", $"Surviving detachment inherited {camp.Name}!", TriggeredAtTick);
                }
                else
                {
                    camp.MarkAbandoned(TriggeredAtTick);
                }
            }

            if (WipedParty != null)
            {
                engine.Parties.Remove(WipedParty);
            }

            EventDescription = $"Tick {TriggeredAtTick}: Resolved party wipeout / camp ownership transfer.";
            return Task.CompletedTask;
        }
    }
}