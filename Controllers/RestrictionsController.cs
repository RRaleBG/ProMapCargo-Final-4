using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;
using Microsoft.AspNetCore.Authorization;
namespace ProMapCargo.Api.Controllers;
[AllowAnonymous]
[ApiController]
[Route("api/restrictions")]
public sealed class RestrictionsController(IRestrictionRepository repository) : ControllerBase
{
    [HttpGet]
    public IActionResult GetAll() => Ok(repository.GetAll());
}
