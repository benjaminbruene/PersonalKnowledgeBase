using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KnowledgeBase.Pages;

[Authorize]
public sealed class DashboardModel(KnowledgeDb db, IOptionsSnapshot<SiteOptions> settings) : PageModel
{
    public bool ShowStatistics => settings.Value.ShowDashboardStatistics;
    public int NoteCount { get; private set; }
    public int AttachmentCount { get; private set; }
    public List<CategoryCount> Categories { get; private set; } = [];
    public List<Note> RecentNotes { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Categories = await db.Notes.GroupBy(note => note.Category)
            .OrderBy(group => group.Key)
            .Select(group => new CategoryCount(group.Key, group.Count()))
            .ToListAsync();
        if (ShowStatistics)
        {
            NoteCount = Categories.Sum(category => category.Count);
            AttachmentCount = await db.Notes.CountAsync(note => note.ImagePath != null);
        }
        RecentNotes = await db.Notes.AsNoTracking().OrderByDescending(note => note.UpdatedUtc)
            .ThenBy(note => note.Id).Take(5).ToListAsync();
    }

    public sealed record CategoryCount(string Name, int Count);
}
