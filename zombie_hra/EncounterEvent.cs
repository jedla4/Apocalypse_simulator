using System;
using System.Linq;
using System.Threading.Tasks;
using zombie_hra.Config;
using zombie_hra.Entity;
using zombie_hra.items;

namespace zombie_hra
{
    public class EncounterEvent : GameEvent
    {
        public Party PartyA { get; private set; }
        public Party PartyB { get; private set; }

        public EncounterEvent(int tick, Party partyA, Party partyB) : base(tick)
        {
            PartyA = partyA;
            PartyB = partyB;
        }

        public override async Task ExecuteAsync(GameEngine engine)
        {
            var aliveA = PartyA.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            var aliveB = PartyB.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            if (aliveA.Count == 0 || aliveB.Count == 0) return;

            // Nájezdní oddíl nikdy nevyjednává o alianci -> rovnou útočí a pak se vrací domů
            if (PartyA.Behavior is RaiderBehavior raiderA || PartyB.Behavior is RaiderBehavior raiderB)
            {
                ResolveCombat(engine, PartyA, PartyB);
                if (PartyA.Behavior is RaiderBehavior rA) rA.RaidCompleted = true;
                if (PartyB.Behavior is RaiderBehavior rB) rB.RaidCompleted = true;
                return;
            }

            var decision = await LlmService.DecideEncounterAsync(PartyA, PartyB);

            if (decision != null)
            {
                SimulationLog.Add("LLM", $"[{decision.Action}] \"{decision.Dialogue}\" ({decision.Reason})", TriggeredAtTick);
            }
            else
            {
                decision = CreateFallbackDecision(engine, PartyA, PartyB);
                SimulationLog.Add("SYSTEM", $"[OFFLINE AI - {decision.Action}] {decision.Reason}", TriggeredAtTick);
            }

            if (decision.Action == "ALLY" && (PartyA.ParentPartyId.HasValue || PartyB.ParentPartyId.HasValue))
            {
                decision.Action = "TRADE";
            }

            switch (decision.Action)
            {
                case "ATTACK":
                    ResolveCombat(engine, PartyA, PartyB);
                    break;

                case "ALLY":
                    ResolveAlliance(engine, PartyA, PartyB, decision.Reason);
                    break;

                case "TRADE":
                    ResolveTrade(engine, PartyA, PartyB, decision.Reason);
                    break;

                case "EXTORT":
                    ResolveExtort(engine, PartyA, PartyB, decision.Initiator, decision.Reason);
                    break;

                default:
                    ResolveIgnore(engine, PartyA, PartyB, decision.Reason);
                    break;
            }
        }

