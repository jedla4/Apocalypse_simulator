using zombie_hra.map;

public class MaterialDefinition
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public double Weight { get; set; } = 1.0;
    public int Value { get; set; } = 10;
    public int Tier { get; set; } = 1; // 1 = běžný šrot, 2 = vzácný / vyrobitelný díl
    public ChunkType PrimaryBiome { get; set; } = ChunkType.Town;
    public Dictionary<string, int> BiomeWeights { get; set; } = new(); // např. { "City": 15, "Town": 10 }
}