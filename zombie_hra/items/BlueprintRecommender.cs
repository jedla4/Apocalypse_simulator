using zombie_hra;
using zombie_hra.Entity;
using zombie_hra.items;

public static class BlueprintRecommender
{
    /// <summary>
    /// Ohodnotí dostupné stavební blueprinty podle aktuálních potřeb tábora a vrátí top N kandidátů.
    /// </summary>
    public static List<Blueprint> SelectTopCandidates(
        Party party,
        Camp? camp,
        List<Blueprint> availableStructures,
        int maxCount = 6)
    {
        if (availableStructures.Count <= maxCount)
            return availableStructures
                .OrderByDescending(bp => ScoreBlueprint(party, camp, bp))
                .ToList();

        var scored = availableStructures
            .Select(bp => new { Blueprint = bp, Score = ScoreBlueprint(party, camp, bp) })
            .OrderByDescending(x => x.Score)
            .ToList();

        // Zajistíme pestrost pro LLM: vezmeme top kandidáty, ale max 2 z jedné "kategorie" potřeby
        var result = new List<Blueprint>();
        var bucketCounts = new Dictionary<string, int>();

        foreach (var entry in scored)
        {
            string bucket = GetPrimaryBucket(entry.Blueprint);
            int count = bucketCounts.GetValueOrDefault(bucket, 0);
            if (count >= 2) continue;

            result.Add(entry.Blueprint);
            bucketCounts[bucket] = count + 1;

            if (result.Count >= maxCount) break;
        }

        // Kdyby po limitu bucketů ještě zbývalo místo, doplníme nejlepšími zbývajícími
        if (result.Count < maxCount)
        {
            foreach (var entry in scored)
            {
                if (result.Contains(entry.Blueprint)) continue;
                result.Add(entry.Blueprint);
                if (result.Count >= maxCount) break;
            }
        }

        return result;
    }

