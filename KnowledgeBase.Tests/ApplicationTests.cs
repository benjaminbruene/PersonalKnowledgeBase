using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using KnowledgeBase;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace KnowledgeBase.Tests;

public sealed class ApplicationTests : IDisposable
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j9XcAAAAASUVORK5CYII=");
    private readonly string directory = Directory.CreateTempSubdirectory("fieldnotes-").FullName;

    [Fact]
    public async Task ValidLoginAndLogoutEstablishAndClearSession()
    {
        using var host = Factory();
        using var client = host.Browser();
        await SignIn(client);
        using var logout = await PostForm(client, "/", "/Account/Logout", []);
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/notes")).StatusCode);
    }

    [Fact]
    public async Task InvalidLoginExplainsError()
    {
        using var host = Factory();
        using var client = host.Browser();
        using var response = await PostForm(client, "/Account/Login", "/Account/Login",
            new() { ["UserName"] = "reader", ["Password"] = "incorrect" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("The username or password is incorrect.", await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task AnonymousUsersCannotViewOrManageNotes()
    {
        using var host = Factory();
        using var client = host.Browser();
        foreach (var path in new[] { "/", "/Admin", "/Notes", "/Notes/Details/1", "/Notes/Create", "/Notes/Edit/1", "/Notes/Delete/1" })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.StartsWith("/Account/Login", response.Headers.Location?.OriginalString.StartsWith("http") == true
                ? response.Headers.Location.AbsolutePath : response.Headers.Location?.OriginalString);
        }
        Assert.Equal(HttpStatusCode.Redirect,
            (await client.PostAsync("/Notes/Create", new FormUrlEncodedContent([]))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/notes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/notes/1")).StatusCode);
    }

    [Fact]
    public async Task OnlyAdministratorsCanOpenAdminArea()
    {
        using var host = Factory();
        using var reader = host.Browser();
        await SignIn(reader);
        using var denied = await reader.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync(denied.Headers.Location)).StatusCode);
        using var admin = host.Browser();
        await SignIn(admin, "admin", "AdminNotebook!26");
        using var allowed = await admin.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Contains("Administrator</td>", await allowed.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task NoteCrudSearchFilterAndDeleteConfirmationWork()
    {
        using var host = Factory();
        using var client = host.Browser();
        await SignIn(client);
        var note = await CreateNote(client);
        var details = await client.GetStringAsync($"/Notes/Details/{note.Id}");
        Assert.Contains(note.Title, details);
        Assert.Contains(note.Content, details);

        var editPath = $"/Notes/Edit/{note.Id}";
        var values = NoteFields("Revised notebook");
        values["Revision"] = Field(await client.GetStringAsync(editPath), "Revision");
        using var edited = await PostForm(client, editPath, editPath, values);
        Assert.Equal(HttpStatusCode.Redirect, edited.StatusCode);
        var updated = await client.GetFromJsonAsync<Note>($"/api/notes/{note.Id}");
        Assert.Equal("Revised notebook", updated!.Title);
        Assert.Equal(note.CreatedUtc, updated.CreatedUtc);
        Assert.True(updated.UpdatedUtc > note.UpdatedUtc);
        Assert.Contains(updated.Title, await client.GetStringAsync("/Notes?query=REVISED"));
        Assert.Contains(updated.Title, await client.GetStringAsync("/Notes?query=example%20content&category=Testing"));
        Assert.DoesNotContain(updated.Title, await client.GetStringAsync("/Notes?query=example&category=Git"));

        var deletePath = $"/Notes/Delete/{note.Id}";
        var confirmation = await client.GetStringAsync(deletePath);
        Assert.Contains("permanently deleted", confirmation);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/notes/{note.Id}")).StatusCode);
        using var deleted = await PostForm(client, deletePath, deletePath,
            new() { ["revision"] = Field(confirmation, "revision") });
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/notes/{note.Id}")).StatusCode);
    }

    [Fact]
    public async Task SavedNotesPersistAcrossHosts()
    {
        int id;
        using (var first = Factory())
        using (var client = first.Browser())
        {
            await SignIn(client);
            id = (await CreateNote(client)).Id;
        }

        using var restarted = Factory();
        using var secondClient = restarted.Browser();
        await SignIn(secondClient);
        var notes = await secondClient.GetFromJsonAsync<List<Note>>("/api/notes");
        Assert.Equal(5, notes!.Count);
        Assert.Contains(notes, note => note.Id == id && note.Title == "Integration notebook");
    }

    [Fact]
    public async Task ApiReturnsJsonRecordsAndNotFound()
    {
        using var host = Factory();
        using var client = host.Browser();
        await SignIn(client);
        using var response = await client.GetAsync("/api/notes");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var notes = await response.Content.ReadFromJsonAsync<List<Note>>();
        Assert.Equal(4, notes!.Count);
        var note = await client.GetFromJsonAsync<Note>($"/api/notes/{notes[0].Id}");
        Assert.Equal(notes[0].Title, note!.Title);
        Assert.Equal(DateTimeKind.Utc, note.CreatedUtc.Kind);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/notes/99999")).StatusCode);
    }

    [Fact]
    public async Task ValidImageCanBeUploadedReplacedAndRemoved()
    {
        using var host = Factory();
        using var client = host.Browser();
        await SignIn(client);
        using var created = await Upload(client, "/Notes/Create", NoteFields("Image note"), "sample.png", Png);
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var note = (await client.GetFromJsonAsync<List<Note>>("/api/notes"))!.First();
        Assert.Matches(@"^/uploads/[0-9a-f]{32}\.png$", note.ImagePath!);
        Assert.Contains(note.ImagePath!, await client.GetStringAsync($"/Notes/Details/{note.Id}"));
        using var anonymous = host.Browser();
        Assert.Equal(Png, await anonymous.GetByteArrayAsync(note.ImagePath));

        var edit = $"/Notes/Edit/{note.Id}";
        var fields = NoteFields("Image note");
        fields["Revision"] = Field(await client.GetStringAsync(edit), "Revision");
        using var replaced = await Upload(client, edit, fields, "replacement.png", Png);
        Assert.Equal(HttpStatusCode.Redirect, replaced.StatusCode);
        var updated = await client.GetFromJsonAsync<Note>($"/api/notes/{note.Id}");
        Assert.NotEqual(note.ImagePath, updated!.ImagePath);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(note.ImagePath)).StatusCode);
        Assert.Equal(Png, await anonymous.GetByteArrayAsync(updated.ImagePath));

        fields["Revision"] = Field(await client.GetStringAsync(edit), "Revision");
        fields["RemoveImage"] = "true";
        using var removed = await PostForm(client, edit, edit, fields);
        Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
        Assert.Null((await client.GetFromJsonAsync<Note>($"/api/notes/{note.Id}"))!.ImagePath);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(updated.ImagePath)).StatusCode);
    }

    [Theory]
    [InlineData(2 * 1024 * 1024)]
    [InlineData(2 * 1024 * 1024 + 1)]
    public async Task FilesAtOrAboveSizeLimitAreRejected(int length)
    {
        using var host = Factory();
        using var client = host.Browser();
        await SignIn(client);
        var image = new byte[length];
        Png.CopyTo(image, 0);
        using var response = await Upload(client, "/Notes/Create", NoteFields(), "large.png", image);
        Assert.Contains("Choose an image smaller than 2 MB.", await response.Content.ReadAsStringAsync());
        Assert.Empty(Directory.GetFiles(Path.Combine(directory, "uploads")));
    }

    [Theory]
    [InlineData("payload.exe", true, "Choose a JPG, JPEG, or PNG image.")]
    [InlineData("payload.png", false, "The file signature does not match the image extension.")]
    [InlineData("payload.jpg", true, "The file signature does not match the image extension.")]
    public async Task UnsupportedAndDisguisedFilesAreRejected(string filename, bool usePng, string error)
    {
        using var host = Factory();
        using var client = host.Browser();
        await SignIn(client);
        using var response = await Upload(client, "/Notes/Create", NoteFields(), filename, usePng ? Png : [0x4d, 0x5a, 0, 0]);
        Assert.Contains(error, await response.Content.ReadAsStringAsync());
        Assert.Empty(Directory.GetFiles(Path.Combine(directory, "uploads")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DashboardStatisticsFollowFeatureFlag(bool show)
    {
        using var host = Factory(show);
        using var client = host.Browser();
        await SignIn(client);
        var dashboard = await client.GetStringAsync("/");
        Assert.Equal(show, dashboard.Contains("id=\"dashboard-statistics\""));
        Assert.Contains("href=\"/Notes\">Notes</a>", dashboard);
        Assert.Contains("href=\"/Notes?category=Git\"", dashboard);
        Assert.Contains("Recently updated", dashboard);
        Assert.Contains("Browse categories", dashboard);
        Assert.Contains("Test notebook", dashboard);
    }

    [Fact]
    public async Task HealthReturnsVersionStatusAndUtcTimestamp()
    {
        using var host = Factory();
        using var client = host.Browser();
        var health = await client.GetFromJsonAsync<Health>("/health");
        Assert.Equal("healthy", health!.Status);
        Assert.Equal("1.0.0", health.AppVersion);
        Assert.Equal(TimeSpan.Zero, health.TimestampUtc.Offset);
        Assert.InRange(health.TimestampUtc, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task ConcurrentRequestsAppendSafeLogEntries()
    {
        using var host = Factory();
        using var client = host.Browser();
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => client.GetStringAsync("/health?private=secret")));
        var path = Path.Combine(directory, "logs", "app.log");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        string[] lines;
        do
        {
            if (File.Exists(path))
            {
                using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(input);
                lines = (await reader.ReadToEndAsync(timeout.Token))
                    .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            }
            else
            {
                lines = [];
            }
            if (lines.Length < 6)
                await Task.Delay(25, timeout.Token);
        } while (lines.Length < 6);
        Assert.Equal(6, lines.Length);
        Assert.All(lines, line => Assert.Matches(@"^\S+Z GET /health 200 \d+\.\d{2}ms$", line));
    }

    [Fact]
    public async Task ServerRejectsBlankAndOverlengthNoteFields()
    {
        using var host = Factory();
        using var client = host.Browser();
        await SignIn(client);
        using var response = await PostForm(client, "/Notes/Create", "/Notes/Create",
            new() { ["Title"] = "  ", ["Category"] = new string('x', 61), ["Content"] = "" });
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("The Title field is required.", html);
        Assert.Contains("maximum length of 60", html);
        Assert.Contains("The Content field is required.", html);
        Assert.Equal(4, (await client.GetFromJsonAsync<List<Note>>("/api/notes"))!.Count);
    }

    [Fact]
    public async Task StateChangingRequestsRequireAntiforgeryToken()
    {
        using var host = Factory();
        using var client = host.Browser();
        using var login = await client.PostAsync("/Account/Login", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, login.StatusCode);
        await SignIn(client);
        using var create = await client.PostAsync("/Notes/Create", new FormUrlEncodedContent(NoteFields()));
        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        using var logout = await client.PostAsync("/Account/Logout", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, logout.StatusCode);
    }

    private TestFactory Factory(bool show = true) => new(directory, show);

    private static async Task SignIn(HttpClient client, string username = "reader", string password = "NotebookDemo!26")
    {
        using var response = await PostForm(client, "/Account/Login", "/Account/Login",
            new() { ["UserName"] = username, ["Password"] = password });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    private static async Task<Note> CreateNote(HttpClient client)
    {
        using var response = await PostForm(client, "/Notes/Create", "/Notes/Create", NoteFields());
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return (await client.GetFromJsonAsync<List<Note>>("/api/notes"))!.Single(note => note.Title == "Integration notebook");
    }

    private static Dictionary<string, string> NoteFields(string title = "Integration notebook") =>
        new() { ["Title"] = title, ["Category"] = "Testing", ["Content"] = "Example content for search." };

    private static async Task<HttpResponseMessage> PostForm(HttpClient client, string form, string destination,
        Dictionary<string, string> values)
    {
        values["__RequestVerificationToken"] = Field(await client.GetStringAsync(form), "__RequestVerificationToken");
        using var body = new FormUrlEncodedContent(values);
        return await client.PostAsync(destination, body);
    }

    private static async Task<HttpResponseMessage> Upload(HttpClient client, string path,
        Dictionary<string, string> values, string filename, byte[] bytes)
    {
        using var content = new MultipartFormDataContent();
        values["__RequestVerificationToken"] = Field(await client.GetStringAsync(path), "__RequestVerificationToken");
        foreach (var (name, value) in values)
            content.Add(new StringContent(value), name);
        content.Add(new ByteArrayContent(bytes), "Image", filename);
        return await client.PostAsync(path, content);
    }

    private static string Field(string html, string name)
    {
        var input = Regex.Match(html, $@"<input\b[^>]*\bname=""{Regex.Escape(name)}""[^>]*>");
        Assert.True(input.Success, $"Missing form field {name}.");
        return WebUtility.HtmlDecode(Regex.Match(input.Value, @"\bvalue=""([^""]*)""").Groups[1].Value);
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private sealed record Health(string Status, string AppVersion, DateTimeOffset TimestampUtc);

    private sealed class TestFactory(string directory, bool show) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Storage:DatabasePath"] = Path.Combine(directory, "notes.db"),
                    ["Storage:UploadsPath"] = Path.Combine(directory, "uploads"),
                    ["Storage:LogPath"] = Path.Combine(directory, "logs", "app.log"),
                    ["Site:SiteName"] = "Test notebook",
                    ["Site:ShowDashboardStatistics"] = show.ToString()
                }));
        }

        public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }
}
