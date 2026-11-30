using zombie_hra;
using zombie_hra.Entity;
using zombie_hra.items;
using zombie_hra.map;

public class ZombieHordeEvent : GameEvent
{
    public Camp TargetCamp { get; }
    public ChunkType Biome { get; }

    public ZombieHordeEvent(int tick, Camp camp, ChunkType biome) : base(tick)
    {
        TargetCamp = camp;
        Biome = biome;
    }

    public override Task ExecuteAsync(GameEngine engine)
    {
        var rnd = engine.Random;

        var defendersParties = engine.Parties
            .Where(p => p.CurrentChunkX == TargetCamp.ChunkX
                     && p.CurrentChunkY == TargetCamp.ChunkY
                     && p.Members.Any(m => m.CurrentState != EntityState.Dead))
            .ToList();

        var defenders = defendersParties
            .SelectMany(p => p.Members)
            .Where(m => m.CurrentState != EntityState.Dead)
            .ToList();

        if (defenders.Count == 0) return Task.CompletedTask;

        TargetCamp.RecalculateMetrics();

        int biomeBase = Biome switch
        {
            ChunkType.City => 90,
            ChunkType.Town => 65,
            ChunkType.Village => 45,
            _ => 35
        };

        int escalation = Math.Min(60, TriggeredAtTick / 3);
        int rawHorde = biomeBase + (defenders.Count * 10) + (TargetCamp.Structures.Count * 8) + escalation + rnd.Next(-15, 21);
        int hordeStrength = Math.Max(15, rawHorde - TargetCamp.Metrics.HordeReduction);
        int defenseRating = TargetCamp.GetDefenseRating(defendersParties);

        var frontLine = defenders
            .OrderByDescending(m => TargetCamp.GetRole(m.Id) == CampRole.Guard ? 1 : 0)
            .ThenByDescending(m => m.GetCombatPower())
            .ToList();

        if (defenseRating >= hordeStrength)
        {
            // OBRANA USPĚLA (pasti se přesto lehce opotřebí)
            TargetCamp.ApplyHordeDamage(breachOverrun: 0, rnd);

            int margin = defenseRating - hordeStrength;
            int injuredCount = 0;

            if (margin < 35)
            {
                int hits = Math.Min(frontLine.Count, margin < 15 ? 2 : 1);
                for (int i = 0; i < hits; i++)
                {
                    var target = frontLine[i];
                    target.TakeCombatHit(rnd.Next(8, 22), TriggeredAtTick);
                    if (target.CurrentState != EntityState.Dead) injuredCount++;
                }
            }

            foreach (var d in defenders.Where(m => m.CurrentState != EntityState.Dead))
            {
                d.Stats.Despair = Math.Max(0, d.Stats.Despair - 5);
                d.AddMemory(TriggeredAtTick, "HORDE", $"We successfully defended {TargetCamp.Name} against a zombie horde.");
            }

            string woundInfo = injuredCount > 0 ? $" ({injuredCount} defender(s) wounded)" : " with no casualties";
            SimulationLog.Add("HORDE", $"{TargetCamp.Name} repelled a zombie horde (Def {defenseRating} vs Horde {hordeStrength}){woundInfo}!", TriggeredAtTick);
            EventDescription = $"Tick {TriggeredAtTick}: {TargetCamp.Name} repelled a zombie horde.";
        }
        else
        {
            // OBRANA PROLOMENA -> poškození integrity obranných staveb
            int overrun = hordeStrength - defenseRating;
            var destroyed = TargetCamp.ApplyHordeDamage(breachOverrun: overrun, rnd);

            int targetsHit = Math.Min(frontLine.Count, Math.Max(2, overrun / 20 + 1));
            int killed = 0;

            for (int i = 0; i < targetsHit; i++)
            {
                var victim = frontLine[i];
                int dmg = rnd.Next(20, 48);
                victim.TakeCombatHit(dmg, TriggeredAtTick);

                if (victim.CurrentState == EntityState.Dead)
                {
                    killed++;
                }
                else if (!victim.Conditions.Any(c => c.Type == ConditionType.Infection) && rnd.Next(100) < 35)
                {
                    victim.AddCondition(new HealthCondition(ConditionType.Infection, "Infected Bite/Scratch", 20));
                    SimulationLog.Add("HEALTH", $"{victim.Name} got an Infected Bite/Scratch during the horde attack!", TriggeredAtTick);
                }
            }

            int lostFood = 0;
            for (int i = TargetCamp.Storage.Count - 1; i >= 0 && lostFood < 3; i--)
            {
                if (TargetCamp.Storage[i].Category == ItemCategory.Food)
                {
                    TargetCamp.Storage.RemoveAt(i);
                    lostFood++;
                }
            }

            foreach (var d in defenders.Where(m => m.CurrentState != EntityState.Dead))
            {
                d.Stats.Despair = Math.Min(100, d.Stats.Despair + 15);
                d.AddMemory(TriggeredAtTick, "HORDE", $"A zombie horde breached {TargetCamp.Name}!");
            }

            string extra = "";
            if (destroyed.Count > 0) extra += $" Destroyed: {string.Join(", ", destroyed)}!";
            if (killed > 0) extra += $" {killed} killed.";
            if (lostFood > 0) extra += $" {lostFood} food lost.";

            SimulationLog.Add("HORDE", $"BREACH! Zombie horde overran {TargetCamp.Name} (Def {defenseRating} vs Horde {hordeStrength})!{extra}", TriggeredAtTick);
            EventDescription = $"Tick {TriggeredAtTick}: Zombie horde breached {TargetCamp.Name}.";
        }

        foreach (var p in defendersParties)
            p.UpdatePartyStructure();

        return Task.CompletedTask;
    }
}