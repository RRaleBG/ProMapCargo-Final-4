using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Controllers;

/// <summary>Trips: list, details (a driver sees only his own), active route, dispatch to the driver.</summary>
[ApiController]
[Route("api/business")]
public sealed class TripsController(ITripService trips) : BusinessControllerBase
{
    [HttpGet("trips")]
    public async Task<ActionResult<List<Trip>>> Trips(CancellationToken ct)
    {
        try
        {
            return Ok(await trips.TripsAsync(ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok(new List<Trip>()); // Return empty list instead of no content
        }
    }

    [HttpGet("trips/{tripId:guid}/details")]
    public async Task<ActionResult<TripDetails>> TripDetails(Guid tripId, CancellationToken ct)
    {
        try
        {
            return await trips.TripDetailsAsync(tripId, ct) is { } details ? Ok(details) : NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpGet("trips/{tripId}/route")]
    public async Task<ActionResult<TripRoute>> ActiveRoute(Guid tripId, CancellationToken ct)
    {
        try
        {
            return Ok(await trips.ActiveRouteAsync(tripId, ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok((TripRoute?)null); // Return null object instead of no content
        }
    }

    [HttpPost("trips/{tripId}/route/dispatch")]
    public async Task<ActionResult<RouteDispatch>> Dispatch(Guid tripId, [FromBody] DispatchRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await trips.DispatchAsync(tripId, request.RouteId, ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok((RouteDispatch?)null); // Return null object instead of no content
        }
    }
}

public sealed record DispatchRequest(Guid RouteId);
