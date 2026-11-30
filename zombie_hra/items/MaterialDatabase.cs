using System.Text.Json;
using System.Text.Json.Serialization;
using zombie_hra.map;

public static class MaterialDatabase
{
    private static readonly Dictionary<string, MaterialDefinition> _materials = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void Load(string? filePath = null)
    {
        _materials.Clear();
        string path = filePath ?? Path.Combine(AppContext.BaseDirectory, "Data", "materials.json");

        if (!File.Exists(path))
        {
            SimulationLog.Add("SYSTEM", $"MaterialDatabase: soubor '{path}' nebyl nalezen!");
            return;
        }

        string json = File.ReadAllText(path);
        var list = JsonSerializer.Deserialize<List<MaterialDefinition>>(json, _jsonOpts) ?? new();

        foreach (var def in list)
        {
            if (string.IsNullOrWhiteSpace(def.Key)) continue;
            _materials[def.Key] = def;
        }

        SimulationLog.Add("SYSTEM", $"MaterialDatabase: načteno {_materials.Count} surovin.");
    }

    public static bool Exists(string key) => _materials.ContainsKey(key);

    public static MaterialDefinition? Get(string key) =>
        _materials.TryGetValue(key, out var def) ? def : null;

    public static IReadOnlyCollection<MaterialDefinition> GetAll() => _materials.Values;

    public static MaterialItem CreateItem(string key)
    {
        if (_materials.TryGetValue(key, out var def))
        {
            return new MaterialItem(def.Name, def.Key, def.Weight, def.Value);
        }

        return new MaterialItem(key, key, weight: 1.0, value: 5);
    }

    public static ChunkType GetPreferredBiome(string key) =>
        _materials.TryGetValue(key, out var def) ? def.PrimaryBiome : ChunkType.Town;

    public static MaterialItem RollForBiome(string biomeName, Random rnd, string? preferredItemKey = null)
    {
        var pool = _materials.Values
            .Where(m => m.BiomeWeights.TryGetValue(biomeName, out int w) && w > 0)
            .ToList();

        if (pool.Count == 0)
        {
            return CreateItem("scrap_metal");
        }

        // Při cíleném sběru má hledaná surovina přednost, pokud se v daném biomu vůbec vyskytuje
        if (!string.IsNullOrEmpty(preferredItemKey))
        {
            var wanted = pool.FirstOrDefault(m => string.Equals(m.Key, preferredItemKey, StringComparison.OrdinalIgnoreCase));
            if (wanted != null)
            {
                int focusChance = wanted.Tier == 1 ? 55 : 25;
                if (rnd.Next(100) < focusChance)
                    return CreateItem(wanted.Key);
            }
        }

        int totalWeight = pool.Sum(m => m.BiomeWeights[biomeName]);
        int roll = rnd.Next(totalWeight);
        int cumulative = 0;

        foreach (var m in pool)
        {
            cumulative += m.BiomeWeights[biomeName];
            if (roll < cumulative)
                return CreateItem(m.Key);
        }

        return CreateItem(pool[0].Key);
    }
}