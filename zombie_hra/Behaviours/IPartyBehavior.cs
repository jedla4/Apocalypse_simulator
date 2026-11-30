
using System.Collections.Generic;
using zombie_hra;
using zombie_hra.Behaviors;
using zombie_hra.Config;
using zombie_hra.Entity;
using zombie_hra.items;
using zombie_hra.map;

namespace zombie_hra.Behaviors
{
    public interface IPartyBehavior
    {
        bool CanUseHomeStorage { get; }
        void UpdateShortTermGoal(Party party, int currentTick, List<Party>? allParties, WorldMap? map);
        void DecideDestination(Party party, WorldMap map);
    }
}

public class ExpeditionBehavior : IPartyBehavior
{
    public bool CanUseHomeStorage => false;

    public void UpdateShortTermGoal(Party party, int currentTick, List<Party>? allParties, WorldMap? map)
    {
        if (!party.HomeChunkX.HasValue || !party.HomeChunkY.HasValue) return;

        var alive = party.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        if (alive.Count == 0) return;

        double avgSatiety = alive.Average(m => m.Stats.Satiety);
        bool goalSatisfied = false;

        if (party.ShortTermGoal.Type == ShortTermGoalType.GatherMaterial &&
    !string.IsNullOrEmpty(party.ShortTermGoal.TargetItemKey))
        {
            string wantedKey = party.ShortTermGoal.TargetItemKey;
            int carried = alive.Sum(m => m.Inventory.Count(i =>
                string.Equals(i.ItemKey, wantedKey, StringComparison.OrdinalIgnoreCase)));

            var parent = allParties?.FirstOrDefault(p => p.Id == party.ParentPartyId);
            int stillNeeded = 0;

            // 1. Potřebuje surovinu aktivní projekt?
            if (parent?.CurrentProject != null)
            {
                var bp = BlueprintDatabase.Get(parent.CurrentProject.BlueprintId);
                if (bp != null)
                {
                    var missing = parent.CurrentProject.GetMissingMaterials(bp);
                    stillNeeded = missing.GetValueOrDefault(wantedKey, 0);
                }
            }

            // 2. Pokud ne, potřebuje ji jako palivo některá budova v táboře? (nasbíráme rovnou 3 ks do zásoby)
            if (stillNeeded == 0)
            {
                var homeCamp = map?.GetChunk(party.HomeChunkX.Value, party.HomeChunkY.Value)?.Camp;
                bool neededAsFuel = homeCamp != null && homeCamp.Structures.Any(s =>
                    s.Integrity > 0 &&
                    (BlueprintDatabase.Get(s.BlueprintId)?.Components
                        .OfType<PowerGridComponent>()
                        .Any(p => string.Equals(p.FuelItemKey, wantedKey, StringComparison.OrdinalIgnoreCase)) ?? false));

                if (neededAsFuel)
                {
                    stillNeeded = 3;
                }
            }

            if (stillNeeded == 0 || carried >= stillNeeded)
            {
                goalSatisfied = true;
            }
        }

        bool needReturn = party.IsNearlyOverloaded
            || avgSatiety < 45
            || alive.Any(m => !m.CanGoOnExpedition)
            || goalSatisfied;

        if (needReturn)
        {
            party.SetDestination(party.HomeChunkX.Value, party.HomeChunkY.Value);
            party.ShortTermGoal = new ShortTermGoal
            {
                Type = ShortTermGoalType.ReturnToCamp,
                TargetChunkX = party.HomeChunkX.Value,
                TargetChunkY = party.HomeChunkY.Value,
                DisplayText = $"Returning to camp [{party.HomeChunkX}, {party.HomeChunkY}]"
            };
        }
    }

    public void DecideDestination(Party party, WorldMap map)
    {
        if (party.HasDestination) return;

        if (party.ShortTermGoal.Type == ShortTermGoalType.GatherMaterial &&
            !string.IsNullOrEmpty(party.ShortTermGoal.TargetItemKey))
        {
            ChunkType preferredBiome = Party.GetPreferredBiomeForMaterial(party.ShortTermGoal.TargetItemKey);
            var currentChunk = map.GetChunk(party.CurrentChunkX, party.CurrentChunkY);

            // Výprava nikdy nesbírá na domovském chunku tábora
            if (currentChunk != null && currentChunk.Type == preferredBiome && !party.IsAtHome)
                return;

            party.FindAndSetNearestChunk(map, preferredBiome, excludeHomeChunk: true);
            return;
        }

        var leader = party.Members
            .Where(m => m.CurrentState != EntityState.Dead)
            .OrderByDescending(m => m.Stats.Courage)
            .FirstOrDefault();

        if (leader == null) return;

        ChunkType targetType = leader.Stats.Courage >= SimulationConfig.CourageThresholdForCity ? ChunkType.City :
                               leader.Stats.Courage >= SimulationConfig.CourageThresholdForTown ? ChunkType.Town :
                               ChunkType.Village;

        party.FindAndSetNearestChunk(map, targetType, excludeHomeChunk: true);
    }
}