    private static int ScoreBlueprint(Party party, Camp? camp, Blueprint bp)
    {
        var alive = party.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        if (alive.Count == 0) return 0;

        camp?.RecalculateMetrics();
        var metrics = camp?.Metrics ?? new CampMetrics();

        int score = 10;

        int foodInCamp = camp?.Storage.Count(i => i.Category == ItemCategory.Food) ?? 0;
        int injuredCount = alive.Count(m => m.Conditions.Count > 0 || m.Stats.Blood < 80);
        double avgDespair = alive.Average(m => m.Stats.Despair);
        int netPower = metrics.NetPower;

        // Penalizace, pokud budova spotřebovává elektřinu, kterou tábor ještě nemá
        int powerConsumed = bp.Components.OfType<PowerGridComponent>().Sum(p => p.Consumes);
        if (powerConsumed > 0 && netPower < powerConsumed)
        {
            score -= 40;
        }

        bool isUpgrade = !string.IsNullOrEmpty(bp.ReplacesStructureId)
            && camp != null
            && camp.HasStructure(bp.ReplacesStructureId);

        if (isUpgrade)
        {
            score += 18;
        }

        // Penalizace obsluhované budovy, pokud tábor už nemá volné lidi doma na její provoz
        if (bp.RequiresStaffing && camp != null)
        {
            bool replacesStaffed = isUpgrade
                && (BlueprintDatabase.Get(bp.ReplacesStructureId!)?.RequiresStaffing ?? false);

            if (!replacesStaffed)
            {
                int homeWorkers = alive.Count(m => camp.GetRole(m.Id) != CampRole.Looter);
                int staffedBuildingsCount = camp.Structures.Count(s => BlueprintDatabase.Get(s.BlueprintId)?.RequiresStaffing ?? false);
                bool hasUnstaffedBuilding = camp.Structures.Any(s => !s.IsStaffed);

                if (hasUnstaffedBuilding || staffedBuildingsCount >= homeWorkers)
                {
                    score -= 55;
                }
            }
        }

        foreach (var comp in bp.Components)
        {
            switch (comp)
            {
                case StatModifierComponent stat:
                    switch (stat.Stat.ToLowerInvariant())
                    {
                        case "defense":
                            // Nízká obrana tábora -> vysoká priorita opevnění
                            score += metrics.DefenseBonus < 40 ? 45 : (metrics.DefenseBonus < 100 ? 25 : 10);
                            score += stat.Value / 4;
                            break;

                        case "medicallevel":
                            score += (injuredCount > 0 ? 40 : 15) + (metrics.MedicalLevel == 0 ? 20 : 0);
                            break;

                        case "hygiene":
                            score += metrics.HygieneLevel == 0 ? 22 : 8;
                            break;

                        case "bedcapacity":
                            if (metrics.BedCapacity < alive.Count) score += 28;
                            break;

                        case "comfort":
                            if (avgDespair > 30) score += 20;
                            else score += 5;
                            break;
                        case "coldstorage":
                            int perishableCount = camp?.Storage.OfType<FoodItem>().Count(f => !f.IsNonPerishable) ?? 0;
                            if (metrics.ColdStorageLevel < 2 && perishableCount >= 2) score += 32;
                            else if (metrics.ColdStorageLevel == 0) score += 16;
                            break;
                    }
                    break;

                case DefenseTrapComponent trap:
                    score += (metrics.DefenseBonus < 80 ? 30 : 15) + trap.HordeStrengthReduction / 2;
                    break;

                case ProducerComponent prod:
                    if (string.Equals(prod.OutputCategory, "Food", StringComparison.OrdinalIgnoreCase))
                        score += foodInCamp < alive.Count * 2 ? 50 : 18;
                    else
                        score += 18;
                    break;

                case PowerGridComponent pg:
                    if (pg.Produces > 0)
                        score += metrics.PowerProduced == 0 ? 30 : (netPower <= 5 ? 35 : 10);
                    break;

                case StationProviderComponent sp:
                    // Nové pracoviště odemyká další větve receptů
                    bool addsNewStation = sp.Stations.Any(st => !metrics.Stations.Contains(st));
                    if (addsNewStation) score += 28;
                    break;

                case HealthAuraComponent aura:
                    if (aura.HealBonus > 0 && injuredCount > 0) score += 30;
                    if (aura.SatietyBonus > 0 && foodInCamp < alive.Count * 2) score += 25;
                    if (aura.DespairRelief > 0 && avgDespair > 25) score += 22;
                    break;
            }
        }

        // Bonus za dostupnost surovin (co skupina už částečně má ve skladu/batozích, postaví rychleji)
        int totalReq = bp.RequiredMaterials.Values.Sum();
        if (totalReq > 0)
        {
            int owned = 0;
            foreach (var req in bp.RequiredMaterials)
            {
                int have = alive.Sum(m => m.Inventory.Count(i => i.ItemKey == req.Key))
                         + (camp?.Storage.Count(i => i.ItemKey == req.Key) ?? 0);
                owned += Math.Min(req.Value, have);
            }

            score += (int)Math.Round(((double)owned / totalReq) * 20);
        }

        return score;
    }

    private static string GetPrimaryBucket(Blueprint bp)
    {
        if (bp.Components.Any(c => c is DefenseTrapComponent || (c is StatModifierComponent s && s.Stat.Equals("Defense", StringComparison.OrdinalIgnoreCase))))
            return "defense";

        if (bp.Components.Any(c => c is PowerGridComponent pg && pg.Produces > 0))
            return "power";

        if (bp.Components.Any(c => c is ProducerComponent))
            return "production";

        if (bp.Components.Any(c => c is HealthAuraComponent || (c is StatModifierComponent s && (s.Stat.Equals("MedicalLevel", StringComparison.OrdinalIgnoreCase) || s.Stat.Equals("Hygiene", StringComparison.OrdinalIgnoreCase)))))
            return "medical";

        if (bp.Components.Any(c => c is StationProviderComponent))
            return "station";

        return "utility";
    }
}