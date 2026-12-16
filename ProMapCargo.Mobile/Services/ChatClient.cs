using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR.Client;

namespace ProMapCargo.Mobile.Services;

/// <summary>A chat message with dispatch (server ChatMessageDto).</summary>
public sealed record ChatMessage(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("driverId")] Guid DriverId,
    [property: JsonPropertyName("fromDriver")] bool FromDriver,
    [property: JsonPropertyName("senderName")] string? SenderName,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("readAt")] DateTimeOffset? ReadAt);

public sealed record ChatConversation(
    [property: JsonPropertyName("driverId")] Guid DriverId,
    [property: JsonPropertyName("messages")] IReadOnlyList<ChatMessage> Messages);

/// <summary>A driver in dispatch's chat list (server ChatThreadDto).</summary>
public sealed record ChatThread(
    [property: JsonPropertyName("driverId")] Guid DriverId,
    [property: JsonPropertyName("driverName")] string DriverName,
    [property: JsonPropertyName("lastText")] string? LastText,
    [property: JsonPropertyName("lastAt")] DateTimeOffset? LastAt,
    [property: JsonPropertyName("lastFromDriver")] bool LastFromDriver,
    [property: JsonPropertyName("unread")] int Unread);

public sealed record ChatUnread(
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("dispatch")] bool Dispatch);

/// <summary>A photo, video or document of a private message (server DirectAttachmentDto).</summary>
/// <param name="Kind">"image", "video", "pdf" or "file"; null from an older server (then from the content type).</param>
public sealed record DirectAttachment(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("contentType")] string ContentType,
    [property: JsonPropertyName("sizeBytes")] long SizeBytes,
    [property: JsonPropertyName("isImage")] bool IsImage,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("kind")] string? Kind = null)
{
    public string KindOrType => Kind is { Length: > 0 } kind ? kind : ProMapCargo.OfflineRouting.MessageContent.Kind(ContentType);
}

/// <summary>A private message between two accounts (server DirectMessageDto); Text is empty for a file alone.</summary>
public sealed record DirectMessage(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("senderUserId")] Guid SenderUserId,
    [property: JsonPropertyName("recipientUserId")] Guid RecipientUserId,
    [property: JsonPropertyName("senderName")] string? SenderName,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("readAt")] DateTimeOffset? ReadAt,
    [property: JsonPropertyName("attachment")] DirectAttachment? Attachment = null)
{
    /// <summary>One line for a notification or the list: the text, else what was sent.</summary>
    public string Preview => !string.IsNullOrWhiteSpace(Text)
        ? Text
        : Attachment is null ? string.Empty : Attachment.KindOrType switch
        {
            "image" => "Fotografija",
            "video" => "Video",
            "pdf" => $"PDF: {Attachment.Name}",
            _ => $"Fajl: {Attachment.Name}",
        };
}

/// <summary>The other side read my messages (server DirectMessagesReadDto).</summary>
public sealed record DirectMessagesRead(
    [property: JsonPropertyName("readerUserId")] Guid ReaderUserId,
    [property: JsonPropertyName("readAt")] DateTimeOffset ReadAt);

/// <summary>Someone to write to, with the last message (server MessageContact).</summary>
public sealed record MessageContact(
    [property: JsonPropertyName("userId")] Guid UserId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("lastText")] string? LastText,
    [property: JsonPropertyName("lastAt")] DateTimeOffset? LastAt,
    [property: JsonPropertyName("lastFromMe")] bool LastFromMe,
    [property: JsonPropertyName("unread")] int Unread,
    [property: JsonPropertyName("photoUrl")] string? PhotoUrl = null);

/// <summary>
/// Live messages over SignalR (NavigationHub). Private messages come to the account's own
/// group on every connection; the older dispatch chat to the driver's group (driver) or the
/// company's chat group (dispatch). A message raises an event and, unless its conversation is
/// open on the screen, a phone notification. Reconnects by itself after a dead zone.
/// </summary>
public sealed class ChatClient
{
    private readonly MobileServerEndpointService endpoints;
    private readonly MobileSessionService session;
    private readonly ApiClient apiClient;

    public ChatClient(MobileServerEndpointService endpoints, MobileSessionService session, ApiClient apiClient)
    {
        this.endpoints = endpoints;
        this.session = session;
        this.apiClient = apiClient;
        ChatClientAccessor.Current = this;
    }

