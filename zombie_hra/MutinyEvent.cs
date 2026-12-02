using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using zombie_hra.Config;
using zombie_hra.Entity;

namespace zombie_hra
{
    public class MutinyEvent : GameEvent
    {
        public Party TargetParty { get; }

        public MutinyEvent(int triggeredAtTick, Party party) : base(triggeredAtTick)
        {
            TargetParty = party;
        }

        public override async Task ExecuteAsync(GameEngine engine)
        {
            var leader = TargetParty.Members.FirstOrDefault(m => m.Role == PartyRole.Leader && m.CurrentState != EntityState.Dead);
            var rebels = TargetParty.Members.Where(m => m.Role != PartyRole.Leader && m.CurrentState != EntityState.Dead).ToList();

            if (leader == null || rebels.Count == 0)
            {
                ResetStatesToExploring(TargetParty);
                return;
            }

            var decision = await LlmService.DecideMutinyAsync(TargetParty, leader, rebels);

            if (decision != null)
            {
                SimulationLog.Add("LLM", $"[MUTINY - {decision.Action}] \"{decision.Dialogue}\" ({decision.Reason})", TriggeredAtTick);
            }
            else
            {
                decision = CreateFallbackDecision(engine, leader, rebels);
                SimulationLog.Add("SYSTEM", $"[OFFLINE MUTINY - {decision.Action}] {decision.Reason}", TriggeredAtTick);
            }

            switch (decision.Action)
            {
                case "EXECUTE":
                    ResolveExecute(leader, rebels, decision.Reason);
                    break;

                case "EXILE":
                    ResolveExile(engine, leader, rebels, decision.Reason);
                    break;

                case "COMPROMISE":
                    ResolveCompromise(leader, rebels, decision.Reason);
                    break;

                case "CRUSH":
                    ResolveCrush(engine, leader, rebels, decision.Reason);
                    break;

                default:
                    ResolveExecute(leader, rebels, decision.Reason);
                    break;
            }
        }

        private MutinyDecision CreateFallbackDecision(GameEngine engine, NpcEntity leader, List<NpcEntity> rebels)
        {
            double avgDespair = rebels.Average(r => r.Stats.Despair);
            bool hasSlaves = rebels.Any(r => r.Role == PartyRole.Slave);

            int wExecute = (avgDespair > 85 ? 40 : 25) + (hasSlaves ? 15 : 0);
            int wExile = 30;
            int wCompromise = hasSlaves ? 10 : 25;
            int wCrush = leader.Stats.Courage > 70 ? 25 : 10;

            if (rebels.Any(r => r.HasTrait(NpcTrait.Ruthless) || r.HasTrait(NpcTrait.Vengeful)))
                wExecute += 25;

            if (rebels.Any(r => r.HasTrait(NpcTrait.Altruistic) || r.HasTrait(NpcTrait.Forgiving)))
            {
                wExile += 20;
                wCompromise += 15;
            }

            if (leader.HasTrait(NpcTrait.Aggressive) || leader.HasTrait(NpcTrait.Ruthless))
                wCrush += 20;

            if (leader.HasTrait(NpcTrait.Cowardly) || leader.HasTrait(NpcTrait.Submissive))
                wCompromise += 25;

            int roll = engine.Random.Next(wExecute + wExile + wCompromise + wCrush);

            if (roll < wExecute)
                return new MutinyDecision { Action = "EXECUTE", Reason = MemoryTemplates.Fallback.MutinyExecute };
            if (roll < wExecute + wExile)
                return new MutinyDecision { Action = "EXILE", Reason = MemoryTemplates.Fallback.MutinyExile };
            if (roll < wExecute + wExile + wCompromise)
                return new MutinyDecision { Action = "COMPROMISE", Reason = MemoryTemplates.Fallback.MutinyCompromise };

            return new MutinyDecision { Action = "CRUSH", Reason = MemoryTemplates.Fallback.MutinyCrush };
        }

        private void ResolveExecute(NpcEntity leader, List<NpcEntity> rebels, string reason)
        {
            leader.Die("Executed during mutiny", TriggeredAtTick);

            var newStrongest = rebels.OrderByDescending(r => r.GetCombatPower()).First();
            if (leader.EquippedWeapon != null)
            {
                newStrongest.TryAddItem(leader.EquippedWeapon);
                leader.EquippedWeapon = null;
            }
            if (leader.EquippedArmor != null)
            {
                newStrongest.TryAddItem(leader.EquippedArmor);
                leader.EquippedArmor = null;
            }
            if (leader.EquippedBackpack != null)
            {
                newStrongest.TryAddItem(leader.EquippedBackpack);
                leader.EquippedBackpack = null;
            }
            foreach (var item in leader.Inventory.ToList())
            {
                newStrongest.TryAddItem(item);
            }
            leader.Inventory.Clear();
            newStrongest.EvaluateAndEquipBestGear();

            foreach (var r in rebels)
            {
                r.Role = PartyRole.Member;
                r.Stats.Despair = Math.Max(0, r.Stats.Despair - 40);
                r.CurrentState = EntityState.Exploring;
                r.AddMemory(TriggeredAtTick, "MUTINY", MemoryTemplates.MutinyExecutedTyrant(leader.Name, reason));
            }

            TargetParty.UpdatePartyStructure();
            SimulationLog.Add("MUTINY", $"Rebels led by {newStrongest.Name} executed tyrant {leader.Name}!", TriggeredAtTick);
            EventDescription = $"Tick {TriggeredAtTick}: Mutiny ended with the execution of {leader.Name}.";
        }

