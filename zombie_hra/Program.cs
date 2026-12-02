using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Linq;
using zombie_hra;
using zombie_hra.Config;
using zombie_hra.Entity;
using zombie_hra.map;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

SimulationConfig.LlmApiKey = builder.Configuration["GEMINI_API_KEY"] ?? SimulationConfig.LlmApiKey;

// Statické soubory z wwwroot (index.html, style.css, app.js)
app.UseDefaultFiles();
app.UseStaticFiles();

MaterialDatabase.Load();
BlueprintDatabase.Load();

// 1. Inicializace herního světa
WorldMap map = new WorldMap(12345);
GameEngine engine = new GameEngine(map);
var tickLock = new SemaphoreSlim(1, 1);
Random rndStart = new Random();

for (int i = 0; i < 16; i++)
{
    int startX = rndStart.Next(0, 16);
    int startY = rndStart.Next(0, 16);
    NpcEntity survivor = CharacterGenerator.GenerateRandomNpc(startX, startY);

    Party newParty = new Party(survivor);
    engine.Parties.Add(newParty);
}

// 2. API Endpoints

app.MapGet("/api/state", () =>
{
    var allNpcsById = engine.Parties
    .SelectMany(p => p.Members)
    .GroupBy(m => m.Id)
    .ToDictionary(g => g.Key, g => g.First().Name);

    var camps = new List<object>();
    for (int x = 0; x < WorldMap.MAP_SIZE; x++)
    {
        for (int y = 0; y < WorldMap.MAP_SIZE; y++)
        {
            var chunk = engine.Map.Chunks[x, y];
            if (chunk.Camp != null)
            {
                var camp = chunk.Camp;
                camp.RecalculateMetrics();

                var owner = engine.Parties.FirstOrDefault(p => p.Id == camp.OwnerPartyId);
                int factionSize = owner != null
                    ? engine.Parties
                        .Where(p => p.IsSameFactionAs(owner))
                        .Sum(p => p.Members.Count(m => m.CurrentState != EntityState.Dead))
                    : 0;

                var partiesHere = engine.Parties
                    .Where(p => p.CurrentChunkX == x && p.CurrentChunkY == y)
                    .ToList();

                var structureDetails = camp.Structures.Select(s =>
                {
                    var bp = BlueprintDatabase.Get(s.BlueprintId);
                    var workerNames = s.AssignedWorkerIds
                        .Select(id => allNpcsById.TryGetValue(id, out var n) ? n : "?")
                        .ToList();

                    return new
                    {
                        id = s.BlueprintId,
                        name = bp?.Name ?? s.BlueprintId,
                        icon = bp?.Icon ?? "🏗️",
                        integrity = s.Integrity,
                        isPowered = s.IsPowered,
                        isStaffed = s.IsStaffed,
                        isFunctional = s.IsFunctional,
                        hasFuel = s.HasFuel,
                        fuelTicks = s.FuelTicksRemaining,
                        fuelMaxTicks = s.FuelMaxTicks,
                        requiresStaffing = bp?.RequiresStaffing ?? false,
                        staffingRole = bp?.StaffingRole,
                        workers = s.AssignedWorkersCount,
                        maxWorkers = bp?.MaxWorkers ?? 0,
                        workerNames
                    };
                }).ToList();

                camps.Add(new
                {
                    x,
                    y,
                    name = camp.Name,
                    structures = camp.Structures.Select(s => s.BlueprintId).ToList(),
                    structureIcons = camp.Structures.Select(s => BlueprintDatabase.Get(s.BlueprintId)?.Icon ?? "🏗️").ToList(),
                    structureDetails,
                    maxStructures = camp.GetMaxStructures(factionSize),
                    storageCount = camp.Storage.Count,
                    foodCount = camp.Storage.Count(i => i.Category == zombie_hra.items.ItemCategory.Food),
                    defenseBonus = camp.Metrics.DefenseBonus,
                    totalDefense = camp.GetDefenseRating(partiesHere),
                    hordeReduction = camp.Metrics.HordeReduction,
                    powerProduced = camp.Metrics.PowerProduced,
                    powerConsumed = camp.Metrics.PowerConsumed,
                    coldStorage = camp.Metrics.ColdStorageLevel,
                    medicalLevel = camp.Metrics.MedicalLevel,
                    isAbandoned = camp.IsAbandoned,
                    hygieneLevel = camp.Metrics.HygieneLevel,
                    bedCapacity = camp.Metrics.BedCapacity,
                    comfort = camp.Metrics.Comfort,
                    stations = camp.Metrics.Stations.ToList()
                });
            }
        }
    }

    var partiesData = engine.Parties.Select(p =>
    {
        var homeCamp = (p.HomeChunkX.HasValue && p.HomeChunkY.HasValue)
        ? engine.Map.GetChunk(p.HomeChunkX.Value, p.HomeChunkY.Value)?.Camp
        : null;
        object? projectData = null;
        if (p.CurrentProject != null)
        {
            var bp = BlueprintDatabase.Get(p.CurrentProject.BlueprintId);
            if (bp != null)
            {
                var missing = p.CurrentProject.GetMissingMaterials(bp);
                projectData = new
                {
                    name = bp.Name,
                    progress = p.CurrentProject.GetProgressPercent(bp),
                    targetX = p.CurrentProject.TargetChunkX,
                    targetY = p.CurrentProject.TargetChunkY,
                    missing = missing.Select(kv => $"{kv.Value}x {kv.Key}").ToList()
                };
            }
        }

        return new
        {
            id = p.Id,
            chunkX = p.CurrentChunkX,
            chunkY = p.CurrentChunkY,
            governance = p.Governance.ToString(),
            homeChunkX = p.HomeChunkX,
            homeChunkY = p.HomeChunkY,
            carryWeight = Math.Round(p.TotalCarryWeight, 1),
            maxCarryWeight = Math.Round(p.TotalMaxCarryWeight, 1),
            isOverloaded = p.IsNearlyOverloaded,
            isExpedition = p.IsExpedition,
            detachmentType = p.DetachmentType,

            shortTermGoal = new
            {
                text = p.ShortTermGoal.DisplayText,
                isCrisis = p.ShortTermGoal.IsCrisis
            },
            longTermGoal = new
            {
                type = p.LongTermGoal.Type.ToString(),
                reason = p.LongTermGoal.Reason
            },
            project = projectData,
            members = p.Members.Select(m => new
            {
                id = m.Id,
                isExpedition = p.IsExpedition,
                campRole = homeCamp != null ? homeCamp.GetRole(m.Id).ToString() : null,
                traits = m.Traits.Select(t => t.ToString()).ToList(),
                skills = new
                {
                    combat = m.Skills.Combat,
                    medicine = m.Skills.Medicine,
                    scavenging = m.Skills.Scavenging,
                    crafting = m.Skills.Crafting,
                    charisma = m.Skills.Charisma
                },
                name = m.Name,
                archetype = m.Stats.Archetype,
                role = m.Role.ToString(),
                blood = m.Stats.Blood,
                healthSummary = m.GetHealthSummary(),
                conditions = m.Conditions.Select(c => new { name = c.Name, severity = c.Severity, treated = c.IsTreated }).ToList(),
                causeOfDeath = m.CauseOfDeath,
                satiety = m.Stats.Satiety,
                courage = m.Stats.Courage,
                despair = m.Stats.Despair,
                carryWeight = Math.Round(m.CurrentCarryWeight, 1),
                maxCarryWeight = Math.Round(m.MaxCarryWeight, 1),
                state = (p.IsAtHome && m.CurrentState == EntityState.Exploring)
                    ? "AtCamp"
                    : m.CurrentState.ToString(),
                weapon = m.EquippedWeapon != null ? $"{m.EquippedWeapon.Name} (+{m.EquippedWeapon.DamageBonus})" : "Unarmed",
                armor = m.EquippedArmor != null ? $"{m.EquippedArmor.Name} (+{m.EquippedArmor.DefenseBonus})" : "None",
                backpack = m.EquippedBackpack != null ? $"{m.EquippedBackpack.Name} (+{m.EquippedBackpack.CarryCapacityBonus} kg)" : "None",
                memory = m.MemoryLog.Select(mem => new { tick = mem.Tick, type = mem.EventType, desc = mem.Description }),
                relationships = m.Relationships.Values.Select(rel => new { targetName = rel.TargetName, trust = rel.Trust, respect = rel.Respect })
            })
        };
    }).ToList();

    var state = new
    {
        tick = engine.GlobalTick,
        useLlm = SimulationConfig.UseLlm,
        logs = SimulationLog.GetRecent(50),
        camps,
        parties = partiesData
    };

    return Results.Ok(state);
});

