using System.Diagnostics;
using System.Globalization;

namespace KnowledgeBase;

public sealed class RequestLog(string path)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task AppendAsync(string entry)
    {
        await gate.WaitAsync();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            await File.AppendAllTextAsync(path, entry + Environment.NewLine);
        }
        finally
        {
            gate.Release();
        }
    }
}

public sealed class RequestLoggingMiddleware(RequestDelegate next, RequestLog log,
    ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var utc = DateTime.UtcNow;
        var start = Stopwatch.GetTimestamp();
        try
        {
            await next(context);
        }
        finally
        {
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var path = context.Request.Path.ToUriComponent();
            var status = context.Response.StatusCode;
            try
            {
                await log.AppendAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{utc:O} {context.Request.Method} {path} {status} {elapsed:F2}ms"));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogError(exception, "Could not write request log.");
            }
        }
    }
}

public sealed class ImageStorage(string directory)
{
    public const int SizeLimit = 2 * 1024 * 1024;
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly byte[] JpegSignature = [255, 216, 255];

    public async Task<string> SaveAsync(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length <= 0 || file.Length >= SizeLimit)
            throw new InvalidDataException("Choose an image smaller than 2 MB.");

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        var signature = extension switch
        {
            ".png" => PngSignature,
            ".jpg" or ".jpeg" => JpegSignature,
            _ => throw new InvalidDataException("Choose a JPG, JPEG, or PNG image.")
        };

        await using var input = file.OpenReadStream();
        using var content = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (content.Length + read >= SizeLimit)
                throw new InvalidDataException("Choose an image smaller than 2 MB.");
            content.Write(buffer, 0, read);
        }

        if (!content.GetBuffer().AsSpan(0, (int)content.Length).StartsWith(signature))
            throw new InvalidDataException("The file signature does not match the image extension.");

        Directory.CreateDirectory(directory);
        var name = Guid.NewGuid().ToString("N") + extension;
        var path = Path.Combine(directory, name);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            content.Position = 0;
            await content.CopyToAsync(output, cancellationToken);
            await output.FlushAsync(cancellationToken);
        }
        catch
        {
            await output.DisposeAsync();
            Delete("/uploads/" + name);
            throw;
        }
        return "/uploads/" + name;
    }

    public void Delete(string? url)
    {
        if (url is null || !url.StartsWith("/uploads/", StringComparison.Ordinal))
            return;

        var name = url["/uploads/".Length..];
        if (name == Path.GetFileName(name) &&
            Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "N", out _) &&
            Path.GetExtension(name) is ".png" or ".jpg" or ".jpeg")
        {
            File.Delete(Path.Combine(directory, name));
        }
    }
}
