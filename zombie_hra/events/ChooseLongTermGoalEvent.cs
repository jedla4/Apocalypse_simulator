using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using zombie_hra.Entity;
using zombie_hra.map;

namespace zombie_hra
{
    public class ChooseLongTermGoalEvent : GameEvent
    {
        public Party TargetParty { get; }

        public ChooseLongTermGoalEvent(int tick, Party party) : base(tick)
        {
            TargetParty = party;
        }

        public override async Task ExecuteAsync(GameEngine engine)
        {
            if (!engine.Parties.Contains(TargetParty) || TargetParty.IsExpedition) return;

            bool hasAlive = TargetParty.Members.Any(m => m.CurrentState != EntityState.Dead);
            bool isBusy = TargetParty.Members.Any(m => m.CurrentState == EntityState.Confrontation);
            if (!hasAlive || isBusy || TargetParty.CurrentProject != null) return;
            if (TriggeredAtTick < TargetParty.LongTermGoal.ExpiresAtTick) return;

            int siteX = TargetParty.HomeChunkX ?? TargetParty.CurrentChunkX;
            int siteY = TargetParty.HomeChunkY ?? TargetParty.CurrentChunkY;
            var siteChunk = engine.Map.GetChunk(siteX, siteY);
            if (siteChunk == null) return;

            int factionSize = engine.Parties
                .Where(p => p.IsSameFactionAs(TargetParty))
                .Sum(p => p.Members.Count(m => m.CurrentState != EntityState.Dead));

            var allAvailableStructures = BlueprintDatabase
                .GetAvailableForParty(TargetParty, BlueprintCategory.Structure)
                .Where(bp => siteChunk.Camp == null || siteChunk.Camp.CanBuildStructure(bp, factionSize))
                .Where(bp => bp.RequiredBiome != "River" || engine.Map.IsAdjacentTo(siteX, siteY, ChunkType.Water))
                .Where(bp => bp.RequiredStations.All(st => siteChunk.Camp != null && siteChunk.Camp.HasStation(st)))
                .ToList();

            var availableBlueprints = BlueprintRecommender.SelectTopCandidates(
                TargetParty, siteChunk.Camp, allAvailableStructures, maxCount: 6);

            int otherPartiesCount = engine.Parties.Count(p =>
                p != TargetParty && p.Members.Any(m => m.CurrentState != EntityState.Dead));

            var decision = await LlmService.DecidePartyGoalAsync(
                TargetParty,
                availableBlueprints,
                otherPartiesCount,
                siteChunk.Type.ToString());

            TargetParty.ApplyGoalDecision(decision, availableBlueprints, engine.Map, TriggeredAtTick);
            if (siteChunk.Camp != null && TargetParty.IsAtHome)
            {
                engine.EnqueueIfMissing(
                    new CampRosterChangedEvent(TriggeredAtTick, siteChunk.Camp, TargetParty),
                    e => e.Camp.Id == siteChunk.Camp.Id);

                string? shortage = siteChunk.Camp.GetActiveLogisticsShortage(TargetParty);
                if (shortage != null)
                {
                    engine.EnqueueIfMissing(
                        new CampResourceLowEvent(TriggeredAtTick, siteChunk.Camp, TargetParty, shortage),
                        e => e.Camp.Id == siteChunk.Camp.Id);
                }
            }
            EventDescription = $"Tick {TriggeredAtTick}: Party chose long-term goal {TargetParty.LongTermGoal.Type}.";
        }
    }
}