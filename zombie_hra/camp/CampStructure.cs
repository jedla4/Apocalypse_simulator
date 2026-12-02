public class CampStructure
{
    public Guid Id { get; } = Guid.NewGuid();
    public string BlueprintId { get; set; }
    public int Integrity { get; set; } = 100;   // 0–100 %
    public bool IsPowered { get; set; } = true;
    public bool IsStaffed { get; set; } = true;
    public bool HasFuel { get; set; } = true;
    public List<Guid> AssignedWorkerIds { get; } = new();

    public int FuelTicksRemaining { get; set; } = 0;
    public int FuelMaxTicks { get; set; } = 0;
    public int AssignedWorkersCount => AssignedWorkerIds.Count;
    public bool IsFunctional => Integrity > 0 && IsPowered && IsStaffed && HasFuel;

    public CampStructure(string blueprintId, int integrity = 100)
    {
        BlueprintId = blueprintId;
        Integrity = Math.Clamp(integrity, 0, 100);
    }
}