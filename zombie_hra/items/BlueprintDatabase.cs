using System.Text.Json;
using System.Text.Json.Serialization;
using zombie_hra;
using zombie_hra.Entity;

public static class BlueprintDatabase
{
    private static readonly Dictionary<string, Blueprint> _blueprints = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void Load(string? directoryPath = null)
    {
        _blueprints.Clear();
        string dir = directoryPath ?? Path.Combine(AppContext.BaseDirectory, "Data", "blueprints");

        if (!Directory.Exists(dir))
        {
            SimulationLog.Add("SYSTEM", $"BlueprintDatabase: složka '{dir}' nebyla nalezena!");
            return;
        }

        int filesLoaded = 0;
        foreach (var file in Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories))
        {
            try
            {
                string json = File.ReadAllText(file);
                var list = JsonSerializer.Deserialize<List<Blueprint>>(json, _jsonOpts) ?? new();
                foreach (var bp in list)
                {
                    if (string.IsNullOrWhiteSpace(bp.Id)) continue;
                    _blueprints[bp.Id] = bp;
                }
                filesLoaded++;
            }
            catch (Exception ex)
            {
                SimulationLog.Add("SYSTEM", $"Chyba při načítání '{Path.GetFileName(file)}': {ex.Message}");
            }
        }

        SimulationLog.Add("SYSTEM", $"BlueprintDatabase: načteno {_blueprints.Count} blueprintů z {filesLoaded} souborů.");
        Validate();
    }

    /// <summary>
    /// Při startu ověří, že všechny blueprinty odkazují jen na existující suroviny.
    /// </summary>
    public static void Validate()
    {
        int errors = 0;
        foreach (var bp in _blueprints.Values)
        {
            foreach (var matKey in bp.RequiredMaterials.Keys)
            {
                if (!MaterialDatabase.Exists(matKey))
                {
                    SimulationLog.Add("SYSTEM", $"[VALIDATOR] Blueprint '{bp.Id}' vyžaduje neexistující surovinu '{matKey}'!");
                    errors++;
                }
            }

            if (!string.IsNullOrEmpty(bp.ReplacesStructureId) && !_blueprints.ContainsKey(bp.ReplacesStructureId))
            {
                SimulationLog.Add("SYSTEM", $"[VALIDATOR] Blueprint '{bp.Id}' odkazuje na neexistující ReplacesStructureId '{bp.ReplacesStructureId}'!");
                errors++;
            }
        }

        if (errors == 0)
        {
            SimulationLog.Add("SYSTEM", "BlueprintDatabase: validace proběhla bez chyb.");
        }
    }

    public static Blueprint? Get(string id) =>
        _blueprints.TryGetValue(id, out var bp) ? bp : null;

    public static IReadOnlyCollection<Blueprint> GetAll() => _blueprints.Values;

    public static List<Blueprint> GetAvailableForParty(Party party, BlueprintCategory? category = null, string? currentBiome = null)
    {
        var alive = party.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        if (alive.Count == 0) return new List<Blueprint>();

        int maxCrafting = alive.Max(m => m.Skills.Crafting);
        int maxMedicine = alive.Max(m => m.Skills.Medicine);

        return _blueprints.Values
            .Where(bp => party.KnownBlueprints.Contains(bp.Id))
            .Where(bp => maxCrafting >= bp.MinCraftingSkill && maxMedicine >= bp.MinMedicineSkill)
            .Where(bp => category == null || bp.Category == category)
            .Where(bp => string.IsNullOrEmpty(bp.RequiredBiome) || currentBiome == null || bp.RequiredBiome == currentBiome)
            .ToList();
    }
}