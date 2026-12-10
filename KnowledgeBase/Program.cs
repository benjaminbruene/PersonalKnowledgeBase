using KnowledgeBase;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
var dataPath = Path.Combine(builder.Environment.ContentRootPath, "App_Data");

builder.Services.AddDbContext<KnowledgeDb>((services, options) => options.UseSqlite(
    new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath(services.GetRequiredService<IConfiguration>()),
        Pooling = false
    }.ToString()));
builder.Services.AddOptions<SiteOptions>().BindConfiguration("Site");
builder.Services.AddScoped<IPasswordHasher<Account>, PasswordHasher<Account>>();
builder.Services.AddSingleton(services => new ImageStorage(UploadsPath(
    services.GetRequiredService<IConfiguration>(), services.GetRequiredService<IWebHostEnvironment>())));
builder.Services.AddSingleton(services => new RequestLog(services.GetRequiredService<IConfiguration>()["Storage:LogPath"] ??
    Path.Combine(services.GetRequiredService<IWebHostEnvironment>().ContentRootPath, "logs", "app.log")));
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/Denied";
        options.Cookie.Name = ".Fieldnotes.Session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    });
builder.Services.AddAuthorization();
builder.Services.AddRazorPages();
builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

var app = builder.Build();
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(DatabasePath(app.Configuration)))!);
await using (var scope = app.Services.CreateAsyncScope())
{
    await SeedData.InitializeAsync(scope.ServiceProvider);
}

app.UseMiddleware<RequestLoggingMiddleware>();
app.UseExceptionHandler(error => error.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await context.Response.WriteAsync("Something went wrong. Please try again.");
}));
var uploadsPath = UploadsPath(app.Configuration, app.Environment);
Directory.CreateDirectory(uploadsPath);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Path.GetFullPath(uploadsPath)),
    RequestPath = "/uploads",
    OnPrepareResponse = context => context.Context.Response.Headers.XContentTypeOptions = "nosniff"
});
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();
app.MapControllers();
app.MapControllerRoute("default", "{controller}/{action=Index}/{id?}");
app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy", appVersion = ApplicationInfo.Version, timestampUtc = DateTime.UtcNow
}));
await app.RunAsync();

string DatabasePath(IConfiguration configuration) =>
    configuration["Storage:DatabasePath"] ?? Path.Combine(dataPath, "notes.db");

static string UploadsPath(IConfiguration configuration, IWebHostEnvironment environment) =>
    configuration["Storage:UploadsPath"] ?? Path.Combine(environment.WebRootPath ??
        Path.Combine(environment.ContentRootPath, "wwwroot"), "uploads");

public partial class Program { }
