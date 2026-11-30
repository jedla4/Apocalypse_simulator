using System.Text.Json.Serialization;

public class MutinyDecision
{
    [JsonPropertyName("action")]
    public string Action { get; set; } // "EXECUTE", "EXILE", "COMPROMISE", "CRUSH"

    [JsonPropertyName("dialogue")]
    public string Dialogue { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; }
}
