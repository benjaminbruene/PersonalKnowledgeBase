# Fieldnotes

Fieldnotes is a local, shared knowledge base for organizing technical notes. Sign in to browse recent work, search and filter the notebook, and maintain notes with optional image attachments.

## Features

| Rubric area | Implementation |
| --- | --- |
| Authentication | Cookie sign-in and sign-out, ASP.NET Core password hashing, administrator role enforcement, and anti-forgery validation on form submissions |
| Data management | SQLite-backed notes with create, view, edit, delete confirmation, title/content search, and category filtering |
| Architecture | Razor Pages dashboard and administration, MVC notes and account workflows, and a read-only JSON API |
| Uploads | JPG, JPEG, and PNG attachments with server-side signature and size checks, generated filenames, replacement, and removal |
| Configuration | Strongly typed site name and dashboard statistics flag |
| Operations | Public health endpoint and concurrent request logging |
| Usability | Responsive local CSS, labeled forms, keyboard focus, validation feedback, and confirmation before deletion |

## Requirements and launch

The solution targets .NET 10 and uses ASP.NET Core, EF Core SQLite, Razor, and xUnit. It runs on Windows ARM64 with the .NET SDK 10.0.201 and PowerShell 5.1. Git is optional for running the application. NuGet access is needed on first restore unless all packages are already cached.

From the repository root:

```powershell
dotnet --version
dotnet restore
dotnet build --no-restore
dotnet run --project .\KnowledgeBase\KnowledgeBase.csproj --no-build -- --urls http://localhost:5090
```

Open [http://localhost:5090](http://localhost:5090). Press Ctrl+C in the terminal to stop the application.

| Role | Username | Password |
| --- | --- | --- |
| Regular user | `reader` | `NotebookDemo!26` |
| Administrator | `admin` | `AdminNotebook!26` |

Both accounts can manage the shared notes. Only the administrator can open the Admin page, which lists configured accounts and roles. Use these published demonstration credentials on a local instance.

## Database

The first launch creates `KnowledgeBase/App_Data/notes.db` and seeds four fictional technical notes and the two accounts. Password hashes are stored in the database. Later launches reuse the existing data, even if all notes have been deleted. No migrations or external database setup are required. Use the same project directory across runs to retain the database and attachments.

## Configuration

Edit the `Site` section in `KnowledgeBase/appsettings.json`:

```json
{
  "Site": {
    "SiteName": "Fieldnotes",
    "ShowDashboardStatistics": true
  }
}
```

Change `SiteName` and refresh to see the new brand and page title. Set `ShowDashboardStatistics` to `false`, restart, and sign in. The total notes, categories, and attachments cards are hidden. The recent notes and category list stay available. Restore `true` and restart to show the cards.

## API examples

With an active browser session, open [the notes collection](http://localhost:5090/api/notes) or [seeded note 1](http://localhost:5090/api/notes/1). The browser forwards the authentication cookie.

| Request | Success | Other responses |
| --- | --- | --- |
| `GET /api/notes` | `200 OK` with a JSON array | `401 Unauthorized` without a session |
| `GET /api/notes/1` | `200 OK` with one JSON record | `401 Unauthorized` without a session, `404 Not Found` for a missing ID |

The records include `id`, `title`, `content`, `category`, `imagePath`, `createdUtc`, and `updatedUtc`.

## Health and request logs

```powershell
Invoke-RestMethod -Uri http://localhost:5090/health
Get-Content .\KnowledgeBase\logs\app.log -Tail 10
```

Example JSON:

```json
{"status":"healthy","appVersion":"1.0.0","timestampUtc":"2026-12-09T19:26:31.532Z"}
```

The health endpoint reports application liveness. Each request log line contains UTC time, HTTP method, URL path, status code, and elapsed milliseconds. Logs omit query strings, payloads, cookies, credentials, and note contents.

```text
2026-12-09T19:26:31.5320000Z GET /health 200 4.16ms
2026-12-09T19:27:02.4300000Z POST /Account/Login 302 65.08ms
```

## Attachments

Each note supports one `.jpg`, `.jpeg`, or `.png` image strictly below 2,097,152 bytes. The server matches the extension to the image signature and stores the file under a generated name in `KnowledgeBase/wwwroot/uploads`. On the edit form, select a new file to replace the attachment or select **Remove current image** to remove it.

**Attachments stored under `wwwroot` are publicly accessible to anyone who knows their URL. Do not attach sensitive information.**

## Testing

```powershell
dotnet restore
dotnet build --no-restore
dotnet test --no-build
```

Integration tests use isolated temporary SQLite, upload, and log directories. They exercise login and logout, role and route protection, note workflows and persistence across host restarts, API responses, image handling, configuration, health, request logs, and form validation.

For a manual persistence check, create a note, stop the server with Ctrl+C, run the same launch command, sign in, and open the saved note.

## Known limitations

- Both demo accounts share one notebook. There is no self-registration, password recovery, or per-user note ownership.
- Authentication and anti-forgery keys are held in memory. Sign in again after restarting the server.
- Upload validation checks signatures, extensions, and size. The app does not decode or scan images.
- Search case folding follows SQLite's built-in behavior, which is case-insensitive for ASCII text. Note content is plain text.
- The app is intended for a single local instance. Request logs are plain text and have no automatic rotation.

## Screenshots

## Screenshots

### Employee Login
![Login](screenshots/Output1.png)

### Dashboard
![Dashboard](screenshots/Output2.png)

### Notes
![Notes](screenshots/Output3.png)

### Note Form
![Note Form](screenshots/Output4.png)

### Image Attachment
![Attachment](screenshots/Output5.png)

### Administrator Area
![Admin](screenshots/Output6.png)

### API Response
![API](screenshots/Output7.png)

### Health Check and Request Logs
![Operations](screenshots/Output8.png)

### Dashboard with Statistics Disabled
![Feature Flag](screenshots/Output9.png)
