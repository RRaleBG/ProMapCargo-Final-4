using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

/// <summary>Download of an uploaded receipt or document, only within the user's company.</summary>
[ApiController]
[Authorize(Policy = "AppOrMobile")]
[Route("api/files")]
public sealed class FilesController(IStoredFileService files) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var (file, path) = await files.FindAsync(id, ct);
        return PhysicalFile(path, file.ContentType, file.FileName);
    }

    // Shown in the page (receipt preview): no download name, streamed from disk.
    [HttpGet("{id:guid}/inline")]
    public async Task<IActionResult> Inline(Guid id, CancellationToken ct)
    {
        var (file, path) = await files.FindAsync(id, ct);
        return PhysicalFile(path, file.ContentType);
    }
}
