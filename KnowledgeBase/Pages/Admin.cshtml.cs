using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace KnowledgeBase.Pages;

[Authorize(Roles = "Administrator")]
public sealed class AdminModel(KnowledgeDb db) : PageModel
{
    public List<AccountSummary> Accounts { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Accounts = await db.Accounts.OrderBy(account => account.UserName)
            .Select(account => new AccountSummary(account.UserName, account.Role)).ToListAsync();
    }

    public sealed record AccountSummary(string UserName, string Role);
}
