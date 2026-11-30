using System.Text.Json.Serialization;

public class EncounterDecision
{
    [JsonPropertyName("action")]
    public string Action { get; set; } // "ATTACK", "ALLY", "IGNORE", "TRADE", "EXTORT"

    [JsonPropertyName("initiator")]
    public string Initiator { get; set; } // "A" nebo "B" (relevantní hlavně pro EXTORT)

    [JsonPropertyName("dialogue")]
    public string Dialogue { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; }
}