    private readonly SemaphoreSlim gate = new(1, 1);
    private HubConnection? connection;
    private readonly object retrySync = new();
    private CancellationTokenSource? retryCancellation;
    private Guid? driverId;
    // Administrator / dispatcher: the company group (messages of every driver).
    private bool dispatchMode;

    public event EventHandler<ChatMessage>? MessageReceived;

    public event EventHandler<DirectMessage>? DirectMessageReceived;

    public event EventHandler<DirectMessagesRead>? DirectMessagesRead;

    /// <summary>True while the Poruke screen is showing.</summary>
    public bool IsChatVisible { get; set; }

    /// <summary>The private conversation open on the screen (its messages need no notification).</summary>
    public Guid? OpenConversationUserId { get; set; }

    /// <summary>The older dispatch conversation is open on the screen (read-only history).</summary>
    public bool IsDispatchHistoryOpen { get; set; }

    public int UnreadCount { get; private set; }

    public event EventHandler? UnreadChanged;

    /// <summary>Connects for this driver (from the trip portal); does nothing when already connected.</summary>
    public async Task StartAsync(Guid forDriverId)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (connection is not null && !dispatchMode && driverId == forDriverId)
            {
                return;
            }

            await StopCoreAsync().ConfigureAwait(false);
            driverId = forDriverId;
            dispatchMode = false;
            CreateConnection();
            await TryConnectAsync().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Any account (also without a driver profile or dispatch rights): only the private
    /// messages, which every connection receives. Keeps a connection that is already there.
    /// </summary>
    public async Task StartPlainAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (connection is not null)
            {
                return;
            }

            driverId = null;
            dispatchMode = false;
            CreateConnection();
            await TryConnectAsync().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Administrator / dispatcher: messages of all drivers of the company, live.</summary>
    public async Task StartDispatchAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (connection is not null && dispatchMode)
            {
                return;
            }

            await StopCoreAsync().ConfigureAwait(false);
            dispatchMode = true;
            CreateConnection();
            await TryConnectAsync().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private void CreateConnection()
    {
        var hub = new HubConnectionBuilder()
            .WithUrl(endpoints.CreateUri("hubs/navigation-telemetry"), options =>
                options.AccessTokenProvider = () => session.GetAccessTokenAsync(CancellationToken.None))
            .WithAutomaticReconnect([TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)])
            .Build();

