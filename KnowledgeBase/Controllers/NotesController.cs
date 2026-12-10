using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KnowledgeBase.Controllers;

[Authorize]
public sealed class NotesController(KnowledgeDb db, ImageStorage images, ILogger<NotesController> logger) : Controller
{
    public async Task<IActionResult> Index(string? query, string? category)
    {
        query = query?.Trim();
        var notes = db.Notes.AsNoTracking();
        var categories = await notes.Select(note => note.Category).Distinct().OrderBy(name => name).ToListAsync();
        if (!string.IsNullOrEmpty(query))
        {
            var term = query.ToUpperInvariant();
            notes = notes.Where(note => note.Title.ToUpper().Contains(term) || note.Content.ToUpper().Contains(term));
        }
        if (!string.IsNullOrEmpty(category))
            notes = notes.Where(note => note.Category == category);

        var results = await notes.OrderByDescending(note => note.UpdatedUtc).ThenBy(note => note.Id).ToListAsync();
        return View(new NoteList(results, categories, query, category));
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var note = await db.Notes.FindAsync(id);
        return note is null ? NotFound() : View(note);
    }

    [HttpGet]
    public IActionResult Create() => View("Form", new NoteInput());

    [HttpPost, RequestFormLimits(MultipartBodyLengthLimit = 25 * 1024 * 1024)]
    public Task<IActionResult> Create(NoteInput input) => SaveAsync(new Note(), input);

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var note = await db.Notes.FindAsync(id);
        if (note is null)
            return NotFound();

        ViewData["ImagePath"] = note.ImagePath;
        return View("Form", new NoteInput
        {
            Title = note.Title, Content = note.Content, Category = note.Category, Revision = note.UpdatedUtc.Ticks
        });
    }

    [HttpPost, RequestFormLimits(MultipartBodyLengthLimit = 25 * 1024 * 1024)]
    public async Task<IActionResult> Edit(int id, NoteInput input)
    {
        var note = await db.Notes.FindAsync(id);
        return note is null ? NotFound() : await SaveAsync(note, input);
    }

    [HttpGet]
    public async Task<IActionResult> Delete(int id)
    {
        var note = await db.Notes.FindAsync(id);
        return note is null ? NotFound() : View(note);
    }

    [HttpPost, ActionName("Delete")]
    public async Task<IActionResult> DeleteConfirmed(int id, long revision)
    {
        var note = await db.Notes.FindAsync(id);
        if (note is null)
            return NotFound();
        if (note.UpdatedUtc.Ticks != revision)
        {
            TempData["Error"] = "The note changed. Review it before confirming deletion.";
            return RedirectToAction(nameof(Delete), new { id });
        }

        db.Notes.Remove(note);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            TempData["Error"] = "The note changed while you were deleting it.";
            return RedirectToAction(nameof(Index));
        }
        DeleteImage(note.ImagePath);
        TempData["Success"] = "Note deleted.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SaveAsync(Note note, NoteInput input)
    {
        var creating = note.Id == 0;
        var previousImage = note.ImagePath;
        ViewData["ImagePath"] = previousImage;

        if (!creating && input.Revision != note.UpdatedUtc.Ticks)
            ModelState.AddModelError("", "This note changed. Reopen Edit to load the latest version.");
        if (!ModelState.IsValid)
            return View("Form", input);

        string? newImage = null;
        if (input.Image is not null)
        {
            try
            {
                newImage = await images.SaveAsync(input.Image, HttpContext.RequestAborted);
            }
            catch (InvalidDataException exception)
            {
                ModelState.AddModelError(nameof(input.Image), exception.Message);
                return View("Form", input);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogError(exception, "Could not store an image attachment.");
                ModelState.AddModelError(nameof(input.Image), "The image could not be saved. Try again.");
                return View("Form", input);
            }
        }

        note.Title = input.Title.Trim();
        note.Content = input.Content.Trim();
        note.Category = input.Category.Trim();
        note.ImagePath = newImage ?? (input.RemoveImage ? null : previousImage);
        var now = DateTime.UtcNow;
        note.UpdatedUtc = now > note.UpdatedUtc ? now : note.UpdatedUtc.AddTicks(1);
        if (creating)
        {
            note.CreatedUtc = now;
            db.Add(note);
        }

        var saved = false;
        try
        {
            await db.SaveChangesAsync();
            saved = true;
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError("", "This note changed. Reopen Edit to load the latest version.");
            return View("Form", input);
        }
        finally
        {
            if (!saved)
                DeleteImage(newImage);
        }

        if (previousImage != note.ImagePath)
            DeleteImage(previousImage);

        TempData["Success"] = creating ? "Note created." : "Note updated.";
        return RedirectToAction(nameof(Details), new { id = note.Id });
    }

    private void DeleteImage(string? imagePath)
    {
        try
        {
            images.Delete(imagePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not remove an unused attachment.");
        }
    }
}
