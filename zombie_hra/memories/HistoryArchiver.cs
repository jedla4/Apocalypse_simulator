using System.IO;
using System.Text.Json;
using zombie_hra.Entity;

namespace zombie_hra.memories
{
    public static class HistoryArchiver
    {
        private static readonly string LogDirectory = "LLM_ContextLogs";

        public static void SaveNpcMemory(NpcEntity npc)
        {
            if (!Directory.Exists(LogDirectory))
            {
                Directory.CreateDirectory(LogDirectory);
            }

            var exportData = new
            {
                Id = npc.Id,
                Name = npc.Name,
                Archetype = npc.Stats.Archetype,
                Traits = new { npc.Stats.Strength, npc.Stats.baseline_Courage, npc.Stats.Morality },
                Memory = npc.MemoryLog,
                Relationships = npc.Relationships.Values
            };

            // Hezky zformátovaný JSON (indentace), abys ho mohl při vývoji sám snadno číst
            var options = new JsonSerializerOptions { WriteIndented = true };
            string json = JsonSerializer.Serialize(exportData, options);

            string filePath = Path.Combine(LogDirectory, $"npc_{npc.Name}_{npc.Id.ToString().Substring(0, 4)}.json");
            File.WriteAllText(filePath, json);
        }
    }
}