        private EncounterDecision CreateFallbackDecision(GameEngine engine, Party partyA, Party partyB)
        {
            int powerA = partyA.Members.Where(m => m.CurrentState != EntityState.Dead).Sum(m => m.GetCombatPower());
            int powerB = partyB.Members.Where(m => m.CurrentState != EntityState.Dead).Sum(m => m.GetCombatPower());

            string strongerSide = powerA >= powerB ? "A" : "B";
            bool hasAutocracy = partyA.Governance == GovernanceType.Autocracy || partyB.Governance == GovernanceType.Autocracy;
            bool hasSolo = partyA.Governance == GovernanceType.Solo || partyB.Governance == GovernanceType.Solo;

            int wAttack = hasAutocracy ? 35 : 15;
            int wExtort = hasAutocracy ? 30 : 5;
            int wTrade = 25;
            int wAlly = hasSolo ? 30 : (hasAutocracy ? 5 : 20);
            int wIgnore = 20;

            var leaderA = partyA.Members.First(m => m.CurrentState != EntityState.Dead);
            var leaderB = partyB.Members.First(m => m.CurrentState != EntityState.Dead);
            var leaders = new[] { leaderA, leaderB };

            // Vzájemná důvěra mezi vůdci
            int trustAB = leaderA.Relationships.TryGetValue(leaderB.Id, out var rAB) ? rAB.Trust : 0;
            int trustBA = leaderB.Relationships.TryGetValue(leaderA.Id, out var rBA) ? rBA.Trust : 0;
            int avgTrust = (trustAB + trustBA) / 2;

            if (avgTrust >= 20)
            {
                wAlly += 70;
                wAttack = 0;
                wExtort = 0;
            }
            else if (avgTrust <= -20)
            {
                wAttack += 35;
                wAlly = Math.Max(0, wAlly - 25);
            }

            bool aNeedsMedic = partyA.Members.Any(m => m.CurrentState != EntityState.Dead && (m.Conditions.Count > 0 || m.Stats.Blood < 80));
            bool bHasMedic = partyB.Members.Any(m => m.CurrentState != EntityState.Dead && m.Skills.Medicine >= 4);

            bool bNeedsMedic = partyB.Members.Any(m => m.CurrentState != EntityState.Dead && (m.Conditions.Count > 0 || m.Stats.Blood < 80));
            bool aHasMedic = partyA.Members.Any(m => m.CurrentState != EntityState.Dead && m.Skills.Medicine >= 4);

            if ((aNeedsMedic && bHasMedic) || (bNeedsMedic && aHasMedic))
                wAlly += 25;

            if (leaders.Any(l => l.Skills.Charisma >= 4))
            {
                wAlly += 15;
                wTrade += 15;
            }

            if (leaders.Any(l => l.HasTrait(NpcTrait.Ruthless) || l.HasTrait(NpcTrait.Vengeful)))
                wAttack += 20;

            if (leaders.Any(l => l.HasTrait(NpcTrait.Greedy) || l.HasTrait(NpcTrait.Ambitious)))
                wExtort += 15;

            if (leaders.Any(l => l.HasTrait(NpcTrait.Altruistic) || l.HasTrait(NpcTrait.Trusting)))
            {
                wAlly += 25;
                wTrade += 15;
                wAttack = Math.Max(5, wAttack - 10);
            }

            if (leaders.Any(l => l.HasTrait(NpcTrait.Paranoid) || l.HasTrait(NpcTrait.Cowardly)))
            {
                wIgnore += 25;
                wAlly = Math.Max(2, wAlly - 15);
            }

            if (leaders.Any(l => l.HasTrait(NpcTrait.Generous)))
                wTrade += 20;

            int roll = engine.Random.Next(wAttack + wExtort + wTrade + wAlly + wIgnore);

            string action;
            string reason;

            if (roll < wAttack)
            {
                action = "ATTACK";
                reason = MemoryTemplates.Fallback.Attack;
            }
            else if (roll < wAttack + wExtort)
            {
                action = "EXTORT";
                reason = MemoryTemplates.Fallback.Extort;
            }
            else if (roll < wAttack + wExtort + wTrade)
            {
                action = "TRADE";
                reason = MemoryTemplates.Fallback.Trade;
            }
            else if (roll < wAttack + wExtort + wTrade + wAlly)
            {
                action = "ALLY";
                reason = MemoryTemplates.Fallback.Ally;
            }
            else
            {
                action = "IGNORE";
                reason = MemoryTemplates.Fallback.Ignore;
            }

            return new EncounterDecision
            {
                Action = action,
                Initiator = strongerSide,
                Dialogue = "",
                Reason = reason
            };
        }

