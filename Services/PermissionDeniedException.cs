namespace ProMapCargo.Api.Services;

/// <summary>
/// The signed-in user lacks the permission (e.g. a driver asking for the fleet). Answered with
/// 403, not 401: on 401 the phone refreshes its session and could sign the driver out.
/// </summary>
public sealed class PermissionDeniedException(string message = "Nemate pravo na ovu radnju.") : Exception(message);
