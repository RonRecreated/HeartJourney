namespace HeartJourneyWeb.Services.MilestoneNotes;

public class SaveMilestoneNoteRequest
{
    public const int MaxTitleLength = 160;
    public const int MaxBodyLength = 20_000;

    public Guid? Id { get; set; }
    public string JourneySlug { get; set; } = string.Empty;
    public string MilestoneSlug { get; set; } = string.Empty;
    public string? Title { get; set; }
    public string Body { get; set; } = string.Empty;
}
