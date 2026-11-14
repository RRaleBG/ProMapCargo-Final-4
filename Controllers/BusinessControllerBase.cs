using Microsoft.AspNetCore.Mvc;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// Shared error shape of the fleet API (api/business): 401 without a company, 400 invalid
/// input, 404 not found, 409 duplicate or not allowed in the current state.
/// </summary>
public abstract class BusinessControllerBase : ControllerBase
{
    protected async Task<ActionResult> Run(Func<Task<ActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { code = "ValidationError", message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { code = "NotFound", message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { code = "Conflict", message = ex.Message });
        }
    }
}