        hub.On<ChatMessage>("chatMessage", OnMessage);
        hub.On<DirectMessage>("userMessage", OnDirectMessage);
        hub.On<DirectMessagesRead>("userMessagesRead", read => DirectMessagesRead?.Invoke(this, read));
        hub.Reconnected += async _ => await JoinAsync().ConfigureAwait(false);
        hub.Closed += _ =>
        {
            // Gave up reconnecting (long dead zone): try again in a minute. A connection
            // that was replaced or stopped (sign-out, other driver) is not revived.
            if (ReferenceEquals(hub, connection))
            {
                ScheduleRetry(hub, TimeSpan.FromMinutes(1));
            }

            return Task.CompletedTask;
        };
        connection = hub;
    }

    // One retry per active connection. A replaced/stopped connection cancels its own
    // timer so it cannot suppress retries for the next signed-in account or driver.
    private void ScheduleRetry(HubConnection forConnection, TimeSpan delay)
    {
        CancellationTokenSource retry;
        lock (retrySync)
        {
            if (!ReferenceEquals(forConnection, connection) || retryCancellation is not null)
            {
                return;
            }

            retry = new CancellationTokenSource();
            retryCancellation = retry;
        }

        _ = RetryAfterDelayAsync(forConnection, delay, retry);
    }

    private async Task RetryAfterDelayAsync(
        HubConnection forConnection,
        TimeSpan delay,
        CancellationTokenSource retry)
    {
        try
        {
            await Task.Delay(delay, retry.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            lock (retrySync)
            {
                if (ReferenceEquals(retryCancellation, retry))
                {
                    retryCancellation = null;
                }
            }

            retry.Dispose();
        }

        if (ReferenceEquals(forConnection, connection))
        {
            await TryConnectAsync().ConfigureAwait(false);
        }
    }

    public async Task StopAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
            // Signed out: the next account must not inherit the badge.
            SetUnread(0);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<IReadOnlyList<ChatMessage>> LoadAsync(CancellationToken cancellationToken)
        => (await apiClient.GetChatAsync(cancellationToken).ConfigureAwait(false))?.Messages ?? [];

    public Task<ChatMessage?> SendAsync(string text, CancellationToken cancellationToken)
        => apiClient.SendChatAsync(text, cancellationToken);

    /// <summary>
    /// Unread messages as the server has them (also those that came while the app was closed):
    /// private ones plus the older dispatch chat; shown on the Poruke tab.
    /// </summary>
    public async Task RefreshUnreadAsync(CancellationToken cancellationToken)
    {
        if (!session.IsSignedIn)
        {
            return;
        }

        int direct;
        try
        {
            direct = await apiClient.GetUnreadDirectCountAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // No signal: keep the last count.
            return;
        }

        var dispatchChat = 0;
        try
        {
            dispatchChat = await apiClient.GetUnreadChatCountAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // No driver profile and no dispatch rights: only private messages.
        }

        SetUnread(direct + dispatchChat);
    }

    private void SetUnread(int count)
    {
        if (UnreadCount == count)
        {
            return;
        }

        UnreadCount = count;
        UnreadChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The driver read the older dispatch conversation (dispatch sees "pročitano").</summary>
    public async Task MarkReadAsync()
    {
        try
        {
            await apiClient.MarkChatReadAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Marked next time.
        }

        await RefreshUnreadAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Read a private conversation (the other side sees "pročitano").</summary>
    public async Task MarkDirectReadAsync(Guid otherUserId)
    {
        try
        {
            await apiClient.MarkDirectReadAsync(otherUserId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Marked next time the conversation opens.
        }

        await RefreshUnreadAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private void OnDirectMessage(DirectMessage message)
    {
        DirectMessageReceived?.Invoke(this, message);
        // My own message (sent from this or another device of the account): nothing to tell.
        if (message.SenderUserId == session.CurrentSession?.User.Id)
        {
            return;
        }

        if (IsChatVisible && AppLifecycle.InForeground && OpenConversationUserId == message.SenderUserId)
        {
            return;
        }

        UnreadCount++;
        UnreadChanged?.Invoke(this, EventArgs.Empty);
        LocalNotifications.Show(
            message.Id.GetHashCode() & 0x7FFF,
            message.SenderName is { Length: > 0 } name ? $"Poruka · {name}" : "Nova poruka",
            message.Text,
            "promap-messages");
    }

    private void OnMessage(ChatMessage message)
    {
        MessageReceived?.Invoke(this, message);
        // Only the other side's messages count: dispatch's for a driver, drivers' for dispatch.
        // The Poruke screen left open in the background is not "seen": count and notify.
        var fromOtherSide = dispatchMode ? message.FromDriver : !message.FromDriver;
        if (!fromOtherSide || (IsChatVisible && IsDispatchHistoryOpen && AppLifecycle.InForeground))
        {
            return;
        }

        UnreadCount++;
        UnreadChanged?.Invoke(this, EventArgs.Empty);
        LocalNotifications.Show(
            message.Id.GetHashCode() & 0x7FFF,
            dispatchMode
                ? $"Vozač · {(message.SenderName is { Length: > 0 } driver ? driver : "poruka")}"
                : message.SenderName is { Length: > 0 } name ? $"Dispečer · {name}" : "Poruka od dispečera",
            message.Text,
            "promap-messages");
    }

    private async Task TryConnectAsync()
    {
        var hub = connection;
        if (hub is null || hub.State != HubConnectionState.Disconnected || !session.IsSignedIn)
        {
            return;
        }

        try
        {
            await hub.StartAsync().ConfigureAwait(false);
            await JoinAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // No signal: SignalR does not retry a first start, so retry here.
            ScheduleRetry(hub, TimeSpan.FromSeconds(30));
        }
    }

    private async Task JoinAsync()
    {
        if (connection is not { State: HubConnectionState.Connected })
        {
            return;
        }

        if (dispatchMode)
        {
            await connection.InvokeAsync("JoinCompany").ConfigureAwait(false);
        }
        else if (driverId is { } id)
        {
            await connection.InvokeAsync("JoinDriver", id).ConfigureAwait(false);
        }
    }

    private async Task StopCoreAsync()
    {
        lock (retrySync)
        {
            retryCancellation?.Cancel();
            retryCancellation = null;
        }

        if (connection is not null)
        {
            var old = connection;
            connection = null;
            driverId = null;
            try
            {
                await old.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }
    }
}

/// <summary>The app's chat connection for code without DI access (sign-out).</summary>
public static class ChatClientAccessor
{
    public static ChatClient? Current { get; set; }
}
