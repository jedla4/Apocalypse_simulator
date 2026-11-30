public class HealthCondition
{
    public Guid Id { get; } = Guid.NewGuid();
    public ConditionType Type { get; }
    public string Name { get; set; }
    public int Severity { get; set; }        // 1–100
    public bool IsTreated { get; set; }      // Obvázáno / dlahováno / nasazena antibiotika
    public bool IsContagious { get; set; }   // Přenáší se v rámci jednoho tábora
    public int TicksActive { get; set; } = 0;

    public HealthCondition(ConditionType type, string name, int severity, bool isContagious = false)
    {
        Type = type;
        Name = name;
        Severity = Math.Clamp(severity, 1, 100);
        IsContagious = isContagious;
    }

    public bool IsOpenWound => Type == ConditionType.BleedingWound || Type == ConditionType.DeepWound;

    public string GetLabel()
    {
        string status = IsTreated ? ", treated" : "";
        return $"{Name} ({Severity}%{status})";
    }
}