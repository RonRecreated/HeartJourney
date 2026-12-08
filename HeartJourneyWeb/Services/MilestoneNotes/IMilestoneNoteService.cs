namespace HeartJourneyWeb.Services.MilestoneNotes;

public interface IMilestoneNoteService
{
    Task<IReadOnlyList<MilestoneNoteRecord>> GetNotesForMilestoneAsync(
        string journeySlug, string milestoneSlug, CancellationToken cancellationToken = default);

    Task<MilestoneNoteRecord> SaveNoteAsync(
        SaveMilestoneNoteRequest note, CancellationToken cancellationToken = default);

    Task DeleteNoteAsync(
        string journeySlug, string milestoneSlug, Guid noteId, CancellationToken cancellationToken = default);
}
