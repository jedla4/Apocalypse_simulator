public class ActiveProject
{
    public string BlueprintId { get; set; }
    public int TargetChunkX { get; set; }
    public int TargetChunkY { get; set; }

    // Suroviny už dodané na staveniště (klíč = ItemKey)
    public Dictionary<string, int> DeliveredMaterials { get; set; } = new();
    public int WorkDone { get; set; } = 0;

    public ActiveProject(string blueprintId, int chunkX, int chunkY)
    {
        BlueprintId = blueprintId;
        TargetChunkX = chunkX;
        TargetChunkY = chunkY;
    }

    /// <summary>
    /// Vrátí slovník chybějících surovin (ItemKey -> kolik kusů ještě chybí).
    /// </summary>
    public Dictionary<string, int> GetMissingMaterials(Blueprint bp)
    {
        var missing = new Dictionary<string, int>();
        foreach (var req in bp.RequiredMaterials)
        {
            int delivered = DeliveredMaterials.GetValueOrDefault(req.Key, 0);
            if (delivered < req.Value)
            {
                missing[req.Key] = req.Value - delivered;
            }
        }
        return missing;
    }

    public bool HasAllMaterials(Blueprint bp) => GetMissingMaterials(bp).Count == 0;

    public bool IsCompleted(Blueprint bp) => HasAllMaterials(bp) && WorkDone >= bp.RequiredWorkTicks;

    public int GetProgressPercent(Blueprint bp)
    {
        int totalMatReq = bp.RequiredMaterials.Values.Sum();
        int totalMatDel = bp.RequiredMaterials.Sum(r => Math.Min(r.Value, DeliveredMaterials.GetValueOrDefault(r.Key, 0)));

        double matRatio = totalMatReq > 0 ? (double)totalMatDel / totalMatReq : 1.0;
        double workRatio = bp.RequiredWorkTicks > 0 ? (double)WorkDone / bp.RequiredWorkTicks : 1.0;

        // 50 % váhy tvoří dodání materiálu, 50 % samotná práce
        return (int)Math.Round(((matRatio * 0.5) + (workRatio * 0.5)) * 100);
    }
}
