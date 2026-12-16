using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Windows.Input;
using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Mobile.ViewModels;

/// <summary>
/// One row of a conversation: a chat message (bubble, mine on the right) or an alert/route
/// card from the system; sorted by time, newest at the bottom like a chat.
/// </summary>
public sealed record MessageItem(
    Guid Id,
    DateTimeOffset At,
    bool IsChat,
    bool FromMe,
    string Title,
    string Text,
    string Meta,
    string Icon,
    bool IsCritical,
    bool IsWarning,
    bool IsOpen)
{
    /// <summary>"image", "video", "pdf" or "file" when the message has a file.</summary>
    public string? AttachmentKind { get; init; }

    public string? AttachmentName { get; init; }

    /// <summary>"Video · 12,4 MB".</summary>
    public string? AttachmentInfo { get; init; }

    /// <summary>The photo on the phone (MessageAttachmentCache), null until downloaded.</summary>
    public string? ImagePath { get; init; }

    /// <summary>A Google Maps link of the text: the place, and its coordinates or "Google Maps link".</summary>
    public string? MapTitle { get; init; }

    public string? MapDetail { get; init; }

    /// <summary>Another link of the text, shortened ("example.com/a").</summary>
    public string? LinkText { get; init; }

    public ICommand? OpenAttachmentCommand { get; init; }

    public ICommand? OpenMapCommand { get; init; }

    public ICommand? OpenLinkCommand { get; init; }

    public bool HasText => !string.IsNullOrWhiteSpace(Text);

    public bool HasImage => AttachmentKind == "image";

    public bool ShowImage => HasImage && ImagePath is not null;

    public bool ShowImageLoading => HasImage && ImagePath is null;

    public bool HasFileCard => AttachmentKind is "video" or "pdf" or "file";

    /// <summary>The mark on the file card.</summary>
    public string FileBadge => AttachmentKind switch
    {
        "video" => "▶",
        "pdf" => "PDF",
        _ => "FAJL",
    };

    public bool HasMap => MapTitle is not null;

    public bool HasLink => LinkText is not null;
}

/// <summary>Someone in the list of "Poruke": everyone in the company with a role.</summary>
/// <param name="PhotoUrl">The profile photo on the server (needs the token).</param>
/// <param name="PhotoPath">The same photo on the phone (ProfilePhotoCache), null until downloaded.</param>
public sealed record ContactItem(Guid UserId, string Name, string Role, string LastText, string Meta, int Unread, DateTimeOffset? LastAt, string? PhotoUrl = null, string? PhotoPath = null)
{
    public bool HasUnread => Unread > 0;

    public string UnreadText => Unread > 99 ? "99+" : Unread.ToString(CultureInfo.InvariantCulture);

    public string Initials => string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(part => char.ToUpperInvariant(part[0])));

    public bool HasPhoto => PhotoPath is not null && File.Exists(PhotoPath);

    public bool ShowInitials => !HasPhoto;
}

/// <summary>A driver in the older dispatch chat (history, administrator / dispatcher).</summary>
public sealed record ChatThreadItem(Guid DriverId, string DriverName, string LastText, string Meta, int Unread)
{
    public bool HasUnread => Unread > 0;
    public string UnreadText => Unread > 99 ? "99+" : Unread.ToString(CultureInfo.InvariantCulture);
}

/// <summary>What "Poruke" shows.</summary>
public enum MessagesView
{
    /// <summary>Everyone to write to (the start of the tab).</summary>
    Contacts,

    /// <summary>A private conversation with one person; the only place to write.</summary>
    Conversation,

    /// <summary>Driver: the older chat with dispatch and the alerts of his trips (read only).</summary>
    History,

    /// <summary>Dispatch: the drivers of the older chat (read only).</summary>
    HistoryThreads,

    /// <summary>Dispatch: one driver's older chat (read only).</summary>
    HistoryThread,
}

/// <summary>
/// "Poruke": the list of everyone in the company; a tap opens a private conversation with that
/// person (live over SignalR, kept on the phone for no signal). The older chat with dispatch
/// stays readable under "Ranije poruke".
/// </summary>
public sealed class MessagesViewModel : ViewModelBase
{
    private const string AlertsCacheKey = "messages";
    private const string ChatCacheKey = "chat";
    private const string ContactsCacheKey = "contacts";
    private readonly ApiClient apiClient;
    private readonly MobileSessionService session;
    private readonly DriverDataCache cache;
    private readonly ChatClient chat;
    private readonly IMobileNotifier notifier;
    private readonly ProfilePhotoCache photos;
    private readonly MessageAttachmentCache attachments;
    private readonly GpsTracker gps;
    private List<ContactItem> allContacts = [];
    private List<DirectMessage> conversation = [];
    private List<DriverMessage> alerts = [];
    private List<ChatMessage> historyMessages = [];
    private MessagesView view = MessagesView.Contacts;
    private ContactItem? openContact;
    private ChatThreadItem? openThread;
    private string statusText = string.Empty;
    private string draft = string.Empty;
    private string search = string.Empty;
    private string historyNote = string.Empty;
    private bool isBusy;
    private bool isSending;
    private bool isSendingFile;
    private bool isPullRefreshing;
    private bool showSignIn;

