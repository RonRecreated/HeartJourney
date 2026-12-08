using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeartJourneyWeb.Services.Auth;
using HeartJourneyWeb.Services.Supabase;
using Microsoft.Extensions.Options;

namespace HeartJourneyWeb.Services.MilestoneNotes;

public class MilestoneNoteService(
    HttpClient httpClient, IAuthService authService, IOptions<SupabaseOptions> options)
    : IMilestoneNoteService
{
    public async Task<IReadOnlyList<MilestoneNoteRecord>> GetNotesForMilestoneAsync(
        string journeySlug, string milestoneSlug, CancellationToken cancellationToken = default)
    {
        var userId = await RequireUserAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get,
            ScopedUrl(userId, journeySlug, milestoneSlug) + "&order=created_at.desc,id.desc");
        using var response = await SendAsync(request, cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<MilestoneNoteRecord>>(cancellationToken)
            ?? [];
    }

    public async Task<MilestoneNoteRecord> SaveNoteAsync(
        SaveMilestoneNoteRequest note, CancellationToken cancellationToken = default)
    {
        var userId = await RequireUserAsync();
        if (string.IsNullOrWhiteSpace(note.Body))
            throw new ArgumentException("Write a note before saving.");
        if (note.Body.Length > SaveMilestoneNoteRequest.MaxBodyLength)
            throw new ArgumentException($"Notes can contain up to {SaveMilestoneNoteRequest.MaxBodyLength:N0} characters.");
        if (note.Title?.Length > SaveMilestoneNoteRequest.MaxTitleLength)
            throw new ArgumentException($"Titles can contain up to {SaveMilestoneNoteRequest.MaxTitleLength} characters.");

        // Both route keys and the authenticated owner scope every read/change.
        var scopedUrl = ScopedUrl(userId, note.JourneySlug, note.MilestoneSlug);
        var title = string.IsNullOrWhiteSpace(note.Title) ? null : note.Title.Trim();
        var body = note.Body.Trim();
        using var request = note.Id is { } id
            ? new HttpRequestMessage(HttpMethod.Patch, scopedUrl + $"&id=eq.{id}")
            {
                Content = JsonContent.Create(new { title, body })
            }
            : new HttpRequestMessage(HttpMethod.Post, TableUrl)
            {
                Content = JsonContent.Create(new
                {
                    user_id = userId,
                    journey_slug = note.JourneySlug,
                    milestone_slug = note.MilestoneSlug,
                    title,
                    body
                })
            };
        request.Headers.TryAddWithoutValidation("Prefer", "return=representation");
        using var response = await SendAsync(request, cancellationToken);
        var records = await response.Content.ReadFromJsonAsync<List<MilestoneNoteRecord>>(cancellationToken);
        return records?.SingleOrDefault()
            ?? throw new InvalidOperationException("This note could not be saved. It may have been deleted. Reload your notes and try again.");
    }

    public async Task DeleteNoteAsync(
        string journeySlug, string milestoneSlug, Guid noteId, CancellationToken cancellationToken = default)
    {
        var userId = await RequireUserAsync();
        using var request = new HttpRequestMessage(HttpMethod.Delete,
            ScopedUrl(userId, journeySlug, milestoneSlug) + $"&id=eq.{noteId}");
        using var response = await SendAsync(request, cancellationToken);
    }

    private string TableUrl => $"{options.Value.Url.TrimEnd('/')}/rest/v1/milestone_notes";

    private string ScopedUrl(string userId, string journeySlug, string milestoneSlug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(journeySlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(milestoneSlug);
        return TableUrl + $"?user_id=eq.{Uri.EscapeDataString(userId)}"
            + $"&journey_slug=eq.{Uri.EscapeDataString(journeySlug)}"
            + $"&milestone_slug=eq.{Uri.EscapeDataString(milestoneSlug)}";
    }

    private async Task<string> RequireUserAsync()
    {
        await authService.InitializeAsync();
        if (!authService.IsSignedIn || string.IsNullOrWhiteSpace(authService.UserId))
            throw new InvalidOperationException("Please sign in to access your notes.");
        return authService.UserId;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = await authService.GetValidAccessTokenAsync();
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("Your session has expired. Please sign in again.");
        request.Headers.TryAddWithoutValidation("apikey", options.Value.Key);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await httpClient.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode)
            return response;

        var status = response.StatusCode;
        response.Dispose();
        // Never surface raw database responses or note content in the UI.
        throw new InvalidOperationException(status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? "Your notes could not be accessed. Please sign in again and retry."
            : "Your notes could not be loaded or saved. Please try again. If the problem continues, contact support.");
    }
}
