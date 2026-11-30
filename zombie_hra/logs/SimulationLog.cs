public static class SimulationLog
{
    private const int MaxEntries = 150;
    public static int CurrentTick { get; set; } = 0;
    public static List<LogEntry> Entries { get; private set; } = new List<LogEntry>();

    public static void Add(string category, string message, int? tickOverride = null)
    {
        int tick = tickOverride ?? CurrentTick;
        var entry = new LogEntry
        {
            Tick = tick,
            Category = category.ToUpper(),
            Message = message
        };

        Entries.Add(entry);
        if (Entries.Count > MaxEntries)
        {
            Entries.RemoveAt(0); // Udržujeme jen posledních 150 záznamů
        }

        // Zachováme i výpis do konzole
        Console.WriteLine($"[Tick {tick}] [{entry.Category}] {message}");
    }

    public static List<LogEntry> GetRecent(int count = 50)
    {
        return Entries.TakeLast(count).Reverse().ToList(); // Nejnovější nahoře
    }
    public static void Clear()
    {
        Entries.Clear();
        CurrentTick = 0;
    }
}