    public MessagesViewModel(ApiClient apiClient, MobileSessionService session, DriverDataCache cache, ChatClient chat, IMobileNotifier notifier, ProfilePhotoCache photos, MessageAttachmentCache attachments, GpsTracker gps)
    {
        this.attachments = attachments;
        this.gps = gps;
        this.apiClient = apiClient;
        this.session = session;
        this.cache = cache;
        this.chat = chat;
        this.notifier = notifier;
        this.photos = photos;
        RefreshCommand = new Command(async () =>
        {
            await LoadAsync();
            IsPullRefreshing = false;
        });
        SignInCommand = new Command(async () => await AppNavigation.GoToAsync(AppNavigation.Login));
        SendCommand = new Command(async () => await SendAsync(), () => CanSend);
        OpenContactCommand = new Command<ContactItem>(contact => SafeUi.Run(() => OpenContactAsync(contact)));
        OpenHistoryCommand = new Command(() => SafeUi.Run(OpenHistoryAsync));
        OpenThreadCommand = new Command<ChatThreadItem>(thread => SafeUi.Run(() => OpenThreadAsync(thread)));
        BackCommand = new Command(() => SafeUi.Run(BackAsync));
        chat.DirectMessageReceived += (_, message) => MainThread.BeginInvokeOnMainThread(() => OnDirectMessage(message));
        chat.DirectMessagesRead += (_, read) => MainThread.BeginInvokeOnMainThread(() => OnDirectMessagesRead(read));
        chat.MessageReceived += (_, message) => MainThread.BeginInvokeOnMainThread(() => OnHistoryMessage(message));
    }

    public ObservableCollection<MessageItem> Messages { get; } = new();

    public ObservableCollection<ContactItem> Contacts { get; } = new();

    public ObservableCollection<ChatThreadItem> Threads { get; } = new();

    public ICommand RefreshCommand { get; }

    public ICommand SignInCommand { get; }

    public ICommand SendCommand { get; }

    /// <summary>True while a file is being sent (the attach button waits).</summary>
    public bool IsSendingFile
    {
        get => isSendingFile;
        private set => SetProperty(ref isSendingFile, value);
    }

    /// <summary>The open page shows the photo over the conversation (MessagesPage).</summary>
    public event EventHandler<(string Path, string Title)>? ImagePreviewRequested;

    public ICommand OpenContactCommand { get; }

    public ICommand OpenHistoryCommand { get; }

    public ICommand OpenThreadCommand { get; }

    public ICommand BackCommand { get; }

    /// <summary>Raised after new rows, so the page scrolls to the newest.</summary>
    public event EventHandler? Updated;

    public MessagesView View
    {
        get => view;
        private set
        {
            if (SetProperty(ref view, value))
            {
                // The chat client must know what is on screen: no notification for what is read here.
                chat.OpenConversationUserId = value == MessagesView.Conversation ? openContact?.UserId : null;
                chat.IsDispatchHistoryOpen = value is MessagesView.History or MessagesView.HistoryThread;
                RaiseViewState();
            }
        }
    }

    public bool ShowContacts => View == MessagesView.Contacts && !ShowSignIn;

    public bool ShowThreads => View == MessagesView.HistoryThreads;

    /// <summary>A conversation or the history is open: the bar with "Nazad" and the name.</summary>
    public bool ShowBackBar => View != MessagesView.Contacts;

    public bool CanGoBack => ShowBackBar;

    /// <summary>The list: "Poruke" as the page title; elsewhere the bar with "Nazad" and whose it is.</summary>
    public bool ShowListHeader => View == MessagesView.Contacts;

    /// <summary>Right side of the bar: the person (or driver) of the open conversation.</summary>
    public string HeaderName => View switch
    {
        MessagesView.Conversation => openContact?.Name ?? string.Empty,
        MessagesView.HistoryThread => openThread?.DriverName ?? string.Empty,
        _ => "Ranije poruke",
    };

    public string HeaderDetail => View switch
    {
        // A private conversation: only the name and the photo.
        MessagesView.Conversation => string.Empty,
        _ => "dispečing · samo čitanje",
    };

    /// <summary>The photo (or initials) next to the name: private conversations only.</summary>
    public bool ShowHeaderAvatar => View == MessagesView.Conversation && openContact is not null;

    public string? HeaderPhotoPath => openContact?.HasPhoto == true ? openContact.PhotoPath : null;

    public bool HeaderHasPhoto => HeaderPhotoPath is not null;

    public bool HeaderShowInitials => !HeaderHasPhoto;

    public string HeaderInitials => openContact?.Initials ?? string.Empty;

    public string ConversationTitle => View switch
    {
        MessagesView.Conversation => openContact is { } c ? $"{c.Name} · {c.Role}" : string.Empty,
        MessagesView.HistoryThread => $"{openThread?.DriverName} · ranije poruke",
        _ => "Ranije poruke (dispečing)",
    };

    /// <summary>The history is read only: new messages go to a person from the list.</summary>
    public bool ShowHistoryNote => View is MessagesView.History or MessagesView.HistoryThreads or MessagesView.HistoryThread;

    public string HistoryNote
    {
        get => historyNote;
        private set => SetProperty(ref historyNote, value);
    }

    public bool CanWrite => session.IsSignedIn && View == MessagesView.Conversation;