public class GarrisonBehavior : IPartyBehavior
{
    public bool CanUseHomeStorage => true;

    public void UpdateShortTermGoal(Party party, int currentTick, List<Party>? allParties, WorldMap? map)
    {
        bool hasExpeditionOut = allParties != null &&
            allParties.Any(p => p.ParentPartyId == party.Id && p.Members.Any(m => m.CurrentState != EntityState.Dead));

        var homeChunk = map?.GetChunk(party.CurrentChunkX, party.CurrentChunkY);

        if (party.CurrentProject != null)
        {
            var bp = BlueprintDatabase.Get(party.CurrentProject.BlueprintId);
            if (bp != null)
            {
                if (homeChunk != null) party.DeliverMaterialsToProject(bp, homeChunk);

                if (party.CurrentProject.GetMissingMaterials(bp).Count == 0)
                {
                    party.CancelDestination();
                    party.ShortTermGoal = new ShortTermGoal
                    {
                        Type = ShortTermGoalType.WorkOnProject,
                        TargetChunkX = party.CurrentProject.TargetChunkX,
                        TargetChunkY = party.CurrentProject.TargetChunkY,
                        DisplayText = $"Building {bp.Name} ({party.CurrentProject.GetProgressPercent(bp)}%)"
                    };
                    return;
                }
            }
        }

        party.CancelDestination();
        party.ShortTermGoal = new ShortTermGoal
        {
            Type = ShortTermGoalType.GuardCamp,
            DisplayText = hasExpeditionOut
                ? "Guarding camp while expedition is out"
                : "Managing camp & preparing expedition"
        };
    }

    public void DecideDestination(Party party, WorldMap map)
    {
        // Posádka drží základnu a nikam neodchází
    }
}
public class NomadBehavior : IPartyBehavior
{
    public bool CanUseHomeStorage => true;

    public void UpdateShortTermGoal(Party party, int currentTick, List<Party>? allParties, WorldMap? map)
    {
        var alive = party.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        if (alive.Count == 0) return;

        double avgSatiety = alive.Average(m => m.Stats.Satiety);

        // 1. KRIZE: HLAD
        bool hasFood = alive.Any(m => m.Inventory.Any(i => i.Category == ItemCategory.Food));
        if (avgSatiety < 35 && !hasFood)
        {
            party.ShortTermGoal = new ShortTermGoal
            {
                Type = ShortTermGoalType.EmergencyFood,
                IsCrisis = true,
                DisplayText = "Crisis: Starving, searching for food"
            };
            return;
        }

        // 2. KRIZE: KRITICKÉ ZRANĚNÍ / INFEKCE / KRVÁCENÍ
        if (alive.Any(m => m.HasCriticalCondition))
        {
            party.ShortTermGoal = new ShortTermGoal
            {
                Type = ShortTermGoalType.EmergencyHeal,
                IsCrisis = true,
                DisplayText = "Crisis: Treating critical wounds / illness"
            };
            return;
        }

        // 3. AKTIVNÍ VELKÝ PROJEKT
        if (party.LongTermGoal.Type == LongTermGoalType.BuildProject && party.CurrentProject != null)
        {
            var bp = BlueprintDatabase.Get(party.CurrentProject.BlueprintId);
            if (bp != null)
            {
                var siteChunk = map?.GetChunk(party.CurrentProject.TargetChunkX, party.CurrentProject.TargetChunkY);
                HandleProjectTactics(party, bp, siteChunk);
                return;
            }
        }

        // 4. HLEDÁNÍ SPOJENCŮ NEBO NÁJEZD
        if ((party.LongTermGoal.Type == LongTermGoalType.SeekAllies ||
             party.LongTermGoal.Type == LongTermGoalType.RaidAndDominate) && allParties != null)
        {
            var target = party.FindTargetParty(allParties);
            if (target != null)
            {
                party.SetDestination(target.CurrentChunkX, target.CurrentChunkY);
                party.ShortTermGoal = new ShortTermGoal
                {
                    Type = ShortTermGoalType.MoveToTargetParty,
                    TargetChunkX = target.CurrentChunkX,
                    TargetChunkY = target.CurrentChunkY,
                    DisplayText = party.LongTermGoal.Type == LongTermGoalType.RaidAndDominate
                        ? $"Hunting party at [{target.CurrentChunkX}, {target.CurrentChunkY}]"
                        : $"Heading to meet survivors at [{target.CurrentChunkX}, {target.CurrentChunkY}]"
                };
                return;
            }
        }

        // 5. VÝCHOZÍ STAV: PRŮZKUM
        party.ShortTermGoal = new ShortTermGoal
        {
            Type = ShortTermGoalType.Explore,
            DisplayText = "Exploring wasteland"
        };
    }