        private void ResolveCombat(GameEngine engine, Party partyA, Party partyB)
        {
            var rnd = engine.Random;
            var aliveA = partyA.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            var aliveB = partyB.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();

            var chunk = engine.Map.GetChunk(partyA.CurrentChunkX, partyA.CurrentChunkY);
            var camp = chunk?.Camp;

            camp?.RecalculateMetrics();
            int campBonusA = (camp != null && partyA.HomeCampId == camp.Id) ? (10 + camp.Metrics.DefenseBonus) : 0;
            int campBonusB = (camp != null && partyB.HomeCampId == camp.Id) ? (10 + camp.Metrics.DefenseBonus) : 0;

            int powerA = aliveA.Sum(m => m.GetCombatPower()) + campBonusA + rnd.Next(1, 21);
            int powerB = aliveB.Sum(m => m.GetCombatPower()) + campBonusB + rnd.Next(1, 21);

            Party winner = powerA >= powerB ? partyA : partyB;
            Party loser = powerA >= powerB ? partyB : partyA;

            var winnerLeader = winner.Members.First(m => m.CurrentState != EntityState.Dead);
            var loserLeader = loser.Members.First(m => m.CurrentState != EntityState.Dead);

            SimulationLog.Add("COMBAT", $"{partyA.Members[0].Name}'s party clashed with {partyB.Members[0].Name}'s party at [{partyA.CurrentChunkX}, {partyA.CurrentChunkY}]. Winner: {winnerLeader.Name}!", TriggeredAtTick);

            foreach (var w in winner.Members.Where(m => m.CurrentState != EntityState.Dead))
            {
                int dmg = rnd.Next(5, 25);
                w.TakeCombatHit(dmg, TriggeredAtTick);

                if (w.CurrentState != EntityState.Dead)
                {
                    w.CurrentState = EntityState.Exploring;
                    w.AddMemory(TriggeredAtTick, "COMBAT_WIN", MemoryTemplates.CombatWon(loserLeader.Name));
                }
            }

            foreach (var l in loser.Members.Where(m => m.CurrentState != EntityState.Dead))
            {
                int dmg = rnd.Next(25, 65);
                l.TakeCombatHit(dmg, TriggeredAtTick);
                l.Stats.Despair = Math.Min(100, l.Stats.Despair + 20);

                if (l.CurrentState != EntityState.Dead)
                {
                    l.AddMemory(TriggeredAtTick, "COMBAT_LOSS", MemoryTemplates.CombatLost(winnerLeader.Name));
                }
            }

            var survivingWinners = winner.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            var survivingLosers = loser.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();

            // Pokud nájezdníci vyhráli přímo v cizím táboře, vyrabují sklad
            if (camp != null && loser.HomeCampId == camp.Id && winner.HomeCampId != camp.Id && survivingWinners.Count > 0 && camp.Storage.Count > 0)
            {
                int raidedCount = 0;
                for (int i = camp.Storage.Count - 1; i >= 0 && raidedCount < 4; i--)
                {
                    var loot = camp.Storage[i];
                    var carrier = survivingWinners.FirstOrDefault(m => m.TryAddItem(loot));
                    if (carrier != null)
                    {
                        camp.Storage.RemoveAt(i);
                        raidedCount++;
                    }
                }

                if (raidedCount > 0)
                {
                    SimulationLog.Add("CAMP", $"{winnerLeader.Name}'s raiders looted {raidedCount} item(s) from {camp.Name}'s storage!", TriggeredAtTick);
                }
            }

            if (survivingWinners.Count > 0 && survivingLosers.Count > 0)
            {
                int enslavementChance = 30 + ((survivingWinners.Count - survivingLosers.Count) * 10);
                if (winner.Governance == GovernanceType.Autocracy) enslavementChance += 20;

                if (rnd.Next(100) < enslavementChance)
                {
                    var master = survivingWinners[0];
                    SimulationLog.Add("ENSLAVEMENT", $"{master.Name}'s party captured and enslaved {survivingLosers.Count} survivor(s)!", TriggeredAtTick);

                    foreach (var captive in survivingLosers)
                    {
                        captive.CurrentState = EntityState.Exploring;
                        captive.Role = PartyRole.Slave;
                        captive.ModifyRelationship(master, trustChange: -100, respectChange: +100);
                        captive.AddMemory(TriggeredAtTick, "ENSLAVED", MemoryTemplates.Enslaved(master.Name));
                        master.AddMemory(TriggeredAtTick, "TOOK_SLAVE", MemoryTemplates.TookSlave(captive.Name));

                        loser.RemoveMember(captive);
                        winner.AddMember(captive);
                    }

                    engine.Parties.Remove(loser);
                    winner.UpdatePartyStructure();
                }
                else
                {
                    int fleeX = loser.CurrentChunkX;
                    int fleeY = loser.CurrentChunkY;

                    while (fleeX == loser.CurrentChunkX && fleeY == loser.CurrentChunkY)
                    {
                        fleeX = Math.Clamp(loser.CurrentChunkX + rnd.Next(-SimulationConfig.FleeMaxDistance, SimulationConfig.FleeMaxDistance + 1), 0, SimulationConfig.MapSize - 1);
                        fleeY = Math.Clamp(loser.CurrentChunkY + rnd.Next(-SimulationConfig.FleeMaxDistance, SimulationConfig.FleeMaxDistance + 1), 0, SimulationConfig.MapSize - 1);
                    }

                    foreach (var l in survivingLosers)
                    {
                        l.CurrentState = EntityState.Fleeing;
                    }

                    loser.SetDestination(fleeX, fleeY);
                    SimulationLog.Add("COMBAT", $"Defeated survivors flee to [{fleeX}, {fleeY}].", TriggeredAtTick);
                }
            }

            winner.UpdatePartyStructure();
            if (loser.Members.Any(m => m.CurrentState != EntityState.Dead))
            {
                loser.UpdatePartyStructure();
            }

            EventDescription = $"Tick {TriggeredAtTick}: Combat between {winnerLeader.Name} and {loserLeader.Name}.";
        }

