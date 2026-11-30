public static class MaterialLootTable
{
    public static MaterialItem RollMaterial(string biomeName, Random rnd, string? preferredItemKey = null)
    {
        return MaterialDatabase.RollForBiome(biomeName, rnd, preferredItemKey);
    }
}