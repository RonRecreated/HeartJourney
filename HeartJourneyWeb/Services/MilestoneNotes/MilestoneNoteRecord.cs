using System.Text.Json.Serialization;

namespace HeartJourneyWeb.Services.MilestoneNotes;

public class MilestoneNoteRecord
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; }

    [JsonPropertyName("user_id")]
    public string UserId { get; set; } = string.Empty;

    [JsonPropertyName("journey_slug")]
    public string JourneySlug { get; set; } = string.Empty;

    [JsonPropertyName("milestone_slug")]
    public string MilestoneSlug { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }
}