    public bool CanSend => CanWrite && !isSending && !string.IsNullOrWhiteSpace(Draft);

    public bool IsEmpty => !ShowSignIn && View switch
    {
        MessagesView.Contacts => Contacts.Count == 0,
        MessagesView.HistoryThreads => Threads.Count == 0,
        _ => Messages.Count == 0,
    };

    public string EmptyText => View switch
    {
        MessagesView.Contacts => string.IsNullOrWhiteSpace(Search) ? "Nema drugih korisnika u sistemu." : "Nema korisnika za ovu pretragu.",
        MessagesView.Conversation => "Još nema poruka. Napišite prvu ispod.",
        _ => "Nema ranijih poruka.",
    };

    public string Draft
    {
        get => draft;
        set
        {
            if (SetProperty(ref draft, value))
            {
                (SendCommand as Command)?.ChangeCanExecute();
            }
        }
    }

    /// <summary>Filters the list by name or role.</summary>
    public string Search
    {
        get => search;
        set
        {
            if (SetProperty(ref search, value))
            {
                ApplyContacts();
            }
        }
    }

    public string Subtitle => ShowSignIn
        ? string.Empty
        : View == MessagesView.Contacts ? "Izaberite kome šaljete poruku" : string.Empty;

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    public bool IsBusy
    {
        get => isBusy;
        private set => SetProperty(ref isBusy, value);
    }

    public bool IsPullRefreshing
    {
        get => isPullRefreshing;
        set => SetProperty(ref isPullRefreshing, value);
    }

    public bool ShowSignIn
    {
        get => showSignIn;
        private set
        {
            if (SetProperty(ref showSignIn, value))
            {
                RaiseViewState();
            }
        }
    }

