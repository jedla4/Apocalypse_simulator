using System;
using System.Collections.Generic;
using System.Text;

namespace zombie_hra.memories
{
    public class MemoryEntry
    {
        public int Tick { get; set; }
        public string EventType { get; set; } // Např. "COMBAT", "ALLIANCE", "SHARED_LOOT"
        public string Description { get; set; }

        public MemoryEntry(int tick, string eventType, string description)
        {
            Tick = tick;
            EventType = eventType;
            Description = description;
        }
    }
}
