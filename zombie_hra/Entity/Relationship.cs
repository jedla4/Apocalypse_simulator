using System;
using System.Collections.Generic;
using System.Text;

namespace zombie_hra.Entity
{
    public class Relationship
    {
        public Guid TargetId { get; set; }
        public string TargetName { get; set; } // Pro snadnější čitelnost v LLM

        // Hodnoty od -100 (Nenávist/Pohrdání) do +100 (Slepost/Respekt)
        public int Trust { get; set; } = 0;
        public int Respect { get; set; } = 0;

        public Relationship(Guid targetId, string targetName)
        {
            TargetId = targetId;
            TargetName = targetName;
        }
    }
}
