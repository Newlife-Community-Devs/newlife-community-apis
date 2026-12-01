using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Newlife.Api.Controllers;

[ApiController]
[Route("api/v1/dev/uploads")]
public sealed class DevUploadsController(IWebHostEnvironment environment) : ControllerBase
{
    private static readonly Regex KeyPattern = new(
        @"^media/\d{4}/\d{2}/[0-9a-f]{32}\.(jpg|png|webp)$",
        RegexOptions.Compiled);

    private const long MaxBytes = 10 * 1024 * 1024;

    [HttpPut("{**key}")]
    public async Task<IActionResult> Upload(string key, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment())
        {
            return NotFound();
        }

        if (!KeyPattern.IsMatch(key))
        {
            return BadRequest(new { error = "Invalid upload key." });
        }

        var root = Path.GetFullPath(Path.Combine(environment.WebRootPath, "uploads"));
        var target = Path.GetFullPath(Path.Combine(root, key));
        if (!target.StartsWith(root, StringComparison.Ordinal))
        {
            return BadRequest(new { error = "Invalid upload key." });
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        // Reject oversize bodies before touching the disk, and abort
        // mid-stream if a lying Content-Length lets one through, so a
        // single request cannot fill the disk before being checked.
        if (Request.ContentLength is > MaxBytes)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge, new { error = "File exceeds 10 MB." });
        }

        var total = 0L;
        var buffer = new byte[81920];
        await using (var stream = System.IO.File.Create(target))
        {
            int read;
            while ((read = await Request.Body.ReadAsync(buffer, cancellationToken)) > 0)
            {
                total += read;
                if (total > MaxBytes)
                {
                    await stream.DisposeAsync();
                    System.IO.File.Delete(target);
                    return StatusCode(StatusCodes.Status413PayloadTooLarge, new { error = "File exceeds 10 MB." });
                }
                await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        }

        return NoContent();
    }
}