        private void ResolveTrade(GameEngine engine, Party partyA, Party partyB, string reason)
        {
            var aliveA = partyA.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            var aliveB = partyB.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            var leaderA = aliveA.First();
            var leaderB = aliveB.First();

            var donorA = aliveA.FirstOrDefault(m => m.Inventory.Count > 0);
            var donorB = aliveB.FirstOrDefault(m => m.Inventory.Count > 0);

            if (donorA != null && donorB != null)
            {
                var itemFromA = donorA.Inventory.FirstOrDefault(i => i.Category == ItemCategory.Food) ?? donorA.Inventory.First();
                var itemFromB = donorB.Inventory.FirstOrDefault(i => i.Category != itemFromA.Category) ?? donorB.Inventory.First();

                donorA.Inventory.Remove(itemFromA);
                leaderB.TryAddItem(itemFromA);

                donorB.Inventory.Remove(itemFromB);
                leaderA.TryAddItem(itemFromB);

                SimulationLog.Add("TRADE", $"{leaderA.Name} traded {itemFromA.Name} for {itemFromB.Name} with {leaderB.Name}'s party.", TriggeredAtTick);
            }
            else
            {
                SimulationLog.Add("TRADE", $"{leaderA.Name} and {leaderB.Name} attempted to trade but had nothing to swap; they exchanged intel instead.", TriggeredAtTick);
            }

            foreach (var m in aliveA)
            {
                m.ModifyRelationship(leaderB, trustChange: +15, respectChange: +10);
                m.AddMemory(TriggeredAtTick, "TRADE", MemoryTemplates.Traded(leaderB.Name, reason));
            }

            foreach (var m in aliveB)
            {
                m.ModifyRelationship(leaderA, trustChange: +15, respectChange: +10);
                m.AddMemory(TriggeredAtTick, "TRADE", MemoryTemplates.Traded(leaderA.Name, reason));
            }

            SeparateParties(engine, partyA, partyB);
            EventDescription = $"Tick {TriggeredAtTick}: {leaderA.Name} and {leaderB.Name} traded supplies.";
        }

        private void ResolveExtort(GameEngine engine, Party partyA, Party partyB, string initiator, string reason)
        {
            var aliveA = partyA.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            var aliveB = partyB.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();

            bool bIsAggressor = string.Equals(initiator, "B", StringComparison.OrdinalIgnoreCase)
                || (string.IsNullOrWhiteSpace(initiator) && aliveB.Sum(m => m.GetCombatPower()) > aliveA.Sum(m => m.GetCombatPower()));

            Party aggressor = bIsAggressor ? partyB : partyA;
            Party victim = bIsAggressor ? partyA : partyB;

            var aggAlive = aggressor.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            var vicAlive = victim.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            var aggLeader = aggAlive.First();
            var vicLeader = vicAlive.First();

            int takenCount = 0;
            foreach (var v in vicAlive)
            {
                while (takenCount < 2 && v.Inventory.Count > 0)
                {
                    var loot = v.Inventory.FirstOrDefault(i => i.Category == ItemCategory.Food) ?? v.Inventory.First();
                    v.Inventory.Remove(loot);
                    aggLeader.TryAddItem(loot);
                    takenCount++;
                }
            }

            SimulationLog.Add("EXTORT", $"{aggLeader.Name} intimidated {vicLeader.Name}'s party and extorted {takenCount} item(s)!", TriggeredAtTick);

            foreach (var a in aggAlive)
            {
                a.AddMemory(TriggeredAtTick, "EXTORTION", MemoryTemplates.ExtortedOthers(vicLeader.Name, reason));
            }

            foreach (var v in vicAlive)
            {
                v.Stats.Despair = Math.Min(100, v.Stats.Despair + 15);
                v.ModifyRelationship(aggLeader, trustChange: -50, respectChange: +20);
                v.AddMemory(TriggeredAtTick, "EXTORTED", MemoryTemplates.GotExtorted(aggLeader.Name, reason));
            }

            SeparateParties(engine, aggressor, victim);
            EventDescription = $"Tick {TriggeredAtTick}: {aggLeader.Name} extorted {vicLeader.Name}.";
        }

