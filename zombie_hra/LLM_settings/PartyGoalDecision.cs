using System.Text.Json.Serialization;

namespace zombie_hra
{
    public class PartyGoalDecision
    {
        [JsonPropertyName("goal")]
        public string Goal { get; set; } = "SurviveAndExplore";

        [JsonPropertyName("blueprint_id")]
        public string? BlueprintId { get; set; }

        [JsonPropertyName("reason")]
        public string Reason { get; set; } = "Surviving day by day.";
    }
}