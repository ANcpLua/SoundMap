using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SoundMap.Core;

// A single Railway replica owns this bounded inbox on its persistent volume.
public sealed class FeedbackStore
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly SemaphoreSlim gate = new(1);
    readonly string? directory;
    readonly string key;
    readonly Queue<DateTimeOffset> submissions = new();
    public bool Enabled => directory is not null && key.Length >= 32;
    public const int RetentionDays = 30;

    public FeedbackStore()
    {
        key = Environment.GetEnvironmentVariable("SOUNDMAP_FEEDBACK_KEY") ?? "";
        var path = Environment.GetEnvironmentVariable("SOUNDMAP_FEEDBACK_PATH");
        if (!string.IsNullOrWhiteSpace(path)) directory = Path.GetFullPath(path);
    }

    void RequireEnabled() { if (!Enabled) throw new SoundMapException("feedback-unavailable", "Feedback is not available right now. Please try again later.", 503); }
    public void Authorize(HttpContext context)
    {
        RequireEnabled();
        context.Response.Headers.CacheControl = "no-store";
        var supplied = context.Request.Headers.Authorization.ToString();
        if (!supplied.StartsWith("Bearer ", StringComparison.Ordinal) || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(supplied[7..])), SHA256.HashData(Encoding.UTF8.GetBytes(key))))
            throw new SoundMapException("inbox-locked", "Enter your private inbox key.", 401);
    }

    static string Clean(string? value, int min, int max, string label)
    {
        value = value?.Trim() ?? "";
        if (value.Length < min || value.Length > max || value.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            throw new SoundMapException("feedback-invalid", $"{label} must contain {min}–{max} characters without control characters.");
        return value;
    }

    async Task<List<FeedbackEntry>> Read()
    {
        Directory.CreateDirectory(directory!);
        var items = new List<FeedbackEntry>();
        foreach (var file in Directory.EnumerateFiles(directory!, "*.json"))
        {
            var entry = JsonSerializer.Deserialize<FeedbackEntry>(await File.ReadAllTextAsync(file), Json) ?? throw new IOException("Invalid feedback record.");
            if (entry.CreatedAt < DateTimeOffset.UtcNow.AddDays(-RetentionDays)) File.Delete(file);
            else items.Add(entry);
        }
        return items.OrderByDescending(x => x.CreatedAt).ToList();
    }

    async Task Write(FeedbackEntry entry)
    {
        var path = Path.Combine(directory!, entry.Id + ".json");
        var temporary = path + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            { await JsonSerializer.SerializeAsync(stream, entry, Json); await stream.FlushAsync(); stream.Flush(true); }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    async Task<T> Locked<T>(Func<Task<T>> work)
    {
        RequireEnabled();
        await gate.WaitAsync();
        try { return await work(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        { throw new SoundMapException("feedback-storage", "The feedback inbox is temporarily unavailable. Your message was not confirmed saved; please retry.", 503); }
        finally { gate.Release(); }
    }

    public Task<FeedbackEntry> Add(FeedbackRequest request) => Locked(async () =>
    {
        var message = Clean(request.Message, 10, 2000, "Feedback");
        if (request.Category is not ("pronunciation" or "interface" or "suggestion" or "other")) throw new SoundMapException("feedback-category", "Choose a feedback category.");
        FeedbackContext? context = request.Context is null ? null : new(Clean(request.Context.Text, 0, 500, "Included text"), Clean(request.Context.SourceLanguage, 1, 20, "Source language"), Clean(request.Context.ReaderLanguage, 1, 20, "Reader language"));
        var items = await Read();
        var now = DateTimeOffset.UtcNow;
        while (submissions.TryPeek(out var time) && time < now.AddMinutes(-1)) submissions.Dequeue();
        if (submissions.Count >= 20) throw new SoundMapException("feedback-busy", "Many messages have arrived. Please try again in a minute.", 429);
        if (items.Count >= 1000) throw new SoundMapException("feedback-full", "The inbox is full. Please try again after it has been reviewed.", 503);
        var entry = new FeedbackEntry(Guid.NewGuid().ToString("N"), now, request.Category, message, context, false);
        await Write(entry); submissions.Enqueue(now); return entry;
    });
    public Task<List<FeedbackEntry>> List() => Locked(Read);
    public Task<FeedbackEntry> Review(string id, bool reviewed) => Locked(async () =>
    {
        var items = await Read();
        var entry = items.Find(x => x.Id == id) ?? throw new SoundMapException("feedback-not-found", "This message is no longer in the inbox.", 404);
        entry = entry with { Reviewed = reviewed }; await Write(entry); return entry;
    });
    public Task<int> ClearReviewed() => Locked(async () =>
    {
        var items = (await Read()).Where(x => x.Reviewed).ToArray();
        foreach (var entry in items) File.Delete(Path.Combine(directory!, entry.Id + ".json"));
        return items.Length;
    });
}
public sealed record FeedbackContext(string Text, string SourceLanguage, string ReaderLanguage);
public sealed record FeedbackRequest(string Category, string Message, FeedbackContext? Context = null);
public sealed record FeedbackEntry(string Id, DateTimeOffset CreatedAt, string Category, string Message, FeedbackContext? Context, bool Reviewed);
public sealed record FeedbackReview(bool Reviewed);