        private void SeparateParties(GameEngine engine, Party stayingParty, Party leavingParty)
        {
            // Pokud jedna ze skupin sedí doma ve vlastním táboře, odchází vždy návštěvník
            if (leavingParty.IsAtHome && !stayingParty.IsAtHome)
            {
                (stayingParty, leavingParty) = (leavingParty, stayingParty);
            }

            foreach (var m in stayingParty.Members.Where(m => m.CurrentState != EntityState.Dead))
            {
                m.CurrentState = EntityState.Exploring;
            }

            int nextX = leavingParty.CurrentChunkX;
            int nextY = leavingParty.CurrentChunkY;
            while (nextX == leavingParty.CurrentChunkX && nextY == leavingParty.CurrentChunkY)
            {
                nextX = Math.Clamp(leavingParty.CurrentChunkX + engine.Random.Next(-1, 2), 0, SimulationConfig.MapSize - 1);
                nextY = Math.Clamp(leavingParty.CurrentChunkY + engine.Random.Next(-1, 2), 0, SimulationConfig.MapSize - 1);
            }

            leavingParty.SetDestination(nextX, nextY);

            foreach (var m in leavingParty.Members.Where(m => m.CurrentState != EntityState.Dead))
            {
                m.CurrentState = EntityState.Fleeing;
            }
        }

        private void ResolveAlliance(GameEngine engine, Party partyA, Party partyB, string reason)
        {
            // Usazená skupina má přednost jako hostitel aliance, aby nedošlo k opuštění jejího tábora
            if (!partyA.IsSettled && partyB.IsSettled)
            {
                (partyA, partyB) = (partyB, partyA);
            }

            var aliveA = partyA.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            var aliveB = partyB.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
            var leaderA = aliveA.First();
            var leaderB = aliveB.First();

            partyA.KnownBlueprints.UnionWith(partyB.KnownBlueprints);

            foreach (var member in aliveA)
            {
                member.CurrentState = EntityState.Exploring;
                member.AddMemory(TriggeredAtTick, "ALLIANCE", MemoryTemplates.Allied(leaderB.Name, reason));
            }

            foreach (var member in aliveB)
            {
                member.CurrentState = EntityState.Exploring;
                member.ModifyRelationship(leaderA, trustChange: +25, respectChange: +10);
                member.AddMemory(TriggeredAtTick, "ALLIANCE", MemoryTemplates.Allied(leaderA.Name, reason));
                partyB.RemoveMember(member);
                partyA.AddMember(member);
            }

            engine.Parties.Remove(partyB);
            partyA.UpdatePartyStructure();
            EventDescription = $"Tick {TriggeredAtTick}: {leaderA.Name} and {leaderB.Name} formed an alliance.";
        }

        private void ResolveIgnore(GameEngine engine, Party partyA, Party partyB, string reason)
        {
            foreach (var m in partyA.Members.Where(m => m.CurrentState != EntityState.Dead))
            {
                m.AddMemory(TriggeredAtTick, "PEACEFUL_MEET", MemoryTemplates.PeacefulMeet(reason));
            }

            foreach (var m in partyB.Members.Where(m => m.CurrentState != EntityState.Dead))
            {
                m.AddMemory(TriggeredAtTick, "PEACEFUL_MEET", MemoryTemplates.PeacefulMeet(reason));
            }

            SeparateParties(engine, partyA, partyB);
            EventDescription = $"Tick {TriggeredAtTick}: Parties met and parted ways peacefully.";
        }
    }
}