using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ProMapCargo.Mobile.Models;

namespace ProMapCargo.Mobile.Services;

public sealed class ApiClient(HttpClient httpClient, MobileServerEndpointService serverEndpointService)
{
    private const int MaxAttempts = 2;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(12);

    // The server may need a long time for the first route through an area whose graph
    // tiles are not cached yet; retrying would only start the same search twice.
    private static readonly TimeSpan RouteRequestTimeout = TimeSpan.FromSeconds(150);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>An expense with a camera photo of the receipt over a weak signal.</summary>
    public static readonly TimeSpan UploadTimeout = TimeSpan.FromMinutes(3);

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<DashboardSummary?> GetDashboardAsync(CancellationToken cancellationToken)
        => await GetAsync<DashboardSummary>("api/business/dashboard", cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Number of items a list endpoint returns. /api/business/* sends the stored entities
    /// (enums as numbers), which the typed list models do not read; a count needs no model.
    /// </summary>
    public async Task<int> CountAsync(string uri, CancellationToken cancellationToken)
        => (await GetAsync<List<JsonElement>>(uri, cancellationToken).ConfigureAwait(false))?.Count ?? 0;

    public async Task<IReadOnlyList<VehicleItem>> GetVehiclesAsync(CancellationToken cancellationToken)
        => await GetAsync<List<VehicleItem>>("api/business/vehicles", cancellationToken).ConfigureAwait(false)
           ?? [];

    public async Task<IReadOnlyList<DriverItem>> GetDriversAsync(CancellationToken cancellationToken)
        => await GetAsync<List<DriverItem>>("api/business/drivers", cancellationToken).ConfigureAwait(false)
           ?? [];

    public async Task<IReadOnlyList<TransportOrderItem>> GetOrdersAsync(CancellationToken cancellationToken)
        => await GetAsync<List<TransportOrderItem>>("api/business/orders", cancellationToken).ConfigureAwait(false)
           ?? [];

    public async Task<IReadOnlyList<TripItem>> GetTripsAsync(CancellationToken cancellationToken)
        => await GetAsync<List<TripItem>>("api/business/trips", cancellationToken).ConfigureAwait(false)
           ?? [];

    public async Task<RouteResponse?> GetRouteAsync(RouteRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return await PostAsync<RouteRequest, RouteResponse>(
            "api/routing/route",
            request,
            cancellationToken,
            requireBody: false,
            timeout: RouteRequestTimeout,
            maxAttempts: 1).ConfigureAwait(false);
    }

    /// <summary>
    /// Quick check whether the server answers at all. Without signal a connection
    /// attempt can hang until the (long) route timeout; this gives up after a few seconds.
    /// </summary>
    public async Task<bool> IsServerReachableAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            using var response = await httpClient.GetAsync(serverEndpointService.CreateUri("api/map-packages"), HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    public async Task<TruckBanCalendar?> GetTruckBansAsync(CancellationToken cancellationToken)
        => await GetAsync<TruckBanCalendar>("api/truck-bans", cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<MapPackageCatalogItem>> GetMapPackagesAsync(CancellationToken cancellationToken)
        => await GetAsync<List<MapPackageCatalogItem>>("api/map-packages", cancellationToken).ConfigureAwait(false)
           ?? [];

    /// <summary>Place search on the server; <paramref name="near"/> puts the nearer place of the same name first.</summary>
    public async Task<IReadOnlyList<GeocodeResult>> GeocodeAsync(string query, CancellationToken cancellationToken, GeoPoint? near = null, int limit = 8)
    {
        var nearQuery = near is null
            ? string.Empty
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"&lat={near.Lat:0.#####}&lon={near.Lon:0.#####}");
        return await GetAsync<List<GeocodeResult>>($"api/geocode?q={Uri.EscapeDataString(query)}&limit={limit}{nearQuery}", cancellationToken).ConfigureAwait(false)
               ?? [];
    }

    // ---- Driver (/api/driver, DriverController) ----

    /// <summary>
    /// The signed-in driver's trip and stops. Throws HttpRequestException 404 when the
    /// account is not linked to a driver, 401/403 when not signed in as a driver.
    /// </summary>
    public async Task<DriverPortal?> GetDriverPortalAsync(CancellationToken cancellationToken)
        => await GetAsync<DriverPortal>("api/driver/portal", cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// A stored file (receipt) with the driver's token: the system browser has no token and
    /// gets 401, so the app downloads it and opens the local copy.
    /// </summary>
    public async Task<(byte[] Bytes, string ContentType, string? FileName)> DownloadFileAsync(Guid fileId, CancellationToken cancellationToken)
        => await ExecuteWithRetryAsync(async token =>
        {
            using var response = await httpClient.GetAsync(serverEndpointService.CreateUri($"api/files/{fileId}"), token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpRequestException(response.StatusCode, await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
            var fileName = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
            return (bytes, contentType, fileName);
        }, cancellationToken, TimeSpan.FromSeconds(60)).ConfigureAwait(false);

    /// <summary>A small file the server gives as a path (profile photo "/api/files/{id}/inline"), with the token.</summary>
    public async Task<byte[]> DownloadPathAsync(string path, CancellationToken cancellationToken)
        => await ExecuteWithRetryAsync(async token =>
        {
            using var response = await httpClient.GetAsync(serverEndpointService.CreateUri(path.TrimStart('/')), token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpRequestException(response.StatusCode, string.Empty);
            }

            return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        }, cancellationToken, TimeSpan.FromSeconds(30)).ConfigureAwait(false);

    /// <summary>
    /// Downloads a stored file (receipt, delivery photo) and opens it in the phone's viewer.
    /// Errors are shown to the driver, not thrown.
    /// </summary>
    public async Task OpenStoredFileAsync(Guid fileId, string title, IMobileNotifier notifier)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var (bytes, contentType, fileName) = await DownloadFileAsync(fileId, timeout.Token).ConfigureAwait(false);
            var extension = contentType switch
            {
                "application/pdf" => ".pdf",
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                _ => Path.GetExtension(fileName ?? string.Empty) is { Length: > 0 } ext ? ext : ".jpg",
            };
            var path = Path.Combine(FileSystem.CacheDirectory, $"fajl-{fileId:N}{extension}");
            await File.WriteAllBytesAsync(path, bytes).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() =>
                Launcher.Default.OpenAsync(new OpenFileRequest(title, new ReadOnlyFile(path, contentType))));
        }
        catch (Exception ex)
        {
            await notifier.ShowErrorAsync($"{title} nije otvoren: {DescribeError(ex)}").ConfigureAwait(false);
        }
    }

    /// <summary>The newest app the server offers, or null when it has none published.</summary>
    public async Task<AppReleaseInfo?> GetLatestAppAsync(CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(serverEndpointService.CreateUri("api/mobile/app/latest"), cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<AppReleaseInfo>(SerializerOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Downloads the app package to <paramref name="targetPath"/>, reporting 0..1.</summary>
    public async Task DownloadAppAsync(string downloadPath, string targetPath, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(serverEndpointService.CreateUri(downloadPath), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? 0;
        var tempPath = targetPath + ".part";
        long done = 0;
        await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        await using (var target = File.Create(tempPath))
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                done += read;
                if (total > 0)
                {
                    progress?.Report((double)done / total);
                }
            }
        }

        // A connection closed early without an error must not become a broken package.
        if (total > 0 && done != total)
        {
            File.Delete(tempPath);
            throw new IOException($"Preuzimanje je prekinuto ({done} od {total} bajtova).");
        }

        File.Move(tempPath, targetPath, overwrite: true);
    }

    public async Task AddTripCostAsync(DriverExpenseDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);

        await ExecuteWithRetryAsync(async token =>
        {
            using var content = BuildCostContent(draft);
            using var response = await httpClient.PostAsync(serverEndpointService.CreateUri("api/finance/costs"), content, token).ConfigureAwait(false);
            var payload = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpRequestException(response.StatusCode, payload);
            }

            return true;
        }, cancellationToken, UploadTimeout, maxAttempts: 1).ConfigureAwait(false);
    }

    /// <summary>Corrects a cost already on the server (own pending/rejected); it goes back to review.</summary>
    public async Task UpdateTripCostAsync(Guid id, DriverExpenseDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);

        await ExecuteWithRetryAsync(async token =>
        {
            using var content = BuildCostContent(draft);
            using var response = await httpClient.PostAsync(serverEndpointService.CreateUri($"api/finance/costs/{id}"), content, token).ConfigureAwait(false);
            var payload = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpRequestException(response.StatusCode, payload);
            }

            return true;
        }, cancellationToken, UploadTimeout, maxAttempts: 1).ConfigureAwait(false);
    }

    private static MultipartFormDataContent BuildCostContent(DriverExpenseDraft draft)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(draft.Category), "Category");
        if (draft.TripId is { } tripId) content.Add(new StringContent(tripId.ToString()), "TripId");
        content.Add(new StringContent(draft.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)), "Amount");
        content.Add(new StringContent(draft.IncurredAt.ToString("O")), "IncurredAt");
        if (!string.IsNullOrWhiteSpace(draft.Location)) content.Add(new StringContent(draft.Location), "Location");
        if (!string.IsNullOrWhiteSpace(draft.CountryCode)) content.Add(new StringContent(draft.CountryCode), "CountryCode");
        if (!string.IsNullOrWhiteSpace(draft.PaymentMethod)) content.Add(new StringContent(draft.PaymentMethod), "PaymentMethod");
        if (!string.IsNullOrWhiteSpace(draft.CardLabel)) content.Add(new StringContent(draft.CardLabel), "CardLabel");
        if (draft.Quantity is { } quantity) content.Add(new StringContent(quantity.ToString(System.Globalization.CultureInfo.InvariantCulture)), "Quantity");
        if (draft.UnitPrice is { } unitPrice) content.Add(new StringContent(unitPrice.ToString(System.Globalization.CultureInfo.InvariantCulture)), "UnitPrice");
        if (draft.OdometerKm is { } odometerKm) content.Add(new StringContent(odometerKm.ToString(System.Globalization.CultureInfo.InvariantCulture)), "OdometerKm");
        if (draft.VehicleId is { } vehicleId) content.Add(new StringContent(vehicleId.ToString()), "VehicleId");
        if (!string.IsNullOrWhiteSpace(draft.Notes)) content.Add(new StringContent(draft.Notes), "Notes");
        content.Add(new StringContent(draft.Currency), "Currency");
        if (draft.ClientId is { } clientId) content.Add(new StringContent(clientId.ToString()), "ClientId");
        if (draft.ReceiptBytes is { Length: > 0 } receiptBytes)
        {
            var receiptContent = new ByteArrayContent(receiptBytes);
            if (!string.IsNullOrWhiteSpace(draft.ReceiptContentType))
            {
                receiptContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(draft.ReceiptContentType);
            }
            content.Add(receiptContent, "Receipt", draft.ReceiptFileName ?? "receipt.bin");
        }

        return content;
    }

    // ---- Chat with dispatch (ChatController) ----

    public async Task<ChatConversation?> GetChatAsync(CancellationToken cancellationToken)
        => await GetAsync<ChatConversation>("api/chat/me", cancellationToken).ConfigureAwait(false);

    public async Task<ChatMessage?> SendChatAsync(string text, CancellationToken cancellationToken)
        => await PostAsync<object, ChatMessage>("api/chat/me", new { text }, cancellationToken, requireBody: false, maxAttempts: 1).ConfigureAwait(false);

    public Task MarkChatReadAsync(CancellationToken cancellationToken)
        => SendDriverActionAsync("api/chat/me/read", null, cancellationToken);

    /// <summary>Unread messages: from dispatch for a driver, from all drivers for dispatch.</summary>
    public async Task<int> GetUnreadChatCountAsync(CancellationToken cancellationToken)
        => (await GetAsync<ChatUnread>("api/chat/unread", cancellationToken).ConfigureAwait(false))?.Count ?? 0;

    // ---- Dispatch (administrator / dispatcher on the phone) ----

    public async Task<IReadOnlyList<ChatThread>> GetChatThreadsAsync(CancellationToken cancellationToken)
        => await GetAsync<List<ChatThread>>("api/chat/threads", cancellationToken).ConfigureAwait(false) ?? [];

    public async Task<IReadOnlyList<ChatMessage>> GetDriverConversationAsync(Guid driverId, CancellationToken cancellationToken)
        => await GetAsync<List<ChatMessage>>($"api/chat/drivers/{driverId:D}", cancellationToken).ConfigureAwait(false) ?? [];

    public async Task<ChatMessage?> SendToDriverAsync(Guid driverId, string text, CancellationToken cancellationToken)
        => await PostAsync<object, ChatMessage>($"api/chat/drivers/{driverId:D}", new { text }, cancellationToken, requireBody: false, maxAttempts: 1).ConfigureAwait(false);

    public Task MarkDriverChatReadAsync(Guid driverId, CancellationToken cancellationToken)
        => SendDriverActionAsync($"api/chat/drivers/{driverId:D}/read", null, cancellationToken);

    // ---- Private messages between any two accounts (UserMessagesController) ----

    public async Task<IReadOnlyList<MessageContact>> GetMessageContactsAsync(CancellationToken cancellationToken)
        => await GetAsync<List<MessageContact>>("api/messages/contacts", cancellationToken).ConfigureAwait(false) ?? [];

    public async Task<IReadOnlyList<DirectMessage>> GetDirectConversationAsync(Guid userId, CancellationToken cancellationToken)
        => await GetAsync<List<DirectMessage>>($"api/messages/{userId:D}", cancellationToken).ConfigureAwait(false) ?? [];

    public async Task<DirectMessage?> SendDirectAsync(Guid userId, string text, CancellationToken cancellationToken)
        => await PostAsync<object, DirectMessage>($"api/messages/{userId:D}", new { text }, cancellationToken, requireBody: false, maxAttempts: 1).ConfigureAwait(false);

    /// <summary>
    /// A photo, video or PDF with an optional text (multipart "file" and "text"). The file is
    /// streamed from the phone, so a 50 MB video is not read into memory first.
    /// </summary>
    public async Task<DirectMessage?> SendDirectFileAsync(Guid userId, Func<Task<Stream>> openFile, string fileName, string contentType, string? text, CancellationToken cancellationToken)
        => await ExecuteWithRetryAsync(async token =>
        {
            await using var stream = await openFile().ConfigureAwait(false);
            using var content = new MultipartFormDataContent();
            var file = new StreamContent(stream, 81920);
            file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            content.Add(file, "file", fileName);
            if (!string.IsNullOrWhiteSpace(text)) content.Add(new StringContent(text.Trim()), "text");

            using var response = await httpClient.PostAsync(serverEndpointService.CreateUri($"api/messages/{userId:D}/file"), content, token).ConfigureAwait(false);
            var payload = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpRequestException(response.StatusCode, payload);
            }

            return JsonSerializer.Deserialize<DirectMessage>(payload, SerializerOptions);
        }, cancellationToken, UploadTimeout, maxAttempts: 1).ConfigureAwait(false);

    /// <summary>A file the server gives as a path (message attachment), written to <paramref name="targetPath"/> as it arrives.</summary>
    public async Task DownloadPathToFileAsync(string path, string targetPath, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(serverEndpointService.CreateUri(path.TrimStart('/')), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateHttpRequestException(response.StatusCode, string.Empty);
        }

        var temp = targetPath + ".part";
        await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        await using (var target = File.Create(temp))
        {
            await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temp, targetPath, overwrite: true);
    }

    public Task MarkDirectReadAsync(Guid userId, CancellationToken cancellationToken)
        => SendDriverActionAsync($"api/messages/{userId:D}/read", null, cancellationToken);

    public async Task<int> GetUnreadDirectCountAsync(CancellationToken cancellationToken)
        => (await GetAsync<ChatUnread>("api/messages/unread", cancellationToken).ConfigureAwait(false))?.Count ?? 0;

    // ---- Mail (MailController, same as the web /mail page) ----

    public async Task<IReadOnlyList<MailAccountInfo>> GetMailAccountsAsync(CancellationToken cancellationToken)
        => await GetAsync<List<MailAccountInfo>>("api/mail/accounts", cancellationToken).ConfigureAwait(false) ?? [];

    public async Task<int> GetMailUnreadAsync(CancellationToken cancellationToken)
        => (await GetAsync<ChatUnread>("api/mail/unread", cancellationToken).ConfigureAwait(false))?.Count ?? 0;

    public async Task<MailListPage?> GetMailListAsync(Guid? accountId, string folder, string? search, int page, CancellationToken cancellationToken)
    {
        var query = $"api/mail/messages?folder={Uri.EscapeDataString(folder)}&page={page}";
        if (accountId is Guid account) query += $"&account={account:D}";
        if (!string.IsNullOrWhiteSpace(search)) query += "&q=" + Uri.EscapeDataString(search.Trim());
        return await GetAsync<MailListPage>(query, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Opening a mail marks it read on the server.</summary>
    public async Task<MailMessageDetail?> GetMailMessageAsync(Guid id, CancellationToken cancellationToken)
        => await GetAsync<MailMessageDetail>($"api/mail/messages/{id:D}", cancellationToken).ConfigureAwait(false);

    /// <summary>The sanitized HTML document of a mail (no scripts; sender's images only when asked).</summary>
    public async Task<string> GetMailBodyAsync(Guid id, bool showImages, CancellationToken cancellationToken)
        => System.Text.Encoding.UTF8.GetString(await DownloadPathAsync(
            $"api/mail/messages/{id:D}/body{(showImages ? "?images=true" : string.Empty)}", cancellationToken).ConfigureAwait(false));

    public Task SetMailFlagsAsync(Guid id, bool? seen, bool? flagged, CancellationToken cancellationToken)
        => SendDriverActionAsync($"api/mail/messages/{id:D}/flags", new { seen, flagged }, cancellationToken);

    /// <summary>target: "trash" or "archive".</summary>
    public Task MoveMailAsync(Guid id, string target, CancellationToken cancellationToken)
        => SendDriverActionAsync($"api/mail/messages/{id:D}/move", new { target }, cancellationToken);

    public Task DownloadMailAttachmentAsync(Guid id, int index, string targetPath, CancellationToken cancellationToken)
        => DownloadPathToFileAsync($"api/mail/messages/{id:D}/attachments/{index}?download=true", targetPath, cancellationToken);

    /// <summary>Sends a mail (multipart like the web); returns the server's message.</summary>
    public async Task<string> SendMailAsync(
        Guid accountId, string to, string? cc, string subject, string html, bool useTemplate, Guid? inReplyToId,
        IReadOnlyList<MailOutgoingFile> files, CancellationToken cancellationToken)
        => await ExecuteWithRetryAsync(async token =>
        {
            var streams = new List<Stream>();
            try
            {
                using var content = new MultipartFormDataContent
                {
                    { new StringContent(accountId.ToString("D")), "accountId" },
                    { new StringContent(to), "to" },
                    { new StringContent(subject), "subject" },
                    { new StringContent(html), "html" },
                    { new StringContent(useTemplate ? "true" : "false"), "useTemplate" },
                };
                if (!string.IsNullOrWhiteSpace(cc)) content.Add(new StringContent(cc), "cc");
                if (inReplyToId is Guid reply) content.Add(new StringContent(reply.ToString("D")), "inReplyToId");
                foreach (var file in files)
                {
                    var stream = await file.Open().ConfigureAwait(false);
                    streams.Add(stream);
                    var part = new StreamContent(stream, 81920);
                    part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
                        string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType);
                    content.Add(part, "attachments", file.FileName);
                }

                using var response = await httpClient.PostAsync(serverEndpointService.CreateUri("api/mail/send"), content, token).ConfigureAwait(false);
                var payload = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw CreateHttpRequestException(response.StatusCode, payload);
                }

                using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(payload) ? "{}" : payload);
                return document.RootElement.TryGetProperty("message", out var message) ? message.GetString() ?? "Mail je poslat." : "Mail je poslat.";
            }
            finally
            {
                foreach (var stream in streams) await stream.DisposeAsync().ConfigureAwait(false);
            }
        }, cancellationToken, UploadTimeout, maxAttempts: 1).ConfigureAwait(false);

    // ---- EES / Schengen 90-180 ----

    public async Task<EesDriverReport?> GetMyEesAsync(CancellationToken cancellationToken)
        => await GetAsync<EesDriverReport>("api/ees/me", cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<EesDriverSummary>> GetEesDriversAsync(CancellationToken cancellationToken)
        => await GetAsync<List<EesDriverSummary>>("api/ees/drivers", cancellationToken).ConfigureAwait(false) ?? [];

    public Task AddMyEesStayAsync(DateOnly enteredOn, DateOnly? exitedOn, string? note, CancellationToken cancellationToken)
        => PostJsonAsync("api/ees/me/stays", new { enteredOn, exitedOn, note }, cancellationToken);

    /// <summary>Any endpoint as raw JSON (administration screens).</summary>
    public async Task<JsonElement?> GetJsonAsync(string uri, CancellationToken cancellationToken)
        => await GetAsync<JsonElement>(uri, cancellationToken).ConfigureAwait(false);

    /// <summary>An action with a JSON body (one attempt: a change must not be sent twice).</summary>
    public Task PostJsonAsync(string uri, object? body, CancellationToken cancellationToken)
        => PostAsync<object?, JsonElement>(uri, body, cancellationToken, requireBody: false, maxAttempts: 1);

    public async Task PutJsonAsync(string uri, object body, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(serverEndpointService.CreateUri(uri), body, SerializerOptions, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateHttpRequestException(response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }
    }

    /// <summary>A list endpoint as raw JSON (/api/business/* sends entities with enums as numbers).</summary>
    public async Task<IReadOnlyList<JsonElement>> GetJsonListAsync(string uri, CancellationToken cancellationToken)
        => await GetAsync<List<JsonElement>>(uri, cancellationToken).ConfigureAwait(false) ?? [];

    /// <summary>A trip of the company as dispatch sees it (web "Detalji ture").</summary>
    public async Task<JsonElement?> GetTripDetailsAsync(Guid tripId, CancellationToken cancellationToken)
        => await GetAsync<JsonElement>($"api/business/trips/{tripId:D}/details", cancellationToken).ConfigureAwait(false);

    /// <summary>Errors of this phone for the administrator (MobileErrorsController).</summary>
    public Task SendErrorReportsAsync(IReadOnlyList<ErrorReport> reports, CancellationToken cancellationToken)
        => SendDriverActionAsync("api/mobile/errors", reports, cancellationToken);

    /// <summary>The driver's messages (alerts, routes from dispatch, own incidents), newest first.</summary>
    public async Task<IReadOnlyList<DriverMessage>> GetDriverMessagesAsync(CancellationToken cancellationToken)
        => await GetAsync<List<DriverMessage>>("api/driver/messages", cancellationToken).ConfigureAwait(false) ?? [];

    /// <summary>The driver's record: documents with expiry dates, vehicle, trips done.</summary>
    /// <summary>What is new for the signed-in user since <paramref name="after"/> (background notifications).</summary>
    public async Task<UserNotificationFeed?> GetNotificationsAsync(DateTimeOffset after, CancellationToken cancellationToken)
        => await GetAsync<UserNotificationFeed>($"api/mobile/notifications?after={Uri.EscapeDataString(after.UtcDateTime.ToString("O"))}", cancellationToken).ConfigureAwait(false);

    /// <summary>The finished trips of the driver with countries, places and earning ("Istorija").</summary>
    public async Task<DriverTripHistory?> GetDriverHistoryAsync(CancellationToken cancellationToken)
        => await GetAsync<DriverTripHistory>("api/driver/history", cancellationToken).ConfigureAwait(false);

    public async Task<DriverProfile?> GetDriverProfileAsync(CancellationToken cancellationToken)
        => await GetAsync<DriverProfile>("api/driver/profile", cancellationToken).ConfigureAwait(false);

    /// <param name="at">When it happened on the phone (queued without signal); null is now.</param>
    public Task ArriveAtStopAsync(Guid stopId, CancellationToken cancellationToken, DateTimeOffset? at = null)
        => SendDriverActionAsync($"api/driver/stops/{stopId}/arrive", at is null ? null : new { at }, cancellationToken);

    public Task CompleteStopAsync(Guid stopId, CancellationToken cancellationToken, DateTimeOffset? at = null)
        => SendDriverActionAsync($"api/driver/stops/{stopId}/complete", at is null ? null : new { at }, cancellationToken);

    /// <summary>Proof of delivery of a stop: photos of the documents, signature (PNG) and the recipient's name.</summary>
    public async Task SendDeliveryProofAsync(Guid stopId, IReadOnlyList<byte[]> photos, byte[]? signaturePng, string? recipientName, DateTimeOffset at, CancellationToken cancellationToken, string? notes = null)
        => await ExecuteWithRetryAsync(async token =>
        {
            using var content = new MultipartFormDataContent();
            for (var i = 0; i < photos.Count; i++)
            {
                var photo = new ByteArrayContent(photos[i]);
                photo.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
                content.Add(photo, "Photos", $"dokument-{i + 1}.jpg");
            }

            if (signaturePng is { Length: > 0 })
            {
                var signature = new ByteArrayContent(signaturePng);
                signature.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                content.Add(signature, "Signature", "potpis.png");
            }

            if (!string.IsNullOrWhiteSpace(recipientName)) content.Add(new StringContent(recipientName.Trim()), "RecipientName");
            if (!string.IsNullOrWhiteSpace(notes)) content.Add(new StringContent(notes.Trim()), "Notes");
            content.Add(new StringContent(at.ToString("O")), "At");

            using var response = await httpClient.PostAsync(serverEndpointService.CreateUri($"api/driver/stops/{stopId:D}/proof"), content, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpRequestException(response.StatusCode, await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            }

            return true;
        }, cancellationToken, UploadTimeout, maxAttempts: 1).ConfigureAwait(false);

    /// <summary>Pre-trip check of the driver's vehicle: items (JSON), note, odometer, damage photos, the phone's time.</summary>
    public async Task SendVehicleCheckAsync(string itemsJson, string? notes, int? odometerKm, IReadOnlyList<byte[]> photos, DateTimeOffset at, CancellationToken cancellationToken)
        => await ExecuteWithRetryAsync(async token =>
        {
            using var content = new MultipartFormDataContent();
            content.Add(new StringContent(itemsJson), "ItemsJson");
            if (!string.IsNullOrWhiteSpace(notes)) content.Add(new StringContent(notes.Trim()), "Notes");
            if (odometerKm is > 0) content.Add(new StringContent(odometerKm.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)), "OdometerKm");
            content.Add(new StringContent(at.ToString("O")), "At");
            for (var i = 0; i < photos.Count; i++)
            {
                var photo = new ByteArrayContent(photos[i]);
                photo.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
                content.Add(photo, "Photos", $"vozilo-{i + 1}.jpg");
            }

            using var response = await httpClient.PostAsync(serverEndpointService.CreateUri("api/driver/vehicle-check"), content, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpRequestException(response.StatusCode, await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            }

            return true;
        }, cancellationToken, UploadTimeout, maxAttempts: 1).ConfigureAwait(false);

    /// <summary>Starts the break, or ends it when the trip is paused.</summary>
    public Task TogglePauseAsync(CancellationToken cancellationToken)
        => SendDriverActionAsync("api/driver/pause", null, cancellationToken);

    public Task StartTripAsync(Guid tripId, CancellationToken cancellationToken)
        => SendDriverActionAsync($"api/driver/trips/{tripId}/start", null, cancellationToken);

    public Task AcceptRouteAsync(Guid dispatchId, CancellationToken cancellationToken)
        => SendDriverActionAsync($"api/driver/routes/{dispatchId}/accept", null, cancellationToken);

    public Task RejectRouteAsync(Guid dispatchId, string? reason, CancellationToken cancellationToken)
        => SendDriverActionAsync($"api/driver/routes/{dispatchId}/reject", new DriverRejectRouteRequest(reason), cancellationToken);

    public Task ReportIncidentAsync(string message, string severity, CancellationToken cancellationToken)
        => SendDriverActionAsync("api/driver/incident", new DriverIncidentRequest(message, severity), cancellationToken);

    /// <summary>One GPS position of the driver's vehicle (NavigationTelemetryController).</summary>
    public Task SendGpsPositionAsync(GpsPositionRequest position, CancellationToken cancellationToken)
        => SendDriverActionAsync("api/navigation/gps", position, cancellationToken);

    // Driver actions are not idempotent (a second "arrive" is a conflict): one attempt only.
    private async Task SendDriverActionAsync(string uri, object? body, CancellationToken cancellationToken)
        => await PostAsync<object?, System.Text.Json.JsonElement>(uri, body, cancellationToken, requireBody: false, maxAttempts: 1).ConfigureAwait(false);

    /// <summary>The server's { "message": "..." } of a failed request, else the HTTP status.</summary>
    public static string DescribeError(Exception exception)
    {
        if (exception is HttpRequestException { StatusCode: { } status } httpException)
        {
            var payload = httpException.Message;
            var start = payload.IndexOf('{');
            if (start >= 0)
            {
                try
                {
                    using var document = JsonDocument.Parse(payload[start..]);
                    if (document.RootElement.TryGetProperty("message", out var message) && message.GetString() is { Length: > 0 } text)
                    {
                        return text;
                    }

                    // ProblemDetails (e.g. api/mail/send): the reason is in "detail".
                    if (document.RootElement.TryGetProperty("detail", out var detail) && detail.GetString() is { Length: > 0 } reason)
                    {
                        return reason;
                    }
                }
                catch (JsonException)
                {
                }
            }

            return status switch
            {
                HttpStatusCode.Unauthorized => "Prijavite se ponovo.",
                HttpStatusCode.Forbidden => "Nalog nema pravo na ovu radnju.",
                HttpStatusCode.NotFound => "Podatak nije pronađen na serveru.",
                _ => $"Server je odgovorio greškom {(int)status}.",
            };
        }

        return exception is OperationCanceledException or HttpRequestException
            ? "Nema veze sa serverom."
            : exception.Message;
    }

    private async Task<TResponse?> PostAsync<TRequest, TResponse>(
        string uri,
        TRequest request,
        CancellationToken cancellationToken,
        bool requireBody,
        TimeSpan? timeout = null,
        int? maxAttempts = null)
    {
        return await ExecuteWithRetryAsync(async token =>
        {
            using var response = await httpClient.PostAsJsonAsync(serverEndpointService.CreateUri(uri), request, SerializerOptions, token).ConfigureAwait(false);
            var payload = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpRequestException(response.StatusCode, payload);
            }

            // Some actions answer 200 without a body (e.g. the GPS endpoint).
            var result = string.IsNullOrWhiteSpace(payload)
                ? default
                : JsonSerializer.Deserialize<TResponse>(payload, SerializerOptions);
            if (requireBody && result is null)
            {
                throw new InvalidOperationException($"Response body was empty for '{uri}'.");
            }

            return result;
        }, cancellationToken, timeout, maxAttempts).ConfigureAwait(false);
    }

    private async Task<T?> GetAsync<T>(string uri, CancellationToken cancellationToken)
    {
        return await ExecuteWithRetryAsync(async token =>
        {
            using var response = await httpClient.GetAsync(serverEndpointService.CreateUri(uri), token).ConfigureAwait(false);
            var payload = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw CreateHttpRequestException(response.StatusCode, payload);
            }

            return JsonSerializer.Deserialize<T>(payload, SerializerOptions);
        }, cancellationToken).ConfigureAwait(false);
    }

    private static HttpRequestException CreateHttpRequestException(HttpStatusCode statusCode, string payload)
        => new($"HTTP {(int)statusCode}: {payload}", null, statusCode);

    private static bool IsTransient(Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException)
        {
            return !cancellationToken.IsCancellationRequested;
        }

        if (exception is HttpRequestException httpException)
        {
            if (httpException.StatusCode is null)
            {
                return true;
            }

            var statusCode = (int)httpException.StatusCode.Value;
            return statusCode == 408 || statusCode == 429 || statusCode >= 500;
        }

        return false;
    }

    private static async Task<T> ExecuteWithRetryAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken,
        TimeSpan? timeout = null,
        int? maxAttempts = null)
    {
        var attempts = maxAttempts ?? MaxAttempts;

        for (var attempt = 1; ; attempt++)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout ?? RequestTimeout);

            try
            {
                return await operation(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < attempts && IsTransient(ex, cancellationToken))
            {
                await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
