using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;

namespace ProMapCargo.Api.Services.Communication;

/// <summary>
/// Chat as the signed-in user sees it: a driver talks to dispatch about himself, dispatch talks
/// to any driver of the company. Storage and live delivery: DriverChatService.
/// </summary>
public interface IChatService
{
    Task<object> MyConversationAsync(CancellationToken ct);

    Task<ChatMessageDto> SendToDispatchAsync(string? text, CancellationToken ct);

    Task ReadMineAsync(CancellationToken ct);

    Task<object> UnreadAsync(CancellationToken ct);

    Task<IReadOnlyList<ChatThreadDto>> ThreadsAsync(CancellationToken ct);

    Task<IReadOnlyList<ChatMessageDto>> ConversationAsync(Guid driverId, CancellationToken ct);

    Task<ChatMessageDto> SendToDriverAsync(Guid driverId, string? text, CancellationToken ct);

    Task ReadDriverAsync(Guid driverId, CancellationToken ct);
}

public sealed class ChatService(ProMapCargoDbContext db, ICurrentUserContext current, DriverChatService chat) : IChatService
{
    public async Task<object> MyConversationAsync(CancellationToken ct)
    {
        var me = await OwnDriverAsync(ct);
        return new { me.DriverId, Messages = await chat.ConversationAsync(me.CompanyId, me.DriverId, 200, ct) };
    }

    public async Task<ChatMessageDto> SendToDispatchAsync(string? text, CancellationToken ct)
    {
        RequireText(text);
        var me = await OwnDriverAsync(ct);
        return await chat.SendAsync(me.CompanyId, me.DriverId, fromDriver: true, text!, me.TripId, ct);
    }

    public async Task ReadMineAsync(CancellationToken ct)
    {
        var me = await OwnDriverAsync(ct);
        await chat.MarkReadAsync(me.CompanyId, me.DriverId, readerIsDriver: true, ct);
    }

    // Badge on "Poruke" (web menu, phone tab): dispatch counts every driver, a driver his own thread.
    public async Task<object> UnreadAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid c)
        {
            return new { count = 0, dispatch = false };
        }

        if (IsDispatch())
        {
            return new { count = await chat.UnreadCountAsync(c, driverId: null, ct), dispatch = true };
        }

        var driverId = await OwnDriverIdAsync(c, ct);
        return new { count = driverId is null ? 0 : await chat.UnreadCountAsync(c, driverId, ct), dispatch = false };
    }

    public async Task<IReadOnlyList<ChatThreadDto>> ThreadsAsync(CancellationToken ct) =>
        await chat.ThreadsAsync(RequireDispatch(), ct);

    public async Task<IReadOnlyList<ChatMessageDto>> ConversationAsync(Guid driverId, CancellationToken ct)
    {
        var c = RequireDispatch();
        if (!await db.Drivers.AnyAsync(x => x.CompanyId == c && x.Id == driverId, ct))
        {
            throw new NotFoundException("NotFound", "Vozač nije pronađen.");
        }

        return await chat.ConversationAsync(c, driverId, 200, ct);
    }

    public async Task<ChatMessageDto> SendToDriverAsync(Guid driverId, string? text, CancellationToken ct)
    {
        var c = RequireDispatch();
        RequireText(text);
        var driver = await db.Drivers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == driverId, ct)
                     ?? throw new NotFoundException("NotFound", "Vozač nije pronađen.");
        return await chat.SendAsync(c, driverId, fromDriver: false, text!, driver.CurrentTripId, ct);
    }

    public Task ReadDriverAsync(Guid driverId, CancellationToken ct) =>
        chat.MarkReadAsync(RequireDispatch(), driverId, readerIsDriver: false, ct);

    private bool IsDispatch() => IsDispatchUser(current);

    /// <summary>Who talks to drivers for the company; NavigationHub puts the same users in the chat group.</summary>
    public static bool IsDispatchUser(ICurrentUserContext user)
        => user.IsAdministrator || user.IsInRole("Dispatcher") || user.IsInRole("Moderator") || user.HasPermission("dispatch.manage");

    private Guid RequireDispatch() =>
        IsDispatch() && current.CompanyId is Guid c ? c : throw new PermissionDeniedException();

    private static void RequireText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ValidationException("Poruka je prazna.");
        }
    }

    private sealed record OwnDriver(Guid CompanyId, Guid DriverId, Guid? TripId);

    private async Task<OwnDriver> OwnDriverAsync(CancellationToken ct)
    {
        if (current.CompanyId is Guid c && current.UserId is Guid userId &&
            await db.Drivers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.UserId == userId, ct) is { } driver)
        {
            return new OwnDriver(c, driver.Id, driver.CurrentTripId);
        }

        throw new NotFoundException("NoDriver", "Nalog nije povezan sa vozačem.");
    }

    private Task<Guid?> OwnDriverIdAsync(Guid companyId, CancellationToken ct) =>
        db.Drivers.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.UserId == current.UserId)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(ct);
}
