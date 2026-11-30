namespace zombie_hra.Config
{
    public static class MemoryTemplates
    {
        // --- ENCOUNTERS ---
        public static string CombatWon(string enemyLeader) => $"Won a fight against {enemyLeader}'s party.";
        public static string CombatLost(string enemyLeader) => $"Lost a fight against {enemyLeader}'s party.";
        public static string Allied(string otherLeader, string reason) => $"Merged with {otherLeader}'s party: {reason}";
        public static string Traded(string otherLeader, string reason) => $"Traded supplies with {otherLeader}'s party: {reason}";
        public static string ExtortedOthers(string victimLeader, string reason) => $"Extorted supplies from {victimLeader}'s party: {reason}";
        public static string GotExtorted(string aggLeader, string reason) => $"Robbed of supplies by {aggLeader}'s party: {reason}";
        public static string PeacefulMeet(string reason) => $"Met another party and parted peacefully: {reason}";
        public static string Enslaved(string masterName) => $"Captured and enslaved by {masterName}'s party.";
        public static string TookSlave(string captiveName) => $"Enslaved {captiveName} after winning a fight.";
        // --- MUTINY ---
        public static string MutinyExecutedTyrant(string leaderName, string reason) => $"Overthrew and executed tyrant {leaderName}: {reason}";
        public static string MutinyExiledTyrant(string leaderName, string reason) => $"Exiled tyrant {leaderName} from the party: {reason}";
        public static string GotExiled(string reason) => $"Exiled by my own party into the wasteland: {reason}";
        public static string MutinyCompromiseLeader(string reason) => $"Backed down, disarmed, and shared power: {reason}";
        public static string MutinyCompromiseRebel(string leaderName, string reason) => $"Forced {leaderName} into a democratic compromise: {reason}";
        public static string MutinyCrushedLeader(string reason) => $"Brutally crushed a mutiny in my party: {reason}";
        public static string MutinyFailedRebel(string leaderName, string reason) => $"Mutiny against {leaderName} failed and we were beaten: {reason}";

        // --- OFFLINE FALLBACK REASONS ---
        public static class Fallback
        {
            public const string Attack = "Tension escalated into open violence.";
            public const string Extort = "The stronger party leveraged its power to demand supplies.";
            public const string Trade = "Both parties agreed on a quick supply exchange.";
            public const string Ally = "Both parties decided survival odds are better together.";
            public const string Ignore = "Both parties cautiously moved on without conflict.";

            public const string MutinyExecute = "Despair boiled over and the rebels killed the tyrant.";
            public const string MutinyExile = "Rebels spared the tyrant's life and cast them out.";
            public const string MutinyCompromise = "The leader backed down and agreed to equal power.";
            public const string MutinyCrush = "The tyrant brutally suppressed the uprising.";
        }
    }
}