app.MapPost("/api/toggle-llm", () =>
{
    SimulationConfig.UseLlm = !SimulationConfig.UseLlm;
    return Results.Ok(new { useLlm = SimulationConfig.UseLlm });
});

app.MapPost("/api/tick", async (int count) =>
{
    await tickLock.WaitAsync();
    try
    {
        for (int i = 0; i < count; i++)
        {
            await engine.AdvanceTurnAsync();
        }
        return Results.Ok();
    }
    catch (Exception ex)
    {
        Console.WriteLine("=== CRASH V /api/tick ===");
        Console.WriteLine(ex.ToString());
        return Results.Problem(ex.Message);
    }
    finally
    {
        tickLock.Release();
    }
});

app.MapPost("/api/scenario", (string name, int? seed) =>
{
    ScenarioBuilder.LoadScenario(engine, name, seed);
    return Results.Ok(new { loaded = name, seed });
});

app.MapGet("/api/map", () =>
{
    int[][] mapData = new int[WorldMap.MAP_SIZE][];

    for (int x = 0; x < WorldMap.MAP_SIZE; x++)
    {
        mapData[x] = new int[WorldMap.MAP_SIZE];

        for (int y = 0; y < WorldMap.MAP_SIZE; y++)
        {
            mapData[x][y] = (int)(engine.Map.Chunks[x, y]?.Type ?? ChunkType.Forest);
        }
    }
    return Results.Ok(mapData);
});

Console.WriteLine("Webový server běží! Otevři prohlížeč na http://localhost:5000");
app.Run("http://localhost:5000");