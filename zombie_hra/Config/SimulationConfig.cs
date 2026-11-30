namespace zombie_hra.Config
{
    public static class SimulationConfig
    {
        // --- MAPA A POHYB (Party.cs) ---
        public static int MapSize { get; set; } = 16;
        public static int TicksPerChunkMove { get; set; } = 3;
        public static int VisitedChunksMemoryLimit { get; set; } = 10;

        // --- METABOLISMUS A LÉČENÍ (NpcEntity.cs) ---
        public static int SatietyDecayPerTick { get; set; } = 2;
        public static int StarvationHealthDamage { get; set; } = 2;
        public static int AutoEatSatietyThreshold { get; set; } = 75;
        public static int CriticalHungerThreshold { get; set; } = 40;
        public static int EmergencyHealHealthThreshold { get; set; } = 30;

        // --- PSYCHOLOGIE A ROZHODOVÁNÍ (NpcEntity.cs & Party.cs) ---
        public static int DespairFromNoFoodInInventory { get; set; } = 30;
        public static int DespairFromCriticalHunger { get; set; } = 70;
        public static int DespairHealthThreshold { get; set; } = 50;

        public static int CourageThresholdForCity { get; set; } = 70;
        public static int CourageThresholdForTown { get; set; } = 40;

        // --- SETKÁNÍ, ALIANCE A BOJ (GameEngine.cs & EncounterEvent.cs) ---
        public static int EncounterDetectionChance { get; set; } = 80; // % šance, že si skupiny všimnou jedna druhé
        public static int MaxPartySizeForMerge { get; set; } = 16;      // Maximální součet členů pro pokojné spojení (2 = jen dva samotáři)
        public static int AllianceFormationChance { get; set; } = 50;  // % šance na spojení místo boje

        public static int CombatLuckRollMax { get; set; } = 21;        // Horní hranice pro Random.Next (0 až 20)
        public static int CombatDamageMin { get; set; } = 10;
        public static int CombatDamageMax { get; set; } = 31;          // Horní hranice pro Random.Next (10 až 30)

        public static int CombatLoserDespairPenalty { get; set; } = 30;
        public static int CombatWinnerDespairRelief { get; set; } = 10;
        public static int FleeMaxDistance { get; set; } = 3;           // Vzdálenost úprku v chuncích (-3 až +3)
        // --- PSYCHOLOGIE A VZPOURA ---
        public static int MutinyDespairThreshold { get; set; } = 20; // Průměrné zoufalství podřízených, kdy dojde k explozi

        // --- LLM INTEGRACE ---
        public static bool UseLlm { get; set; } = true;

        // Příklady endpointů:
        // Ollama:     "http://localhost:11434/v1/chat/completions"
        // LM Studio:  "http://localhost:1234/v1/chat/completions"
        // OpenRouter: "https://openrouter.ai/api/v1/chat/completions"
        // Gemini:     "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions"
        public static string LlmEndpointUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions";
        public static string[] LlmModels { get; set; } = new[]
                {
        "gemini-flash-lite-latest",
            "gemma-4-26b-a4b-it",
            "gemma-4-31b-it",
            "gemini-3.8-flash"
        };
        public static int LlmPerAttemptTimeoutSeconds { get; set; } = 15; // Případně "gemini-2.5-flash-lite" pro ještě rychlejší odezvu
        public static string LlmApiKey { get; set; } = Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? "";
        public static int LlmTimeoutSeconds { get; set; } = 30;
    }
}
