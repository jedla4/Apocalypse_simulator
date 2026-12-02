using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using zombie_hra;
using zombie_hra.Config;
using zombie_hra.Entity;
using zombie_hra.items;

public static class LlmService
{
    private static readonly HttpClient _http = new HttpClient
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static readonly JsonSerializerOptions _jsonOpts = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task<EncounterDecision?> DecideEncounterAsync(Party partyA, Party partyB)
    {
        if (!SimulationConfig.UseLlm) return null;

        string systemPrompt = LlmPrompts.EncounterSystem;

        string userPrompt =
            $"PARTY A:\n{BuildPartySummary(partyA)}\n\n" +
            $"PARTY B:\n{BuildPartySummary(partyB)}\n\n" +
            $"{BuildCrossRelationships(partyA, partyB)}\n" +
            "Decide the outcome now.";

        var decision = await SendLlmRequestAsync<EncounterDecision>(systemPrompt, userPrompt);
        if (decision != null && !string.IsNullOrWhiteSpace(decision.Action))
        {
            decision.Action = decision.Action.Trim().ToUpperInvariant();
            return decision;
        }

        return null;
    }

    private static string BuildPartySummary(Party party)
    {
        var alive = party.Members.Where(x => x.CurrentState != EntityState.Dead).ToList();
        int totalPower = alive.Sum(x => x.GetCombatPower());

        string campText = party.IsSettled ? $"Settled [{party.HomeChunkX},{party.HomeChunkY}]" : "Nomadic";
        string loadText = $"{Math.Round(party.TotalCarryWeight, 1)}/{Math.Round(party.TotalMaxCarryWeight, 1)} kg";

        var sb = new StringBuilder();
        sb.AppendLine($"- Governance: {party.Governance} | Power: {totalPower} | Pos: [{party.CurrentChunkX},{party.CurrentChunkY}] | {campText} | Load: {loadText}");

        // Dlouhodobý cíl / rozestavěný projekt + aktuální taktický stav
        string projectInfo = "";
        if (party.CurrentProject != null)
        {
            var bp = BlueprintDatabase.Get(party.CurrentProject.BlueprintId);
            if (bp != null)
            {
                var missing = party.CurrentProject.GetMissingMaterials(bp);
                string missingText = missing.Count > 0
                    ? $"needs: {string.Join(", ", missing.Select(kv => $"{kv.Value} {kv.Key}"))}"
                    : "ready to build";

                projectInfo = $" | Project: {bp.Name} ({party.CurrentProject.GetProgressPercent(bp)}%, {missingText})";
            }
        }

        sb.AppendLine($"- Goal: {party.LongTermGoal.Type}{projectInfo} | Now: {party.ShortTermGoal.DisplayText}");

        foreach (var m in alive)
        {
            string weapon = m.EquippedWeapon != null ? $"{m.EquippedWeapon.Name}(+{m.EquippedWeapon.DamageBonus})" : "Unarmed";
            string armor = m.EquippedArmor != null ? $"{m.EquippedArmor.Name}(+{m.EquippedArmor.DefenseBonus})" : "None";

            var invGroups = m.Inventory
                .GroupBy(i => i.Name)
                .Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key)
                .ToList();
            string inventoryText = invGroups.Count > 0 ? string.Join(", ", invGroups) : "Empty";
            string traitsText = m.Traits != null && m.Traits.Count > 0 ? string.Join(", ", m.Traits) : "None";
            string skillsText = m.Skills != null ? m.Skills.ToPromptString() : "Novice";

            // V BuildPartySummary (řádek výpisu člena):
            sb.AppendLine($"  * {m.Name} [{m.Role}] Traits:[{traitsText}] Skills:[{skillsText}] Power:{m.GetCombatPower()} Health:{m.GetHealthSummary()} Sat:{m.Stats.Satiety} Cour:{m.Stats.Courage} Desp:{m.Stats.Despair}");
            sb.AppendLine($"    Gear: Wpn={weapon}, Arm={armor} | Bag: [{inventoryText}]");

            var recentMem = m.MemoryLog.TakeLast(LlmPrompts.RecentMemoriesCount).ToList();
            if (recentMem.Count > 0)
            {
                sb.AppendLine($"    Memories: {string.Join(" | ", recentMem.Select(x => x.Description))}");
            }
        }
        return sb.ToString();
    }

    private static string BuildCrossRelationships(Party partyA, Party partyB)
    {
        var sb = new StringBuilder();
        var aliveA = partyA.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        var aliveB = partyB.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();

        foreach (var a in aliveA)
        {
            foreach (var b in aliveB)
            {
                // Pokud máš v NpcEntity slovník Relationships pod klíčem Guid (b.Id) nebo NpcEntity (b), uprav případně klíč zde
                if (a.Relationships != null && a.Relationships.TryGetValue(b.Id, out var relAB))
                    sb.AppendLine($"- {a.Name} -> {b.Name}: Trust {relAB.Trust}, Respect {relAB.Respect}");

                if (b.Relationships != null && b.Relationships.TryGetValue(a.Id, out var relBA))
                    sb.AppendLine($"- {b.Name} -> {a.Name}: Trust {relBA.Trust}, Respect {relBA.Respect}");
            }
        }

        return sb.Length > 0 ? $"KNOWN RELATIONSHIPS BETWEEN PARTIES:\n{sb}" : "KNOWN RELATIONSHIPS: Strangers (first meeting).";
    }

    private static string ExtractJsonObject(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "{}";
        int start = text.IndexOf('{');
        int end = text.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            return text.Substring(start, end - start + 1);
        }
        return text.Trim();
    }

    public static async Task<MutinyDecision> DecideMutinyAsync(Party party, NpcEntity leader, List<NpcEntity> rebels)
    {
        if (!SimulationConfig.UseLlm) return null;

        string systemPrompt = LlmPrompts.MutinySystem;


        string userPrompt =
            $"AUTOCRATIC PARTY IN MUTINY:\n{BuildPartySummary(party)}\n" +
            $"TYRANT: {leader.Name} (Power: {leader.GetCombatPower()})\n" +
            $"REBELS ({rebels.Count}): {string.Join(", ", rebels.Select(r => $"{r.Name} [{r.Role}]"))} (Combined Power: {rebels.Sum(r => r.GetCombatPower())})\n\n" +
            $"{BuildInternalRelationships(leader, rebels)}\n" +
            "Decide the mutiny outcome now.";

        var decision = await SendLlmRequestAsync<MutinyDecision>(systemPrompt, userPrompt);
        if (decision != null && !string.IsNullOrWhiteSpace(decision.Action))
        {
            decision.Action = decision.Action.Trim().ToUpperInvariant();
            return decision;
        }

        return null;
    }

    private static string BuildInternalRelationships(NpcEntity leader, List<NpcEntity> rebels)
    {
        var sb = new StringBuilder();
        foreach (var r in rebels)
        {
            if (r.Relationships != null && r.Relationships.TryGetValue(leader.Id, out var relToLeader))
                sb.AppendLine($"- {r.Name} -> {leader.Name}: Trust {relToLeader.Trust}, Respect {relToLeader.Respect}");

            if (leader.Relationships != null && leader.Relationships.TryGetValue(r.Id, out var relToRebel))
                sb.AppendLine($"- {leader.Name} -> {r.Name}: Trust {relToRebel.Trust}, Respect {relToRebel.Respect}");
        }

        return sb.Length > 0 ? $"INTERNAL RELATIONSHIPS:\n{sb}" : "INTERNAL RELATIONSHIPS: No strong recorded bonds yet.";
    }

    private static async Task<T?> SendLlmRequestAsync<T>(string systemPrompt, string userPrompt) where T : class
    {
        if (string.IsNullOrWhiteSpace(SimulationConfig.LlmApiKey))
        {
            SimulationLog.Add("SYSTEM", "LLM přeskočeno: chybí API klíč (GEMINI_API_KEY).");
            return null;
        }

        foreach (var model in SimulationConfig.LlmModels)
        {
            bool isGemma = model.StartsWith("gemma", StringComparison.OrdinalIgnoreCase);

            object[] messages = isGemma
                ? new object[] { new { role = "user", content = $"{systemPrompt}\n\n{userPrompt}" } }
                : new object[] { new { role = "system", content = systemPrompt }, new { role = "user", content = userPrompt } };

            var requestBody = new
            {
                model = model,
                temperature = LlmPrompts.Temperature,
                max_tokens = LlmPrompts.MaxTokens,
                messages
            };

            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(SimulationConfig.LlmPerAttemptTimeoutSeconds));
                using var req = new HttpRequestMessage(HttpMethod.Post, SimulationConfig.LlmEndpointUrl);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SimulationConfig.LlmApiKey);
                req.Content = new StringContent(JsonSerializer.Serialize(requestBody), Encoding.UTF8, "application/json");

                using var res = await _http.SendAsync(req, cts.Token);
                string rawResponse = await res.Content.ReadAsStringAsync(cts.Token);

                if (!res.IsSuccessStatusCode)
                {
                    string shortErr = rawResponse.Length > 250 ? rawResponse.Substring(0, 250) : rawResponse;
                    SimulationLog.Add("SYSTEM", $"Model '{model}' selhal (HTTP {(int)res.StatusCode}): {shortErr}");
                    continue;
                }

                using var doc = JsonDocument.Parse(rawResponse);
                string? content = doc.RootElement
                    .GetProperty("choices")[0]
                    .GetProperty("message")
                    .GetProperty("content")
                    .GetString();

                if (string.IsNullOrWhiteSpace(content) || !content.Contains('{'))
                {
                    SimulationLog.Add("SYSTEM", $"Model '{model}' vrátil prázdnou nebo nevalidní odpověď, zkouším další...");
                    continue;
                }

                string cleanJson = ExtractJsonObject(content);
                var parsed = JsonSerializer.Deserialize<T>(cleanJson, _jsonOpts);

                if (parsed != null) return parsed;
            }
            catch (OperationCanceledException)
            {
                SimulationLog.Add("SYSTEM", $"Model '{model}' vypršel po {SimulationConfig.LlmPerAttemptTimeoutSeconds}s, zkouším další...");
            }
            catch (Exception ex)
            {
                SimulationLog.Add("SYSTEM", $"Model '{model}' chyba: {ex.Message}");
            }
        }

        SimulationLog.Add("SYSTEM", "Všechny LLM modely selhaly -> spouštím C# fallback.");
        return null;
    }

    public static string BuildPartyGoalPrompt(
    Party party,
    List<Blueprint> availableBlueprints,
    int otherPartiesCount,
    string currentBiome)
    {
        var alive = party.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        var leader = alive.FirstOrDefault(m => m.Role == PartyRole.Leader) ?? alive.First();

        int injuredCount = alive.Count(m => m.Conditions.Count > 0 || m.Stats.Blood < 80);
        double avgSatiety = Math.Round(alive.Average(m => m.Stats.Satiety));
        double avgDespair = Math.Round(alive.Average(m => m.Stats.Despair));
        int foodCount = alive.Sum(m => m.Inventory.Count(i => i.Category == ItemCategory.Food));
        int maxCraft = alive.Max(m => m.Skills.Crafting);
        int maxCombat = alive.Max(m => m.Skills.Combat);

        string traitsSummary = party.Governance == GovernanceType.Autocracy
            ? $"Leader {leader.Name} traits: {string.Join(", ", leader.Traits)}"
            : $"Group traits: {string.Join(", ", alive.SelectMany(m => m.Traits).Distinct().Take(6))}";

        var sb = new StringBuilder();
        sb.AppendLine($"Governance: {party.Governance} | Alive: {alive.Count} | Biome: {currentBiome}");
        sb.AppendLine($"Camp: {(party.IsSettled ? $"Settled at [{party.HomeChunkX},{party.HomeChunkY}]" : "Nomadic")}");
        sb.AppendLine($"Status: Injured/Sick={injuredCount}/{alive.Count}, Satiety={avgSatiety}, Despair={avgDespair}, Food={foodCount}");
        sb.AppendLine($"TopSkills: Combat={maxCombat}, Crafting={maxCraft} | OtherPartiesOnMap: {otherPartiesCount}");
        sb.AppendLine(traitsSummary);

        if (availableBlueprints.Count > 0)
        {
            sb.AppendLine("AvailableBlueprints:");
            foreach (var bp in availableBlueprints)
            {
                string cost = string.Join(", ", bp.RequiredMaterials.Select(kv => $"{kv.Value} {kv.Key}"));
                string upgradeNote = !string.IsNullOrEmpty(bp.ReplacesStructureId) ? $" | Upgrades: {bp.ReplacesStructureId}" : "";
                sb.AppendLine($"- {bp.Id}: {bp.Name} (Cost: {cost}{upgradeNote} | Effect: {bp.EffectSummary})");
            }
        }
        else
        {
            sb.AppendLine("AvailableBlueprints: none");
        }

        return sb.ToString();
    }

    public static async Task<PartyGoalDecision> DecidePartyGoalAsync(
    Party party,
    List<Blueprint> availableBlueprints,
    int otherPartiesCount,
    string currentBiome)
    {
        var alive = party.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();

        // 1. Offline režim nebo prázdná skupina
        if (!SimulationConfig.UseLlm || alive.Count == 0)
        {
            return DecidePartyGoalOffline(party, availableBlueprints, otherPartiesCount);
        }

        string userPrompt = BuildPartyGoalPrompt(party, availableBlueprints, otherPartiesCount, currentBiome);

        // 2. Využití tvé stávající metody s rotací modelů a timeoutem
        var decision = await SendLlmRequestAsync<PartyGoalDecision>(
            LlmPrompts.PartyGoalSystemPrompt,
            userPrompt
        );

        if (decision != null && Enum.TryParse<LongTermGoalType>(decision.Goal, true, out _))
        {
            return decision;
        }

        // 3. Bezpečný fallback, pokud všechny modely selhaly nebo vrátily neplatný cíl
        return DecidePartyGoalOffline(party, availableBlueprints, otherPartiesCount);
    }

    private static PartyGoalDecision DecidePartyGoalOffline(
    Party party,
    List<Blueprint> availableBlueprints,
    int otherPartiesCount)
    {
        var alive = party.Members.Where(m => m.CurrentState != EntityState.Dead).ToList();
        if (alive.Count == 0)
            return new PartyGoalDecision { Goal = nameof(LongTermGoalType.SurviveAndExplore), Reason = "No survivors." };

        var leader = alive.FirstOrDefault(m => m.Role == PartyRole.Leader) ?? alive.First();
        bool isAggressive = leader.Traits.Contains(NpcTrait.Ruthless) || leader.Traits.Contains(NpcTrait.Greedy);
        bool isSocial = alive.Any(m => m.Traits.Contains(NpcTrait.Altruistic) || m.Traits.Contains(NpcTrait.Trusting));

        // 1. Samotář hledá spojence
        if (party.Governance == GovernanceType.Solo && otherPartiesCount > 0 && (isSocial || leader.Skills.Combat <= 2))
        {
            return new PartyGoalDecision
            {
                Goal = nameof(LongTermGoalType.SeekAllies),
                Reason = $"{leader.Name} doesn't want to survive alone."
            };
        }

        // 2. Silná autokracie s bezohledným vůdcem vyráží na nájezd
        if (party.Governance == GovernanceType.Autocracy && isAggressive && otherPartiesCount > 0 && leader.Skills.Combat >= 3)
        {
            return new PartyGoalDecision
            {
                Goal = nameof(LongTermGoalType.RaidAndDominate),
                Reason = $"{leader.Name} wants to subjugate weaker survivors."
            };
        }

        // 3. Usazená skupina (nebo větší skupina) postaví nejlépe ohodnocený dostupný projekt
        if (availableBlueprints.Count > 0 && (party.IsSettled || alive.Count >= 2))
        {
            var chosen = availableBlueprints.First();
            return new PartyGoalDecision
            {
                Goal = nameof(LongTermGoalType.BuildProject),
                BlueprintId = chosen.Id,
                Reason = $"Building {chosen.Name} is the top priority for our survival."
            };
        }

        // 4. Neusazená skupina o 2+ lidech se usadí
        if (!party.IsSettled && alive.Count >= 2 && !isAggressive)
        {
            return new PartyGoalDecision
            {
                Goal = nameof(LongTermGoalType.SettleDown),
                Reason = "We have enough people to establish a permanent camp."
            };
        }

        // 5. Výchozí průzkum
        return new PartyGoalDecision
        {
            Goal = nameof(LongTermGoalType.SurviveAndExplore),
            Reason = "Scouting the wasteland for supplies and blueprints."
        };
    }
}
