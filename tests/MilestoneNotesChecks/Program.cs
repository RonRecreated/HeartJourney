using System.Net;
using System.Reflection;
using System.Text.Json;
using HeartJourneyWeb.Features.Milestone;
using HeartJourneyWeb.Helpers;
using HeartJourneyWeb.Services.Auth;
using HeartJourneyWeb.Services.MilestoneNotes;
using HeartJourneyWeb.Services.Supabase;
using Microsoft.Extensions.Options;

// Dependency-free checks: no network, account changes, or real note content.
var count = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAILED: " + name);
    count++;
}
async Task ExpectFailure(Func<Task> action, string name)
{
    try { await action(); }
    catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
    {
        Check(!ex.Message.Contains("private-database-detail"), name);
        return;
    }
    throw new Exception("FAILED: " + name);
}

var auth = DispatchProxy.Create<IAuthService, NotesAuthProxy>();
var authProxy = (NotesAuthProxy)(object)auth;
var handler = new NotesHandler();
var service = new MilestoneNoteService(new HttpClient(handler), auth,
    Options.Create(new SupabaseOptions { Url = "https://api.example.test/", Key = "test-key" }));
var id = Guid.Parse("00000000-0000-0000-0000-000000000001");
var records = await service.GetNotesForMilestoneAsync("relationship", "single");
Check(records.Single().Id == id && records.Single().Body == "A thought.", "load typed note records");
Check(records.Single().CreatedAt.Offset == TimeSpan.Zero, "load database timestamps");
Check(handler.Method == HttpMethod.Get && handler.Uri!.AbsolutePath == "/rest/v1/milestone_notes", "load notes table");
Check(handler.Uri!.Query.Contains("user_id=eq.test-user") && handler.Uri.Query.Contains("journey_slug=eq.relationship")
    && handler.Uri.Query.Contains("milestone_slug=eq.single"), "scope reads to authenticated owner and milestone");
Check(handler.Uri.Query.Contains("order=created_at.desc,id.desc"), "load newest entries first");
Check(handler.Authorization == "Bearer test-token" && handler.ApiKey == "test-key", "send user JWT and API key");

var saved = await service.SaveNoteAsync(new SaveMilestoneNoteRequest
{
    JourneySlug = "relationship", MilestoneSlug = "single", Title = "  A title  ", Body = "  A thought.  "
});
Check(saved.Id == id && handler.Method == HttpMethod.Post && handler.Prefer == "return=representation", "create and read saved note");
using (var payload = JsonDocument.Parse(handler.Body!))
{
    var root = payload.RootElement;
    Check(root.GetProperty("user_id").GetString() == "test-user", "creation uses authenticated owner");
    Check(root.GetProperty("journey_slug").GetString() == "relationship" && root.GetProperty("milestone_slug").GetString() == "single", "creation includes milestone context");
    Check(root.GetProperty("title").GetString() == "A title" && root.GetProperty("body").GetString() == "A thought.", "trim saved title and text");
    Check(!root.TryGetProperty("id", out _) && !root.TryGetProperty("updated_at", out _), "database creates ID and timestamps");
}

await service.SaveNoteAsync(new SaveMilestoneNoteRequest
{
    Id = id, JourneySlug = "relationship", MilestoneSlug = "single", Title = " ", Body = "Edited."
});
Check(handler.Method == HttpMethod.Patch && handler.Uri!.Query.Contains($"id=eq.{id}"), "update a specific note");
Check(handler.Uri!.Query.Contains("user_id=eq.test-user") && handler.Uri.Query.Contains("milestone_slug=eq.single"), "scope update to owner and milestone");
using (var payload = JsonDocument.Parse(handler.Body!))
{
    Check(payload.RootElement.GetProperty("title").ValueKind == JsonValueKind.Null, "clearing title sends explicit null");
    Check(payload.RootElement.EnumerateObject().Count() == 2, "update changes only title and body");
}

await service.DeleteNoteAsync("relationship", "single", id);
Check(handler.Method == HttpMethod.Delete && handler.Uri!.Query.Contains($"id=eq.{id}"), "delete a specific note");
Check(handler.Uri!.Query.Contains("user_id=eq.test-user") && handler.Uri.Query.Contains("journey_slug=eq.relationship")
    && handler.Uri.Query.Contains("milestone_slug=eq.single"), "scope delete to owner and milestone");

