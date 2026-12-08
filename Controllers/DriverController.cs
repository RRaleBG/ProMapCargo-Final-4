using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

/// <summary>The signed-in driver (app and /driver); the work is in IDriverAppService.</summary>
[ApiController]
[Authorize(Roles = "Administrator,Driver")]
[Route("api/driver")]
public sealed class DriverController(IDriverAppService driverApp, DriverPortalQueries portalQueries, Services.DriverApp.VehicleCheckService vehicleChecks) : ControllerBase
{
    // ---- /driver portal: active trip, stops and the driver's actions ----

    [HttpGet("portal")]
    public async Task<ActionResult<object>> Portal(CancellationToken ct)
    {
        var portal = await portalQueries.PortalAsync(ct);
        if (portal is null) return Unauthorized();
        return portal.Data is null
            ? NotFound(new { code = "NoDriver", message = "Nalog nije povezan sa vozačem." })
            : Ok(portal.Data);
    }

    [HttpPost("stops/{stopId:guid}/arrive")]
    public async Task<IActionResult> Arrive(Guid stopId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] StopActionRequest? request, CancellationToken ct) =>
        Ok(await driverApp.UpdateStopAsync(stopId, arrive: true, request?.At, ct));

    [HttpPost("stops/{stopId:guid}/complete")]
    public async Task<IActionResult> Complete(Guid stopId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] StopActionRequest? request, CancellationToken ct) =>
        Ok(await driverApp.UpdateStopAsync(stopId, arrive: false, request?.At, ct));

    // Up to 8 photos and a signature, each at most FileStorageService.MaxBytes.
    [HttpPost("stops/{stopId:guid}/proof")]
    [RequestSizeLimit(9 * FileStorageService.MaxBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 9 * FileStorageService.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> Proof(Guid stopId, [FromForm] DeliveryProofForm form, CancellationToken ct) =>
        Ok(await driverApp.SaveDeliveryProofAsync(stopId, form, ct));

    // Pre-trip check of the vehicle (M2): items as JSON, a note, the odometer, up to 8 photos.
    [HttpPost("vehicle-check")]
    [RequestSizeLimit(9 * FileStorageService.MaxBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 9 * FileStorageService.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> VehicleCheck([FromForm] Services.DriverApp.VehicleCheckForm form, CancellationToken ct) =>
        Ok(await vehicleChecks.SaveAsync(form, ct));

    [HttpGet("vehicle-check/last")]
    public async Task<IActionResult> LastVehicleCheck(CancellationToken ct) => Ok(await vehicleChecks.LastAsync(ct));

    [HttpPost("pause")]
    public async Task<IActionResult> Pause(CancellationToken ct) => Ok(await driverApp.TogglePauseAsync(ct));

    [HttpPost("incident")]
    public async Task<IActionResult> Incident([FromBody] IncidentRequest request, CancellationToken ct) =>
        Ok(new { Id = await driverApp.ReportIncidentAsync(request, ct) });

    // ---- Mobile app: messages and profile of the signed-in driver ----

    [HttpGet("messages")]
    public async Task<ActionResult<object>> Messages(CancellationToken ct) => Ok(await driverApp.MessagesAsync(ct));

    [HttpGet("profile")]
    public async Task<ActionResult<object>> Profile(CancellationToken ct) => Ok(await driverApp.ProfileAsync(ct));

    [HttpGet("history")]
    public async Task<ActionResult<DriverTripHistory>> History(CancellationToken ct) => Ok(await driverApp.HistoryAsync(ct));

    [HttpGet("dashboard")]
    public async Task<ActionResult<object>> Dashboard(CancellationToken ct) => Ok(await driverApp.DashboardAsync(ct));

    [HttpPost("routes/{dispatchId}/accept")]
    public async Task<IActionResult> Accept(Guid dispatchId, CancellationToken ct)
    {
        await driverApp.AcceptRouteAsync(dispatchId, ct);
        return Ok(new { status = "accepted" });
    }

    [HttpPost("routes/{dispatchId}/reject")]
    public async Task<IActionResult> Reject(Guid dispatchId, [FromBody] RejectRequest req, CancellationToken ct)
    {
        await driverApp.RejectRouteAsync(dispatchId, req.Reason, ct);
        return Ok(new { status = "rejected", reason = req.Reason });
    }

    [HttpPost("trips/{tripId}/start")]
    public async Task<IActionResult> Start(Guid tripId, CancellationToken ct) => Ok(await driverApp.StartTripAsync(tripId, ct));
}
