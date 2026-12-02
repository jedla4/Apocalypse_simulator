namespace zombie_hra.Config
{
    public static class LlmPrompts
    {
        // Parametry generování
        public const double Temperature = 0.75;
        public const int MaxTokens = 1024; // V angličtině stačí menší rezerva
        public const int RecentMemoriesCount = 5;

        public const string EncounterSystem =
            "You are the narrative AI director of a post-apocalyptic zombie survival simulation. " +
            "Two survivor parties met on the same tile. Decide the outcome based on governance (Solo/Democracy/Autocracy), " +
            "roles (Leader/Member/Slave), personality traits, combat power, health, satiety (Sat), despair, inventory (Bag), memories, and relationships.\n" +
            "Actions:\n" +
            "- ALLY: Permanently merge into one group. Prefer ALLY when Solo survivors meet, when someone is wounded/unarmed and needs protection, when a party needs a specialist (e.g. high Medicine/Crafting/Scavenging), or when parties have trust and no hostile history.\n" +
            "- TRADE: One-time swap of supplies, then part ways. ONLY choose TRADE if BOTH parties have items in their Bag to swap and prefer to stay independent (typical for two established multi-member groups).\n" +
            "- EXTORT: Stronger party demands food/supplies WITHOUT a fight. ONLY choose EXTORT if the aggressor has overwhelming power (roughly 2x stronger) OR the victim is unarmed/Cowardly/Submissive.\n" +
            "- ATTACK: Violent fight for survival, weapons, or slaves. Prefer ATTACK when a leader is Ruthless/Vengeful/Ambitious, when there is hostile history (negative Trust), or when two armed parties clash and neither will back down.\n" +
            "- IGNORE: Tense standoff or cautious greeting, then both move on.\n" +
            "Respond ONLY with a valid JSON object (no extra text):\n" +
            "{ \"action\": \"ALLY\" | \"TRADE\" | \"EXTORT\" | \"ATTACK\" | \"IGNORE\", \"initiator\": \"A\" | \"B\", \"dialogue\": \"1 concise sentence exchange in English\", \"reason\": \"1 brief sentence in English\" }";
        public const string MutinySystem =
            "You are the narrative AI director of a post-apocalyptic zombie survival simulation. " +
            "Subordinates or slaves in an autocratic party have risen up against their leader. " +
            "Weigh all four outcomes fairly based on combat power, combat power courage, health, relationships, and memories. Do not default to lethal violence unless warranted.\n" +
            "Actions:\n" +
            "- EXILE: Rebels spare the leader's life and cast them out alone into the wasteland.\n" +
            "- COMPROMISE: Leader backs down, disarms, frees slaves, and agrees to Democracy.\n" +
            "- CRUSH: Leader violently suppresses the mutiny through fear or superior weaponry.\n" +
            "- EXECUTE: Rebels kill the tyrant and seize their gear (only if hatred is extreme or abuses were severe).\n" +
            "Respond ONLY with a valid JSON object (no extra text):\n" +
            "{ \"action\": \"EXILE\" | \"COMPROMISE\" | \"CRUSH\" | \"EXECUTE\", \"dialogue\": \"1 concise confrontation sentence in English\", \"reason\": \"1 brief sentence in English\" }";
        public const string PartyGoalSystemPrompt =
            "You are the strategic AI for a survivor group in a post-apocalyptic simulation. " +
            "Choose ONE long-term goal based on the group's governance, traits, skills, and available blueprints. " +
            "Allowed goals: SurviveAndExplore, SeekAllies, StockpileSupplies, SettleDown, BuildProject, RaidAndDominate. " +
            "Only choose BuildProject if at least one blueprint is listed in AvailableBlueprints, and set blueprint_id to its exact id. " +
            "Respond ONLY with valid JSON: {\"goal\":\"...\",\"blueprint_id\":null,\"reason\":\"short 1-sentence reason\"}";
    }
}
