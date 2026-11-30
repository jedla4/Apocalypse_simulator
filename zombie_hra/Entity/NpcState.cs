namespace zombie_hra.Entity
{
    public enum EntityState
    {
        Exploring,      // Normální stav (chodí, lootuje)
        Confrontation,   // Zablokován v setkání s jinou postavou   
        Fleeing,
        Dead
    }
}