var calls = handler.Calls;
foreach (var body in new[] { "", " \r\n\t", new string('a', SaveMilestoneNoteRequest.MaxBodyLength + 1) })
    await ExpectFailure(() => service.SaveNoteAsync(new SaveMilestoneNoteRequest
        { JourneySlug = "relationship", MilestoneSlug = "single", Body = body }), "reject invalid body");
await ExpectFailure(() => service.SaveNoteAsync(new SaveMilestoneNoteRequest
{
    JourneySlug = "relationship", MilestoneSlug = "single", Body = "Text",
    Title = new string('a', SaveMilestoneNoteRequest.MaxTitleLength + 1)
}), "reject overlong title");
await ExpectFailure(() => service.GetNotesForMilestoneAsync("", "single"), "reject missing journey scope");
Check(handler.Calls == calls, "invalid requests never reach database");

handler.EmptyResult = true;
await ExpectFailure(() => service.SaveNoteAsync(new SaveMilestoneNoteRequest
    { Id = id, JourneySlug = "relationship", MilestoneSlug = "single", Body = "Text" }), "missing updated row is not reported as saved");
handler.EmptyResult = false;
handler.Status = HttpStatusCode.Forbidden;
await ExpectFailure(() => service.GetNotesForMilestoneAsync("relationship", "single"), "hide server errors");
handler.Status = HttpStatusCode.OK;
authProxy.SignedIn = false;
calls = handler.Calls;
await ExpectFailure(() => service.GetNotesForMilestoneAsync("relationship", "single"), "signed-out read denied");
await ExpectFailure(() => service.SaveNoteAsync(new SaveMilestoneNoteRequest
    { JourneySlug = "relationship", MilestoneSlug = "single", Body = "Text" }), "signed-out save denied");
await ExpectFailure(() => service.DeleteNoteAsync("relationship", "single", id), "signed-out delete denied");
Check(handler.Calls == calls, "signed-out operations make no requests");
authProxy.SignedIn = true;
authProxy.Token = null;
await ExpectFailure(() => service.GetNotesForMilestoneAsync("relationship", "single"), "expired session denied");
Check(handler.Calls == calls, "expired session makes no requests");
Check(!JourneyPreviewNavigation.IsPreviewPage(typeof(MilestoneNotesPage)), "notes remain behind journey access guard");
count += await PageChecks.RunAsync();
Console.WriteLine($"Passed {count} milestone notes checks.");

public class NotesAuthProxy : DispatchProxy
{
    public bool SignedIn { get; set; } = true;
    public string? Token { get; set; } = "test-token";
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
    {
        nameof(IAuthService.InitializeAsync) => Task.CompletedTask,
        nameof(IAuthService.GetValidAccessTokenAsync) => Task.FromResult(Token),
        "get_IsSignedIn" => SignedIn,
        "get_UserId" => "test-user",
        _ => throw new NotSupportedException(method?.Name)
    };
}

sealed class NotesHandler : HttpMessageHandler
{
    public HttpMethod? Method { get; private set; }
    public Uri? Uri { get; private set; }
    public string? Body { get; private set; }
    public string? Authorization { get; private set; }
    public string? ApiKey { get; private set; }
    public string? Prefer { get; private set; }
    public int Calls { get; private set; }
    public bool EmptyResult { get; set; }
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        Method = request.Method;
        Uri = request.RequestUri;
        Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Authorization = request.Headers.Authorization?.ToString();
        ApiKey = request.Headers.GetValues("apikey").Single();
        Prefer = request.Headers.TryGetValues("Prefer", out var values) ? values.Single() : null;
        return new HttpResponseMessage(Status)
        {
            Content = new StringContent(Status != HttpStatusCode.OK ? "private-database-detail" : EmptyResult ? "[]" : """
                [{"id":"00000000-0000-0000-0000-000000000001","user_id":"test-user","journey_slug":"relationship",
                  "milestone_slug":"single","title":null,"body":"A thought.",
                  "created_at":"2026-12-07T12:00:00+00:00","updated_at":"2026-12-07T12:00:00+00:00"}]
                """)
        };
    }
}