    public void DecideDestination(Party party, WorldMap map)
    {
        if (party.HasDestination) return;

        if (party.ShortTermGoal.Type == ShortTermGoalType.GatherMaterial &&
            !string.IsNullOrEmpty(party.ShortTermGoal.TargetItemKey))
        {
            ChunkType preferredBiome = Party.GetPreferredBiomeForMaterial(party.ShortTermGoal.TargetItemKey);
            var currentChunk = map.GetChunk(party.CurrentChunkX, party.CurrentChunkY);

            if (currentChunk != null && currentChunk.Type == preferredBiome)
                return;

            party.FindAndSetNearestChunk(map, preferredBiome);
            return;
        }

        var leader = party.Members
            .Where(m => m.CurrentState != EntityState.Dead)
            .OrderByDescending(m => m.Stats.Courage)
            .FirstOrDefault();

        if (leader == null) return;

        ChunkType targetType = leader.Stats.Courage >= SimulationConfig.CourageThresholdForCity ? ChunkType.City :
                               leader.Stats.Courage >= SimulationConfig.CourageThresholdForTown ? ChunkType.Town :
                               ChunkType.Village;

        party.FindAndSetNearestChunk(map, targetType);
    }

    private static void HandleProjectTactics(Party party, Blueprint bp, MapChunk? siteChunk)
    {
        var project = party.CurrentProject!;
        var missing = project.GetMissingMaterials(bp);
        bool isAtSite = party.CurrentChunkX == project.TargetChunkX && party.CurrentChunkY == project.TargetChunkY;
        int carriedNeededCount = CountCarriedNeededMaterials(party, missing);

        if (isAtSite)
        {
            party.DeliverMaterialsToProject(bp, siteChunk);
            missing = project.GetMissingMaterials(bp);
        }

        // A) Všechny suroviny dodány -> dojít na staveniště nebo stavět
        if (missing.Count == 0)
        {
            if (!isAtSite)
            {
                party.SetDestination(project.TargetChunkX, project.TargetChunkY);
                party.ShortTermGoal = new ShortTermGoal
                {
                    Type = ShortTermGoalType.TravelToProject,
                    TargetChunkX = project.TargetChunkX,
                    TargetChunkY = project.TargetChunkY,
                    DisplayText = $"Returning to finish {bp.Name}"
                };
            }
            else
            {
                party.CancelDestination();
                party.ShortTermGoal = new ShortTermGoal
                {
                    Type = ShortTermGoalType.WorkOnProject,
                    TargetChunkX = project.TargetChunkX,
                    TargetChunkY = project.TargetChunkY,
                    DisplayText = $"Building {bp.Name} ({project.GetProgressPercent(bp)}%)"
                };
            }
            return;
        }

        // B) Plné batohy nebo neseme zbytek všeho potřebného -> vyložit
        bool hasMaterialsToUnload = party.Members
            .Where(m => m.CurrentState != EntityState.Dead)
            .Any(m => m.Inventory.Any(i => i.Category == ItemCategory.Material));

        int totalMissingCount = missing.Values.Sum();
        if (!isAtSite && ((party.IsNearlyOverloaded && hasMaterialsToUnload) ||
                          (carriedNeededCount > 0 && carriedNeededCount >= totalMissingCount)))
        {
            party.SetDestination(project.TargetChunkX, project.TargetChunkY);
            party.ShortTermGoal = new ShortTermGoal
            {
                Type = ShortTermGoalType.TravelToProject,
                TargetChunkX = project.TargetChunkX,
                TargetChunkY = project.TargetChunkY,
                DisplayText = $"Hauling supplies to {bp.Name} [{project.TargetChunkX}, {project.TargetChunkY}]"
            };
            return;
        }

        // C) Chybí suroviny -> shánět nejvíce chybějící ItemKey
        var nextNeeded = missing.OrderByDescending(kv => kv.Value).First();
        party.ShortTermGoal = new ShortTermGoal
        {
            Type = ShortTermGoalType.GatherMaterial,
            TargetItemKey = nextNeeded.Key,
            DisplayText = $"Gathering {nextNeeded.Key} ({nextNeeded.Value} needed for {bp.Name})"
        };
    }

