using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KnowledgeBase.Controllers;

[ApiController]
[Authorize]
[Route("api/notes")]
public sealed class NotesApiController(KnowledgeDb db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<Note>>> List() =>
        await db.Notes.AsNoTracking().OrderByDescending(note => note.UpdatedUtc).ThenBy(note => note.Id).ToListAsync();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<Note>> Get(int id)
    {
        var note = await db.Notes.AsNoTracking().SingleOrDefaultAsync(note => note.Id == id);
        return note is null ? NotFound() : note;
    }
}