    /// <summary>Called when the tab appears, the app comes back and on pull-to-refresh: reloads what is on screen.</summary>
    public async Task LoadAsync()
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            await session.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
            if (session.CurrentSession?.User.Id is null)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    ShowSignIn = true;
                    View = MessagesView.Contacts;
                    Contacts.Clear();
                    Messages.Clear();
                    RaiseViewState();
                });
                return;
            }

            await MainThread.InvokeOnMainThreadAsync(() => ShowSignIn = false);
            EnsureLive();
            switch (View)
            {
                case MessagesView.Conversation when openContact is { } contact:
                    await LoadConversationAsync(contact).ConfigureAwait(false);
                    break;
                case MessagesView.History:
                    await LoadHistoryAsync().ConfigureAwait(false);
                    break;
                case MessagesView.HistoryThreads:
                    await LoadThreadsAsync().ConfigureAwait(false);
                    break;
                case MessagesView.HistoryThread when openThread is { } thread:
                    await LoadThreadAsync(thread).ConfigureAwait(false);
                    break;
                default:
                    await LoadContactsAsync().ConfigureAwait(false);
                    break;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    // The live connection: a driver's or dispatch's (they also carry the older chat), else a plain one.
    private void EnsureLive()
    {
        if (session.IsDispatch && !session.IsDriver)
        {
            _ = chat.StartDispatchAsync();
        }
        else
        {
            _ = chat.StartPlainAsync();
        }
    }

    // ---- Everyone to write to ----

    private async Task LoadContactsAsync()
    {
        var userId = session.CurrentSession!.User.Id;
        if (allContacts.Count == 0 && cache.Load<List<ContactItem>>(ContactsCacheKey, userId)?.Value is { Count: > 0 } saved)
        {
            allContacts = saved;
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                ApplyContacts();
                StatusText = "Sačuvana lista";
            });
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var contacts = await apiClient.GetMessageContactsAsync(timeout.Token).ConfigureAwait(false);
            // A photo already on the phone stays (same address); new ones come after the list.
            var known = allContacts.ToDictionary(c => c.UserId);
            allContacts = contacts
                .Select(ToContactItem)
                .Select(c => known.TryGetValue(c.UserId, out var old) && old.PhotoUrl == c.PhotoUrl ? c with { PhotoPath = old.PhotoPath } : c)
                .ToList();
            _ = LoadPhotosAsync();
            cache.Save(ContactsCacheKey, allContacts, userId);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                ApplyContacts();
                StatusText = $"Osveženo {DateTime.Now:HH:mm}";
            });
            await chat.RefreshUnreadAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await MainThread.InvokeOnMainThreadAsync(() => StatusText = allContacts.Count > 0
                ? "Bez veze · prikazana je sačuvana lista"
                : $"Lista nije učitana: {ApiClient.DescribeError(ex)}");
        }
    }

    private void ApplyContacts()
    {
        var term = Search.Trim();
        var shown = allContacts
            .Where(c => term.Length == 0 ||
                        c.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                        c.Role.Contains(term, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(c => c.HasUnread)
            .ThenByDescending(c => c.LastAt ?? DateTimeOffset.MinValue)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        Contacts.Clear();
        foreach (var contact in shown)
        {
            Contacts.Add(contact);
        }

        RaisePropertyChanged(nameof(IsEmpty));
        RaisePropertyChanged(nameof(EmptyText));
    }

    private void ChangeContact(Guid userId, Func<ContactItem, ContactItem> change)
    {
        var index = allContacts.FindIndex(c => c.UserId == userId);
        if (index < 0)
        {
            // Someone new in the company: the next load brings the whole row.
            _ = LoadContactsAsync();
            return;
        }

        allContacts[index] = change(allContacts[index]);
        if (openContact?.UserId == userId)
        {
            openContact = allContacts[index];
            RaiseHeader();
        }

        if (session.CurrentSession?.User.Id is { } me)
        {
            cache.Save(ContactsCacheKey, allContacts, me);
        }

        if (View == MessagesView.Contacts)
        {
            ApplyContacts();
        }
    }

    // ---- A private conversation ----

    private async Task OpenContactAsync(ContactItem? contact)
    {
        if (contact is null)
        {
            return;
        }

        openContact = contact;
        var userId = session.CurrentSession?.User.Id ?? Guid.Empty;
        conversation = cache.Load<List<DirectMessage>>(ConversationKey(contact.UserId), userId)?.Value ?? [];
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            View = MessagesView.Conversation;
            ShowConversation();
        });
        await LoadConversationAsync(contact).ConfigureAwait(false);
    }

    private async Task LoadConversationAsync(ContactItem contact)
    {
        var userId = session.CurrentSession!.User.Id;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var messages = await apiClient.GetDirectConversationAsync(contact.UserId, timeout.Token).ConfigureAwait(false);
            if (openContact?.UserId != contact.UserId)
            {
                return;
            }

            conversation = messages.OrderBy(m => m.CreatedAt).ToList();
            cache.Save(ConversationKey(contact.UserId), conversation, userId);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                ShowConversation();
                StatusText = $"Osveženo {DateTime.Now:HH:mm}";
            });

            if (contact.Unread > 0 || conversation.Any(m => m.SenderUserId == contact.UserId && m.ReadAt is null))
            {
                await chat.MarkDirectReadAsync(contact.UserId).ConfigureAwait(false);
                await MainThread.InvokeOnMainThreadAsync(() => ChangeContact(contact.UserId, c => c with { Unread = 0 }));
            }
        }
        catch (Exception ex)
        {
            await MainThread.InvokeOnMainThreadAsync(() => StatusText = conversation.Count > 0
                ? "Bez veze · prikazane su sačuvane poruke"
                : $"Razgovor nije učitan: {ApiClient.DescribeError(ex)}");
        }
    }

    private void ShowConversation()
    {
        Messages.Clear();
        var me = session.CurrentSession?.User.Id;
        foreach (var message in conversation)
        {
            Messages.Add(ToItem(message, me, openContact?.Name));
        }

        RaisePropertyChanged(nameof(IsEmpty));
        Updated?.Invoke(this, EventArgs.Empty);
        _ = LoadImagesAsync();
    }

    // Photos of the conversation, downloaded once and kept on the phone; a placeholder until then.
    private async Task LoadImagesAsync()
    {
        foreach (var item in Messages.Where(x => x.ShowImageLoading).ToList())
        {
            if (conversation.FirstOrDefault(m => m.Id == item.Id)?.Attachment is not { } attachment
                || await attachments.GetAsync(item.Id, attachment, CancellationToken.None).ConfigureAwait(false) is not { } path)
            {
                continue;
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                var index = Messages.ToList().FindIndex(x => x.Id == item.Id);
                if (index >= 0)
                {
                    Messages[index] = Messages[index] with { ImagePath = path };
                }

                if (index == Messages.Count - 1)
                {
                    Updated?.Invoke(this, EventArgs.Empty);
                }
            });
        }
    }

    // A photo opens over the conversation; a video or PDF in the phone's player or reader.
    private async Task OpenAttachmentAsync(DirectMessage message)
    {
        if (message.Attachment is not { } attachment)
        {
            return;
        }

        var cached = MessageAttachmentCache.Cached(message.Id, attachment);
        if (cached is null)
        {
            await MainThread.InvokeOnMainThreadAsync(() => StatusText = attachment.KindOrType == "video" ? "Preuzimam video…" : "Preuzimam fajl…");
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var path = cached ?? await attachments.GetAsync(message.Id, attachment, timeout.Token).ConfigureAwait(false);
        await MainThread.InvokeOnMainThreadAsync(() => StatusText = string.Empty);
        if (path is null)
        {
            await notifier.ShowErrorAsync($"{attachment.Name} nije preuzet. Proverite vezu.").ConfigureAwait(false);
            return;
        }

        if (attachment.KindOrType == "image")
        {
            await MainThread.InvokeOnMainThreadAsync(() => ImagePreviewRequested?.Invoke(this, (path, attachment.Name)));
            return;
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
            Launcher.Default.OpenAsync(new OpenFileRequest(attachment.Name, new ReadOnlyFile(path, attachment.ContentType))));
    }

    private const long MaxFileBytes = 10 * 1024 * 1024;
    private const long MaxVideoBytes = 50 * 1024 * 1024;

    /// <summary>
    /// Sends a photo, video or PDF to the open conversation, with the typed text as its caption.
    /// Checked here as on the server (type and size), so a refusal says why at once.
    /// </summary>
    public async Task SendFileAsync(FileResult? file)
    {
        if (file is null || openContact is not { } contact || IsSendingFile)
        {
            return; // cancelled, or already sending
        }

        var contentType = string.IsNullOrWhiteSpace(file.ContentType) ? GuessType(file.FileName) : file.ContentType;
        var kind = MessageContent.Kind(contentType);
        if (kind == "file")
        {
            await notifier.ShowWarningAsync("Možete poslati fotografiju, video ili PDF.").ConfigureAwait(false);
            return;
        }

        long size;
        await using (var probe = await file.OpenReadAsync().ConfigureAwait(false))
        {
            size = probe.CanSeek ? probe.Length : 0;
        }

        if (size > (kind == "video" ? MaxVideoBytes : MaxFileBytes))
        {
            await notifier.ShowWarningAsync(kind == "video" ? "Video može imati najviše 50 MB." : "Fajl može imati najviše 10 MB.").ConfigureAwait(false);
            return;
        }

        var name = Path.HasExtension(file.FileName) ? file.FileName : file.FileName + Extension(contentType);
        var caption = Draft.Trim();
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            IsSendingFile = true;
            StatusText = kind == "video" ? "Šaljem video…" : "Šaljem…";
        });
        try
        {
            using var timeout = new CancellationTokenSource(ApiClient.UploadTimeout);
            var sent = await apiClient.SendDirectFileAsync(contact.UserId, () => file.OpenReadAsync(), name, contentType, caption, timeout.Token).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Draft = string.Empty;
                StatusText = string.Empty;
                if (sent is not null)
                {
                    OnDirectMessage(sent);
                }
            });
        }
        catch (Exception ex)
        {
            await MainThread.InvokeOnMainThreadAsync(() => StatusText = string.Empty);
            await notifier.ShowErrorAsync($"Fajl nije poslat: {ApiClient.DescribeError(ex)}").ConfigureAwait(false);
        }
        finally
        {
            await MainThread.InvokeOnMainThreadAsync(() => IsSendingFile = false);
        }
    }

    /// <summary>Where the phone is now, as a Google Maps link the other side can open.</summary>
    public async Task SendLocationAsync()
    {
        if (openContact is null)
        {
            return;
        }

        // The shared listener's last fix if it is fresh; else ask Android once.
        var fix = gps.LastLocation is { } last && DateTimeOffset.UtcNow - last.Timestamp < TimeSpan.FromMinutes(2)
            ? last
            : await Geolocation.Default.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(15))).ConfigureAwait(false);
        if (fix is null)
        {
            await notifier.ShowWarningAsync("Lokacija trenutno nije dostupna. Uključite lokaciju na telefonu.").ConfigureAwait(false);
            return;
        }

        var point = string.Create(CultureInfo.InvariantCulture, $"{fix.Latitude:0.000000},{fix.Longitude:0.000000}");
        var caption = Draft.Trim();
        await MainThread.InvokeOnMainThreadAsync(() =>
            Draft = (caption.Length > 0 ? caption + "\n" : "Moja lokacija: ") + $"https://www.google.com/maps/search/?api=1&query={point}");
        await SendAsync().ConfigureAwait(false);
    }

    private static string GuessType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".mp4" => "video/mp4",
        ".mov" => "video/quicktime",
        ".3gp" => "video/3gpp",
        ".webm" => "video/webm",
        ".pdf" => "application/pdf",
        _ => "application/octet-stream",
    };

    private static string Extension(string contentType) => contentType switch
    {
        "image/png" => ".png",
        "image/webp" => ".webp",
        "video/mp4" => ".mp4",
        "video/quicktime" => ".mov",
        "video/3gpp" => ".3gp",
        "application/pdf" => ".pdf",
        _ when contentType.StartsWith("video/", StringComparison.Ordinal) => ".mp4",
        _ => ".jpg",
    };

    private async Task SendAsync()
    {
        var text = Draft.Trim();
        if (text.Length == 0 || openContact is not { } contact)
        {
            return;
        }

        isSending = true;
        (SendCommand as Command)?.ChangeCanExecute();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var sent = await apiClient.SendDirectAsync(contact.UserId, text, timeout.Token).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Draft = string.Empty;
                if (sent is not null)
                {
                    OnDirectMessage(sent);
                }
            });
        }
        catch (Exception ex)
        {
            await notifier.ShowErrorAsync($"Poruka nije poslata: {ApiClient.DescribeError(ex)}").ConfigureAwait(false);
        }
        finally
        {
            isSending = false;
            MainThread.BeginInvokeOnMainThread(() => (SendCommand as Command)?.ChangeCanExecute());
        }
    }

    // A live private message (also the echo of my own): into the open conversation and onto the person's row.
    private void OnDirectMessage(DirectMessage message)
    {
        if (session.CurrentSession?.User.Id is not { } me)
        {
            return;
        }

        var fromMe = message.SenderUserId == me;
        var other = fromMe ? message.RecipientUserId : message.SenderUserId;
        var isOpen = View == MessagesView.Conversation && openContact?.UserId == other;
        if (isOpen && conversation.All(m => m.Id != message.Id))
        {
            conversation.Add(message);
            cache.Save(ConversationKey(other), conversation, me);
            Messages.Add(ToItem(message, me, openContact?.Name));
            RaisePropertyChanged(nameof(IsEmpty));
            Updated?.Invoke(this, EventArgs.Empty);
            if (!fromMe && SeenNow)
            {
                _ = chat.MarkDirectReadAsync(other);
            }
        }

        ChangeContact(other, c => c with
        {
            LastText = fromMe ? $"Vi: {message.Preview}" : message.Preview,
            Meta = Short(message.CreatedAt),
            LastAt = message.CreatedAt,
            Unread = !fromMe && !(isOpen && SeenNow) ? c.Unread + 1 : c.Unread,
        });
    }

    // The other side read my messages: "pročitano" under them.
    private void OnDirectMessagesRead(DirectMessagesRead read)
    {
        if (View != MessagesView.Conversation || openContact?.UserId != read.ReaderUserId || session.CurrentSession?.User.Id is not { } me)
        {
            return;
        }

        conversation = conversation
            .Select(m => m.SenderUserId == me && m.ReadAt is null ? m with { ReadAt = read.ReadAt } : m)
            .ToList();
        cache.Save(ConversationKey(read.ReaderUserId), conversation, me);
        ShowConversation();
    }

    // ---- The older chat with dispatch (read only) ----

    private async Task OpenHistoryAsync()
    {
        var dispatchOnly = session.IsDispatch && !session.IsDriver;
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            Messages.Clear();
            Threads.Clear();
            HistoryNote = "Samo za čitanje. Novu poruku pošaljite osobi iz liste Poruke.";
            View = dispatchOnly ? MessagesView.HistoryThreads : MessagesView.History;
        });

        if (dispatchOnly)
        {
            await LoadThreadsAsync().ConfigureAwait(false);
        }
        else
        {
            await LoadHistoryAsync().ConfigureAwait(false);
        }
    }

    // Driver: his older chat with dispatch and the alerts / routes of his trips.
    private async Task LoadHistoryAsync()
    {
        var userId = session.CurrentSession!.User.Id;
        if (Messages.Count == 0)
        {
            alerts = cache.Load<List<DriverMessage>>(AlertsCacheKey, userId)?.Value ?? [];
            historyMessages = cache.Load<List<ChatMessage>>(ChatCacheKey, userId)?.Value ?? [];
            await MainThread.InvokeOnMainThreadAsync(ShowHistory);
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var older = await apiClient.GetChatAsync(timeout.Token).ConfigureAwait(false);
            alerts = (await apiClient.GetDriverMessagesAsync(timeout.Token).ConfigureAwait(false)).ToList();
            historyMessages = older?.Messages.ToList() ?? [];
            cache.Save(AlertsCacheKey, alerts, userId);
            cache.Save(ChatCacheKey, historyMessages, userId);
            if (older is not null)
            {
                // The driver's group carries what dispatch still writes from the web.
                _ = chat.StartAsync(older.DriverId);
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                ShowHistory();
                StatusText = $"Osveženo {DateTime.Now:HH:mm}";
            });
            if (historyMessages.Any(m => !m.FromDriver && m.ReadAt is null))
            {
                await chat.MarkReadAsync().ConfigureAwait(false);
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
        {
            if (session.IsDispatch)
            {
                // Driver role without a profile, but dispatch: the drivers' older chat instead.
                await MainThread.InvokeOnMainThreadAsync(() => View = MessagesView.HistoryThreads);
                await LoadThreadsAsync().ConfigureAwait(false);
                return;
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                alerts = [];
                historyMessages = [];
                ShowHistory();
                HistoryNote = "Nalog nije povezan sa vozačem: nema ranijih poruka dispečingu.";
            });
        }
        catch (Exception)
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
                StatusText = Messages.Count > 0 ? "Bez veze · prikazane su sačuvane poruke" : "Bez veze sa serverom.");
        }
    }

    private void ShowHistory()
    {
        Messages.Clear();
        foreach (var item in alerts.Select(ToItem).Concat(historyMessages.Select(ToDriverHistoryItem)).OrderBy(item => item.At))
        {
            Messages.Add(item);
        }

        RaisePropertyChanged(nameof(IsEmpty));
        Updated?.Invoke(this, EventArgs.Empty);
    }

    // Dispatch: drivers of the older chat, unread on top.
    private async Task LoadThreadsAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var threads = await apiClient.GetChatThreadsAsync(timeout.Token).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Threads.Clear();
                foreach (var thread in threads.Where(t => t.LastAt is not null))
                {
                    Threads.Add(ToThreadItem(thread));
                }

                StatusText = $"Osveženo {DateTime.Now:HH:mm}";
                RaisePropertyChanged(nameof(IsEmpty));
            });
        }
        catch (Exception ex)
        {
            await MainThread.InvokeOnMainThreadAsync(() => StatusText = $"Ranije poruke nisu učitane: {ApiClient.DescribeError(ex)}");
        }
    }

    private async Task OpenThreadAsync(ChatThreadItem? thread)
    {
        if (thread is null)
        {
            return;
        }

        openThread = thread;
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            Messages.Clear();
            View = MessagesView.HistoryThread;
        });
        await LoadThreadAsync(thread).ConfigureAwait(false);
    }

    private async Task LoadThreadAsync(ChatThreadItem thread)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var messages = await apiClient.GetDriverConversationAsync(thread.DriverId, timeout.Token).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Messages.Clear();
                foreach (var message in messages.OrderBy(x => x.CreatedAt))
                {
                    Messages.Add(ToDispatchHistoryItem(message, thread.DriverName));
                }

                RaisePropertyChanged(nameof(IsEmpty));
                Updated?.Invoke(this, EventArgs.Empty);
            });
            if (thread.Unread > 0)
            {
                await apiClient.MarkDriverChatReadAsync(thread.DriverId, timeout.Token).ConfigureAwait(false);
                await chat.RefreshUnreadAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            await notifier.ShowErrorAsync($"Ranije poruke nisu učitane: {ApiClient.DescribeError(ex)}").ConfigureAwait(false);
        }
    }

    // What dispatch still writes in the older chat (web): shown in the open history.
    private void OnHistoryMessage(ChatMessage message)
    {
        if (View == MessagesView.History && historyMessages.All(m => m.Id != message.Id))
        {
            historyMessages.Add(message);
            Messages.Add(ToDriverHistoryItem(message));
            RaisePropertyChanged(nameof(IsEmpty));
            Updated?.Invoke(this, EventArgs.Empty);
            if (!message.FromDriver && SeenNow)
            {
                _ = chat.MarkReadAsync();
            }
        }
        else if (View == MessagesView.HistoryThread && openThread?.DriverId == message.DriverId && Messages.All(m => m.Id != message.Id))
        {
            Messages.Add(ToDispatchHistoryItem(message, openThread.DriverName));
            RaisePropertyChanged(nameof(IsEmpty));
            Updated?.Invoke(this, EventArgs.Empty);
            if (message.FromDriver && SeenNow)
            {
                _ = apiClient.MarkDriverChatReadAsync(message.DriverId, CancellationToken.None);
            }
        }
    }

    // A message counts as read only while its screen is really in front of the user: the app
    // sent to the background keeps the page "open" behind, and the message must stay unread.
    private bool SeenNow => chat.IsChatVisible && AppLifecycle.InForeground;

    // ---- Back ----

    private async Task BackAsync()
    {
        if (View == MessagesView.HistoryThread)
        {
            openThread = null;
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Messages.Clear();
                View = MessagesView.HistoryThreads;
            });
            await LoadThreadsAsync().ConfigureAwait(false);
            return;
        }

        openContact = null;
        openThread = null;
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            Messages.Clear();
            Draft = string.Empty;
            View = MessagesView.Contacts;
            ApplyContacts();
        });
        await LoadContactsAsync().ConfigureAwait(false);
    }

    private void RaiseViewState()
    {
        RaisePropertyChanged(nameof(ShowContacts));
        RaisePropertyChanged(nameof(ShowThreads));
        RaisePropertyChanged(nameof(ShowBackBar));
        RaisePropertyChanged(nameof(CanGoBack));
        RaisePropertyChanged(nameof(ConversationTitle));
        RaisePropertyChanged(nameof(ShowListHeader));
        RaiseHeader();
        RaisePropertyChanged(nameof(ShowHistoryNote));
        RaisePropertyChanged(nameof(Subtitle));
        RaisePropertyChanged(nameof(CanWrite));
        RaisePropertyChanged(nameof(IsEmpty));
        RaisePropertyChanged(nameof(EmptyText));
        (SendCommand as Command)?.ChangeCanExecute();
    }

    // ---- Rows ----

    private static string ConversationKey(Guid otherUserId) => $"dm-{otherUserId:N}";

    private static string Short(DateTimeOffset at) => at.ToLocalTime().ToString("dd.MM. HH:mm", CultureInfo.InvariantCulture);

    private void RaiseHeader()
    {
        RaisePropertyChanged(nameof(HeaderName));
        RaisePropertyChanged(nameof(HeaderDetail));
        RaisePropertyChanged(nameof(ShowHeaderAvatar));
        RaisePropertyChanged(nameof(HeaderPhotoPath));
        RaisePropertyChanged(nameof(HeaderHasPhoto));
        RaisePropertyChanged(nameof(HeaderShowInitials));
        RaisePropertyChanged(nameof(HeaderInitials));
    }

    // Profile photos of the list, downloaded once and kept on the phone; initials until then.
    private async Task LoadPhotosAsync()
    {
        foreach (var contact in allContacts.Where(c => c.PhotoUrl is not null && !c.HasPhoto).ToList())
        {
            if (await photos.GetAsync(contact.PhotoUrl, CancellationToken.None).ConfigureAwait(false) is not { } path)
            {
                continue;
            }

            await MainThread.InvokeOnMainThreadAsync(() => ChangeContact(contact.UserId, c => c with { PhotoPath = path }));
        }
    }

    private static ContactItem ToContactItem(MessageContact contact)
        => new(
            contact.UserId,
            contact.Name,
            contact.Role,
            contact.LastText is { Length: > 0 } text ? (contact.LastFromMe ? $"Vi: {text}" : text) : "Još nema poruka",
            contact.LastAt is { } at ? Short(at) : string.Empty,
            contact.Unread,
            contact.LastAt,
            contact.PhotoUrl);

    private MessageItem ToItem(DirectMessage message, Guid? me, string? otherName)
    {
        var fromMe = message.SenderUserId == me;
        var segments = MessageContent.Segments(message.Text);
        var map = segments.FirstOrDefault(x => x.Map is not null)?.Map;
        var link = segments.FirstOrDefault(x => x.Url is not null && x.Map is null);
        var attachment = message.Attachment;
        var kind = attachment?.KindOrType;
        return new MessageItem(
            message.Id,
            message.CreatedAt,
            IsChat: true,
            FromMe: fromMe,
            Title: fromMe ? "Vi" : message.SenderName is { Length: > 0 } name ? name : otherName ?? string.Empty,
            Text: message.Text,
            Meta: Short(message.CreatedAt) + (fromMe && message.ReadAt is not null ? " · pročitano" : string.Empty),
            Icon: string.Empty,
            IsCritical: false,
            IsWarning: false,
            IsOpen: false)
        {
            AttachmentKind = kind,
            AttachmentName = attachment?.Name,
            AttachmentInfo = attachment is null ? null : $"{(kind switch { "video" => "Video", "pdf" => "PDF", "image" => "Fotografija", _ => "Fajl" })} · {Size(attachment.SizeBytes)} · dodirnite za pregled",
            ImagePath = attachment is not null && kind == "image" ? MessageAttachmentCache.Cached(message.Id, attachment) : null,
            OpenAttachmentCommand = attachment is null ? null : new Command(() => SafeUi.Run(() => OpenAttachmentAsync(message))),
            MapTitle = map is null ? null : map.Place ?? "Lokacija",
            MapDetail = map is null ? null : map.PointText ?? "Google Maps · dodirnite za otvaranje",
            OpenMapCommand = map is null ? null : new Command(() => SafeUi.Run(() => Launcher.Default.OpenAsync(new Uri(map.Url)))),
            LinkText = link?.Label,
            OpenLinkCommand = link?.Url is { } url ? new Command(() => SafeUi.Run(() => Launcher.Default.OpenAsync(new Uri(url)))) : null,
        };
    }

    private static string Size(long bytes) => bytes >= 1024 * 1024
        ? (bytes / 1048576d).ToString("0.0", CultureInfo.GetCultureInfo("sr-Latn-RS")) + " MB"
        : Math.Max(1, bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KB";

    private static ChatThreadItem ToThreadItem(ChatThread thread)
        => new(
            thread.DriverId,
            thread.DriverName,
            thread.LastText is { Length: > 0 } text ? (thread.LastFromDriver ? text : $"Dispečing: {text}") : string.Empty,
            thread.LastAt is { } at ? Short(at) : string.Empty,
            thread.Unread);

    // Dispatch's view of the older chat: dispatch's messages on the right, the driver's on the left.
    private static MessageItem ToDispatchHistoryItem(ChatMessage message, string driverName)
        => new(
            message.Id,
            message.CreatedAt,
            IsChat: true,
            FromMe: !message.FromDriver,
            Title: message.FromDriver ? driverName : message.SenderName is { Length: > 0 } name ? name : "Dispečer",
            Text: message.Text,
            Meta: Short(message.CreatedAt) + (!message.FromDriver && message.ReadAt is not null ? " · pročitano" : string.Empty),
            Icon: string.Empty,
            IsCritical: false,
            IsWarning: false,
            IsOpen: false);

    // The driver's view of the older chat: his messages on the right.
    private static MessageItem ToDriverHistoryItem(ChatMessage message)
        => new(
            message.Id,
            message.CreatedAt,
            IsChat: true,
            FromMe: message.FromDriver,
            Title: message.FromDriver ? "Vi" : message.SenderName is { Length: > 0 } name ? name : "Dispečer",
            Text: message.Text,
            Meta: Short(message.CreatedAt) + (message.FromDriver && message.ReadAt is not null ? " · pročitano" : string.Empty),
            Icon: string.Empty,
            IsCritical: false,
            IsWarning: false,
            IsOpen: false);

    private static MessageItem ToItem(DriverMessage message)
    {
        var title = message.Kind switch
        {
            "route" => "Ruta od dispečera",
            "incident" => "Vaša prijava incidenta",
            _ => message.Type switch
            {
                "Delay" => "Kašnjenje",
                "Border" => "Granica",
                "Restriction" => "Ograničenje na ruti",
                "OffRoute" => "Skretanje sa rute",
                "Incident" => "Incident",
                "Compliance" => "Dokumenti",
                "Ban" or "TruckBan" => "Zabrana vožnje",
                _ => "Obaveštenje",
            },
        };

        var status = message.Status switch
        {
            "Open" => "otvoreno",
            "Acknowledged" => "primljeno",
            "Resolved" => "rešeno",
            "Pending" or "Sent" => "čeka odgovor",
            "Accepted" => "prihvaćeno",
            "Rejected" => "odbijeno",
            _ => message.Status?.ToLowerInvariant() ?? string.Empty,
        };

        var meta = string.Join(" · ", new[]
        {
            Short(message.CreatedAt),
            message.TripNumber is { Length: > 0 } trip ? $"tura {trip}" : null,
            status,
        }.Where(part => !string.IsNullOrEmpty(part)));

        var icon = message.Kind switch
        {
            "route" => "ic_tab_trip.svg",
            "incident" => "ic_ban.svg",
            _ => "ic_tab_messages.svg",
        };

        return new MessageItem(
            message.Id,
            message.CreatedAt,
            IsChat: false,
            FromMe: false,
            title,
            message.Text,
            meta,
            icon,
            message.Severity is "Critical",
            message.Severity is "Warning",
            message.Status is "Open" or "Pending" or "Sent");
    }
}