    private static int CountCarriedNeededMaterials(Party party, Dictionary<string, int> missing)
    {
        var carriedByKey = new Dictionary<string, int>();

        foreach (var m in party.Members.Where(x => x.CurrentState != EntityState.Dead))
        {
            foreach (var item in m.Inventory)
            {
                if (missing.ContainsKey(item.ItemKey))
                    carriedByKey[item.ItemKey] = carriedByKey.GetValueOrDefault(item.ItemKey, 0) + 1;
            }
        }

        int usableCount = 0;
        foreach (var kv in missing)
        {
            usableCount += System.Math.Min(kv.Value, carriedByKey.GetValueOrDefault(kv.Key, 0));
        }
        return usableCount;
    }
}

public class TradeCaravanBehavior : IPartyBehavior
{
    public int TargetCampX { get; }
    public int TargetCampY { get; }
    public string? WantedItemKey { get; }
    public bool TradeCompleted { get; set; } = false;

    public bool CanUseHomeStorage => false;

    public TradeCaravanBehavior(int targetCampX, int targetCampY, string? wantedItemKey)
    {
        TargetCampX = targetCampX;
        TargetCampY = targetCampY;
        WantedItemKey = wantedItemKey;
    }

    public void UpdateShortTermGoal(Party party, int currentTick, List<Party>? allParties, WorldMap? map)
    {
        if (!party.HomeChunkX.HasValue || !party.HomeChunkY.HasValue) return;

        var alive = party.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        if (alive.Count == 0) return;

        var targetCamp = map?.GetChunk(TargetCampX, TargetCampY)?.Camp;
        double avgSatiety = alive.Average(m => m.Stats.Satiety);

        bool mustReturn = TradeCompleted
            || targetCamp == null
            || avgSatiety < 40
            || alive.Any(m => !m.CanGoOnExpedition);

        if (mustReturn)
        {
            party.SetDestination(party.HomeChunkX.Value, party.HomeChunkY.Value);
            party.ShortTermGoal = new ShortTermGoal
            {
                Type = ShortTermGoalType.ReturnToCamp,
                TargetChunkX = party.HomeChunkX.Value,
                TargetChunkY = party.HomeChunkY.Value,
                DisplayText = $"Caravan returning to camp [{party.HomeChunkX}, {party.HomeChunkY}]"
            };
            return;
        }

        party.SetDestination(TargetCampX, TargetCampY);
        party.ShortTermGoal = new ShortTermGoal
        {
            Type = ShortTermGoalType.TradeAtCamp,
            TargetChunkX = TargetCampX,
            TargetChunkY = TargetCampY,
            TargetItemKey = WantedItemKey,
            DisplayText = $"Caravan heading to {targetCamp.Name} [{TargetCampX}, {TargetCampY}]"
        };
    }

    public void DecideDestination(Party party, WorldMap map)
    {
        // Cíl řídí UpdateShortTermGoal
    }
}

public class RaiderBehavior : IPartyBehavior
{
    public int TargetCampX { get; }
    public int TargetCampY { get; }
    public bool RaidCompleted { get; set; } = false;

    public bool CanUseHomeStorage => false;

    public RaiderBehavior(int targetCampX, int targetCampY)
    {
        TargetCampX = targetCampX;
        TargetCampY = targetCampY;
    }

    public void UpdateShortTermGoal(Party party, int currentTick, List<Party>? allParties, WorldMap? map)
    {
        if (!party.HomeChunkX.HasValue || !party.HomeChunkY.HasValue) return;

        var alive = party.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        if (alive.Count == 0) return;

        var targetCamp = map?.GetChunk(TargetCampX, TargetCampY)?.Camp;
        double avgSatiety = alive.Average(m => m.Stats.Satiety);

        bool mustReturn = RaidCompleted
            || targetCamp == null
            || party.IsNearlyOverloaded
            || avgSatiety < 40
            || alive.All(m => !m.CanGoOnExpedition);

        if (mustReturn)
        {
            party.SetDestination(party.HomeChunkX.Value, party.HomeChunkY.Value);
            party.ShortTermGoal = new ShortTermGoal
            {
                Type = ShortTermGoalType.ReturnToCamp,
                TargetChunkX = party.HomeChunkX.Value,
                TargetChunkY = party.HomeChunkY.Value,
                DisplayText = $"Raiders returning with loot to [{party.HomeChunkX}, {party.HomeChunkY}]"
            };
            return;
        }

        party.SetDestination(TargetCampX, TargetCampY);
        party.ShortTermGoal = new ShortTermGoal
        {
            Type = ShortTermGoalType.RaidCamp,
            TargetChunkX = TargetCampX,
            TargetChunkY = TargetCampY,
            DisplayText = $"Raiding {targetCamp.Name} [{TargetCampX}, {TargetCampY}]"
        };
    }

    public void DecideDestination(Party party, WorldMap map)
    {
        // Cíl řídí UpdateShortTermGoal
    }
}