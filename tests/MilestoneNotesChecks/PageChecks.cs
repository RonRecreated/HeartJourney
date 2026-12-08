using System.Reflection;
using HeartJourney.Core.Features.Milestone;
using HeartJourney.Core.Services.Interfaces;
using HeartJourneyWeb.Features.Milestone;
using HeartJourneyWeb.Services.Auth;
using HeartJourneyWeb.Services.MilestoneNotes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

static class PageChecks
{
    public static async Task<int> RunAsync()
    {
        var count = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new Exception("FAILED: " + name);
            count++;
        }
        var notes = new PageNoteService();
        var js = new ConfirmJs();
        var auth = DispatchProxy.Create<IAuthService, NotesAuthProxy>();
        var content = DispatchProxy.Create<IContentRepository, NotesContentProxy>();
        using var services = new ServiceCollection().AddLogging()
            .AddSingleton(auth).AddSingleton(content).AddSingleton<IMilestoneNoteService>(notes)
            .AddSingleton<IJSRuntime>(js).AddSingleton<NavigationManager>(new NotesNavigation())
            .BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<NotesTestPage>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["JourneySlug"] = "relationship", ["MilestoneSlug"] = "single" }));
            var page = NotesTestPage.Instance!;
            string Html() => root.ToHtmlString();
            async Task Act(string method, params object[] args)
            {
                await page.CallAsync(method, args);
                page.Refresh();
            }

            Check(Html().Contains("Your notes (1)") && Html().Contains("Write a note"), "render editor and saved entries");
            Check(Html().Contains("&lt;script&gt;") && !Html().Contains("<script>"), "render journal text as escaped plain text");
            page.Set("_body", "Keep this draft.");
            notes.FailSave = true;
            await Act("SaveAsync");
            Check(page.Get<string>("_body") == "Keep this draft." && Html().Contains("Your text is still here"), "failed save preserves draft");
            await Act("OnParametersSetAsync");
            Check(page.Get<string>("_body") == "Keep this draft.", "parent render preserves draft for the same route");

            js.Confirm = false;
            var navigation = new LocationChangingContext { TargetLocation = "https://app.example.test/", IsNavigationIntercepted = true };
            await Act("BeforeNavigationAsync", navigation);
            Check((bool)typeof(LocationChangingContext).GetProperty("DidPreventNavigation", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(navigation)!, "declining discard blocks navigation");
            await Act("CancelEditAsync");
            Check(page.Get<string>("_body") == "Keep this draft.", "declining cancel preserves draft");

            notes.FailSave = false;
            await Act("SaveAsync");
            Check(Html().Contains("Note saved.") && page.Get<string>("_body") == "", "successful save clears editor and confirms save");
            Check(Html().Contains("Your notes (2)"), "successful save adds entry to list");

            await Act("EditAsync", notes.Entry);
            page.Set("_body", "Changed existing note.");
            await Act("SaveAsync");
            Check(notes.LastSavedId == notes.Entry.Id && Html().Contains("Your notes (2)"), "edit updates existing entry without duplicating it");

            js.Confirm = false;
            await Act("DeleteAsync", notes.Entry);
            Check(notes.DeleteCalls == 0 && Html().Contains("Your notes (2)"), "declining delete leaves notes intact");
            js.Confirm = true;
            await Act("DeleteAsync", notes.Entry);
            Check(notes.DeleteCalls == 1 && Html().Contains("Your notes (1)"), "confirmed delete removes entry");

            notes.FailLoad = true;
            await Act("LoadAsync");
            Check(Html().Contains("Your notes could not be loaded") && Html().Contains("Try again"), "load errors offer retry");
            notes.FailLoad = false;
            await Act("LoadAsync");
            Check(Html().Contains("Write a note"), "retry restores notes editor");
        });
        return count;
    }
}

public class NotesTestPage : MilestoneNotesPage
{
    public static NotesTestPage? Instance { get; private set; }
    protected override void OnInitialized() => Instance = this;
    public void Refresh() => StateHasChanged();
    public void Set(string name, object value) => typeof(MilestoneNotesPage).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(this, value);
    public T Get<T>(string name) => (T)typeof(MilestoneNotesPage).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(this)!;
    public Task CallAsync(string method, object[] args) => (Task)typeof(MilestoneNotesPage)
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, args)!;
}

public class NotesContentProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? args) =>
        method?.Name == nameof(IContentRepository.GetMilestoneDetailBySlugsAsync)
            ? Task.FromResult<MilestoneDetailView?>(new() { Title = "Single", Slug = "single", JourneySlug = "relationship" })
            : throw new NotSupportedException(method?.Name);
}

sealed class PageNoteService : IMilestoneNoteService
{
    public MilestoneNoteRecord Entry { get; } = new()
    {
        Id = Guid.NewGuid(), Body = "<script>alert('test')</script>\nA second line.",
        CreatedAt = DateTimeOffset.UtcNow.AddDays(-1), UpdatedAt = DateTimeOffset.UtcNow.AddDays(-1)
    };
    public bool FailSave { get; set; }
    public bool FailLoad { get; set; }
    public Guid? LastSavedId { get; private set; }
    public int DeleteCalls { get; private set; }
    public Task<IReadOnlyList<MilestoneNoteRecord>> GetNotesForMilestoneAsync(string journeySlug, string milestoneSlug, CancellationToken cancellationToken = default)
        => FailLoad ? throw new InvalidOperationException("Test load failure") : Task.FromResult<IReadOnlyList<MilestoneNoteRecord>>([Entry]);
    public Task<MilestoneNoteRecord> SaveNoteAsync(SaveMilestoneNoteRequest note, CancellationToken cancellationToken = default)
    {
        if (FailSave) throw new InvalidOperationException("Test save failure");
        LastSavedId = note.Id;
        return Task.FromResult(new MilestoneNoteRecord
        {
            Id = note.Id ?? Guid.NewGuid(), Title = note.Title, Body = note.Body,
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        });
    }
    public Task DeleteNoteAsync(string journeySlug, string milestoneSlug, Guid noteId, CancellationToken cancellationToken = default)
    {
        DeleteCalls++;
        return Task.CompletedTask;
    }
}

sealed class NotesNavigation : NavigationManager
{
    public NotesNavigation() => Initialize("https://app.example.test/", "https://app.example.test/journeys/relationship/milestones/single/notes");
    protected override void NavigateToCore(string uri, bool forceLoad) => throw new NotSupportedException();
}

sealed class ConfirmJs : IJSRuntime
{
    public bool Confirm { get; set; }
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
        ValueTask.FromResult(identifier == "confirm" ? (TValue)(object)Confirm : default!);
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
}