        private void ResolveCrush(GameEngine engine, NpcEntity leader, List<NpcEntity> rebels, string reason)
        {
            leader.TakeCombatHit(engine.Random.Next(5, 20), TriggeredAtTick);
            if (leader.CurrentState != EntityState.Dead)
            {
                leader.CurrentState = EntityState.Exploring;
                leader.AddMemory(TriggeredAtTick, "MUTINY_CRUSHED", MemoryTemplates.MutinyCrushedLeader(reason));
            }

            int killedCount = 0;
            foreach (var r in rebels)
            {
                int dmg = engine.Random.Next(20, 50);
                r.TakeCombatHit(dmg, TriggeredAtTick);

                if (r.CurrentState == EntityState.Dead)
                {
                    killedCount++;
                }
                else
                {
                    r.Stats.Despair = Math.Max(0, r.Stats.Despair - 25);
                    r.CurrentState = EntityState.Exploring;
                    r.ModifyRelationship(leader, trustChange: -40, respectChange: +30);
                    r.AddMemory(TriggeredAtTick, "MUTINY_FAILED", MemoryTemplates.MutinyFailedRebel(leader.Name, reason));
                }
            }

            TargetParty.UpdatePartyStructure();
            string casualtyInfo = killedCount > 0 ? $" ({killedCount} rebel(s) killed)" : "";
            SimulationLog.Add("MUTINY", $"Tyrant {leader.Name} brutally crushed the mutiny!{casualtyInfo}", TriggeredAtTick);
            EventDescription = $"Tick {TriggeredAtTick}: {leader.Name} crushed the mutiny.";
        }

        private void ResolveExile(GameEngine engine, NpcEntity leader, List<NpcEntity> rebels, string reason)
        {
            TargetParty.RemoveMember(leader);

            var exiledParty = new Party(leader);
            engine.Parties.Add(exiledParty);

            int nextX = exiledParty.CurrentChunkX;
            int nextY = exiledParty.CurrentChunkY;
            while (nextX == exiledParty.CurrentChunkX && nextY == exiledParty.CurrentChunkY)
            {
                nextX = Math.Clamp(exiledParty.CurrentChunkX + engine.Random.Next(-1, 2), 0, SimulationConfig.MapSize - 1);
                nextY = Math.Clamp(exiledParty.CurrentChunkY + engine.Random.Next(-1, 2), 0, SimulationConfig.MapSize - 1);
            }

            exiledParty.SetDestination(nextX, nextY);
            leader.CurrentState = EntityState.Fleeing;
            leader.Stats.Despair = Math.Min(100, leader.Stats.Despair + 25);
            leader.AddMemory(TriggeredAtTick, "EXILED", MemoryTemplates.GotExiled(reason));

            foreach (var r in rebels)
            {
                r.Role = PartyRole.Member;
                r.Stats.Despair = Math.Max(0, r.Stats.Despair - 35);
                r.CurrentState = EntityState.Exploring;
                r.ModifyRelationship(leader, trustChange: -60, respectChange: -40);
                leader.ModifyRelationship(r, trustChange: -80, respectChange: -30);
                r.AddMemory(TriggeredAtTick, "MUTINY", MemoryTemplates.MutinyExiledTyrant(leader.Name, reason));
            }

            TargetParty.UpdatePartyStructure();
            exiledParty.UpdatePartyStructure();

            SimulationLog.Add("MUTINY", $"Rebels exiled {leader.Name} from the party! Fleeing toward [{nextX}, {nextY}].", TriggeredAtTick);
            EventDescription = $"Tick {TriggeredAtTick}: {leader.Name} was exiled by their own party.";
        }

        private void ResolveCompromise(NpcEntity leader, List<NpcEntity> rebels, string reason)
        {
            var topRebel = rebels.OrderByDescending(r => r.GetCombatPower()).First();

            if (leader.EquippedWeapon != null)
            {
                topRebel.TryAddItem(leader.EquippedWeapon);
                leader.EquippedWeapon = null;
            }

            leader.CurrentState = EntityState.Exploring;
            leader.AddMemory(TriggeredAtTick, "COMPROMISE", MemoryTemplates.MutinyCompromiseLeader(reason));

            foreach (var r in rebels)
            {
                r.Role = PartyRole.Member;
                r.Stats.Despair = Math.Max(0, r.Stats.Despair - 35);
                r.CurrentState = EntityState.Exploring;
                r.ModifyRelationship(leader, trustChange: +15, respectChange: -15);
                leader.ModifyRelationship(r, trustChange: -10, respectChange: +15);
                r.AddMemory(TriggeredAtTick, "COMPROMISE", MemoryTemplates.MutinyCompromiseRebel(leader.Name, reason));
            }

            TargetParty.UpdatePartyStructure();
            SimulationLog.Add("MUTINY", $"{leader.Name} backed down and surrendered control. The party reached a compromise.", TriggeredAtTick);
            EventDescription = $"Tick {TriggeredAtTick}: Mutiny resolved peacefully via compromise.";
        }

        private void ResetStatesToExploring(Party party)
        {
            foreach (var m in party.Members.Where(m => m.CurrentState != EntityState.Dead))
            {
                m.CurrentState = EntityState.Exploring;
            }
        }
    }
}

