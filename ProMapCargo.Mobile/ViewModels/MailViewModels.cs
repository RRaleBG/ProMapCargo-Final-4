using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Text;
using System.Windows.Input;
using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile.ViewModels;

/// <summary>One row of the mail list.</summary>
public sealed class MailRow(MailListEntry entry, bool showRecipient)
{
    private static readonly CultureInfo Sr = CultureInfo.GetCultureInfo("sr-Latn-RS");

    public MailListEntry Entry { get; } = entry;
    public Guid Id => Entry.Id;
    public string Who => showRecipient
        ? "Za: " + Entry.To
        : string.IsNullOrWhiteSpace(Entry.FromName) ? Entry.FromAddress : Entry.FromName;
    public string Subject => string.IsNullOrWhiteSpace(Entry.Subject) ? "(bez naslova)" : Entry.Subject;
    public string Snippet => Entry.Snippet;
    public bool IsUnread => !Entry.Seen;
    public bool IsFlagged => Entry.Flagged;
    public bool HasAttachments => Entry.HasAttachments;

    public string DateText
    {
        get
        {
            var local = Entry.Date.ToLocalTime();
            return local.Date == DateTime.Today ? local.ToString("HH:mm", Sr)
                : local.Year == DateTime.Today.Year ? local.ToString("d. MMM", Sr)
                : local.ToString("dd.MM.yyyy.", Sr);
        }
    }
}

/// <summary>Mail: folders of the connected accounts, the list, search, more on scroll.</summary>
public sealed class MailViewModel : ViewModelBase
{
    public static readonly IReadOnlyList<(string Kind, string Name)> Folders =
        [("inbox", "Primljeno"), ("sent", "Poslato"), ("archive", "Arhiva"), ("trash", "Otpad")];

    private readonly ApiClient api;
    private IReadOnlyList<MailAccountInfo> accounts = [];
    private int accountIndex;
    private int folderIndex;
    private string search = string.Empty;
    private int page = 1;
    private int total;
    private bool isBusy;
    private bool isPullRefreshing;
    private string statusText = string.Empty;
    private string emptyText = string.Empty;

    public MailViewModel(ApiClient api)
    {
        this.api = api;
        RefreshCommand = new Command(() => SafeUi.Run(async () => { await LoadAsync(); IsPullRefreshing = false; }));
        SearchCommand = new Command(() => SafeUi.Run(() => LoadListAsync(reset: true)));
        LoadMoreCommand = new Command(() => SafeUi.Run(LoadMoreAsync));
    }

    public ObservableCollection<MailRow> Items { get; } = [];
    public ObservableCollection<string> AccountNames { get; } = [];
    public IReadOnlyList<string> FolderNames { get; } = Folders.Select(x => x.Name).ToList();

    public ICommand RefreshCommand { get; }
    public ICommand SearchCommand { get; }
    public ICommand LoadMoreCommand { get; }

    public bool HasAccounts => accounts.Count > 0;
    public bool ShowAccountPicker => accounts.Count > 1;

    public int AccountIndex
    {
        get => accountIndex;
        set
        {
            if (SetProperty(ref accountIndex, value < 0 ? 0 : value)) SafeUi.Run(() => LoadListAsync(reset: true));
        }
    }

    public int FolderIndex
    {
        get => folderIndex;
        set
        {
            if (SetProperty(ref folderIndex, value < 0 ? 0 : value)) SafeUi.Run(() => LoadListAsync(reset: true));
        }
    }

    public string Search
    {
        get => search;
        set => SetProperty(ref search, value ?? string.Empty);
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

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    public string EmptyText
    {
        get => emptyText;
        private set
        {
            if (SetProperty(ref emptyText, value)) RaisePropertyChanged(nameof(HasEmptyText));
        }
    }

    public bool HasEmptyText => !string.IsNullOrEmpty(EmptyText);

    private string FolderKind => Folders[Math.Clamp(folderIndex, 0, Folders.Count - 1)].Kind;

    /// <summary>Null = all accounts.</summary>
    private Guid? SelectedAccount => accounts.Count > 1 && accountIndex > 0 && accountIndex <= accounts.Count
        ? accounts[accountIndex - 1].Id
        : accounts.Count == 1 ? accounts[0].Id : null;

    public async Task LoadAsync()
    {
        try
        {
            var loaded = await api.GetMailAccountsAsync(CancellationToken.None);
            accounts = loaded;
            AccountNames.Clear();
            if (loaded.Count > 1) AccountNames.Add("Svi nalozi");
            foreach (var account in loaded) AccountNames.Add(account.Address);
            if (accountIndex >= AccountNames.Count) accountIndex = 0;
            RaisePropertyChanged(nameof(AccountIndex));
            RaisePropertyChanged(nameof(HasAccounts));
            RaisePropertyChanged(nameof(ShowAccountPicker));
        }
        catch (Exception ex)
        {
            StatusText = ApiClient.DescribeError(ex);
            return;
        }

        if (accounts.Count == 0)
        {
            Items.Clear();
            StatusText = string.Empty;
            EmptyText = "Nema povezanog mail naloga. Povežite ga na webu: Moj nalog → Mail nalozi.";
            return;
        }

        await LoadListAsync(reset: true);
    }

    private async Task LoadListAsync(bool reset)
    {
        if (IsBusy || accounts.Count == 0) return;
        IsBusy = true;
        try
        {
            var wanted = reset ? 1 : page + 1;
            var result = await api.GetMailListAsync(SelectedAccount, FolderKind, Search, wanted, CancellationToken.None);
            if (result is null) return;
            if (reset) Items.Clear();
            var showRecipient = FolderKind == "sent";
            foreach (var entry in result.Items) Items.Add(new MailRow(entry, showRecipient));
            page = result.Page;
            total = result.Total;
            var unread = accounts.Where(a => SelectedAccount is null || a.Id == SelectedAccount)
                .Sum(a => a.Folders.FirstOrDefault(f => f.Kind == FolderKind)?.Unread ?? 0);
            StatusText = unread > 0 ? $"{total} mailova · {unread} nepročitano" : $"{total} mailova";
            var problem = accounts.FirstOrDefault(a => a.Paused || !string.IsNullOrEmpty(a.LastError));
            if (problem is not null) StatusText += $" · {problem.Address}: {(problem.Paused ? "zaustavljen" : problem.LastError)}";
            EmptyText = Items.Count == 0 ? (string.IsNullOrWhiteSpace(Search) ? "Ovde nema mailova." : "Ništa nije pronađeno.") : string.Empty;
        }
        catch (Exception ex)
        {
            StatusText = ApiClient.DescribeError(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Task LoadMoreAsync() => Items.Count < total ? LoadListAsync(reset: false) : Task.CompletedTask;
}

/// <summary>One mail: header, attachments, the body (shown without scripts), the actions.</summary>
public sealed class MailReadViewModel(ApiClient api) : ViewModelBase
{
    private static readonly CultureInfo Sr = CultureInfo.GetCultureInfo("sr-Latn-RS");
    private MailMessageDetail? message;
    private HtmlWebViewSource? body;
    private bool showImages;
    private bool isBusy;
    private string statusText = string.Empty;

    public MailMessageDetail? Message => message;
    public string Subject => message is null ? string.Empty : string.IsNullOrWhiteSpace(message.Subject) ? "(bez naslova)" : message.Subject;
    public string FromText => message is null ? string.Empty
        : string.IsNullOrWhiteSpace(message.FromName) ? message.FromAddress : $"{message.FromName} <{message.FromAddress}>";
    public string ToText => message is null ? string.Empty
        : "Za: " + message.To + (string.IsNullOrWhiteSpace(message.Cc) ? string.Empty : " · Cc: " + message.Cc);
    public string DateText => message?.Date.ToLocalTime().ToString("d. MMMM yyyy. HH:mm", Sr) ?? string.Empty;
    public bool IsFlagged => message?.Flagged == true;
    public string FlagText => IsFlagged ? "★ Označeno" : "☆ Označi";
    public bool ShowImagesBar => message?.HasRemoteImages == true && !showImages;
    public IReadOnlyList<MailAttachmentInfo> Attachments => message?.Attachments.Where(a => string.IsNullOrEmpty(a.ContentId)).ToList() ?? [];
    public bool HasAttachments => Attachments.Count > 0;

    public HtmlWebViewSource? Body
    {
        get => body;
        private set => SetProperty(ref body, value);
    }

    public bool IsBusy
    {
        get => isBusy;
        private set => SetProperty(ref isBusy, value);
    }

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    public async Task LoadAsync(Guid id)
    {
        IsBusy = true;
        try
        {
            message = await api.GetMailMessageAsync(id, CancellationToken.None);
            showImages = false;
            RaiseAll();
            StatusText = message?.BodyError ?? string.Empty;
            await LoadBodyAsync();
        }
        catch (Exception ex)
        {
            StatusText = ApiClient.DescribeError(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ShowImagesAsync()
    {
        showImages = true;
        RaisePropertyChanged(nameof(ShowImagesBar));
        await LoadBodyAsync();
    }

    private async Task LoadBodyAsync()
    {
        if (message is null) return;
        var html = await api.GetMailBodyAsync(message.Id, showImages, CancellationToken.None);
        Body = new HtmlWebViewSource { Html = html };
    }

    public async Task ToggleFlagAsync()
    {
        if (message is null) return;
        var flagged = !message.Flagged;
        await api.SetMailFlagsAsync(message.Id, null, flagged, CancellationToken.None);
        message = message with { Flagged = flagged };
        RaisePropertyChanged(nameof(IsFlagged));
        RaisePropertyChanged(nameof(FlagText));
    }

    public async Task MarkUnreadAsync()
    {
        if (message is null) return;
        await api.SetMailFlagsAsync(message.Id, false, null, CancellationToken.None);
    }

    public async Task MoveAsync(string target)
    {
        if (message is null) return;
        await api.MoveMailAsync(message.Id, target, CancellationToken.None);
    }

    public async Task OpenAttachmentAsync(MailAttachmentInfo attachment)
    {
        if (message is null) return;
        var folder = Path.Combine(FileSystem.CacheDirectory, "mail", message.Id.ToString("N"));
        Directory.CreateDirectory(folder);
        var name = string.Concat(attachment.FileName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var path = Path.Combine(folder, string.IsNullOrWhiteSpace(name) ? $"prilog-{attachment.Index}" : name);
        StatusText = "Preuzimam " + attachment.FileName + "…";
        await api.DownloadMailAttachmentAsync(message.Id, attachment.Index, path, CancellationToken.None);
        StatusText = string.Empty;
        await Launcher.Default.OpenAsync(new OpenFileRequest(attachment.FileName, new ReadOnlyFile(path, attachment.ContentType)));
    }

    private void RaiseAll()
    {
        foreach (var name in new[] { nameof(Message), nameof(Subject), nameof(FromText), nameof(ToText), nameof(DateText),
                     nameof(IsFlagged), nameof(FlagText), nameof(ShowImagesBar), nameof(Attachments), nameof(HasAttachments) })
        {
            RaisePropertyChanged(name);
        }
    }
}

/// <summary>New mail, reply, reply to all, forward. The account's signature is added by the server.</summary>
public sealed class MailComposeViewModel(ApiClient api) : ViewModelBase
{
    private IReadOnlyList<MailAccountInfo> accounts = [];
    private int accountIndex;
    private string to = string.Empty;
    private string cc = string.Empty;
    private string subject = string.Empty;
    private string text = string.Empty;
    private bool useTemplate;
    private bool isBusy;
    private string statusText = string.Empty;
    private string title = "Nov mail";
    private Guid? inReplyToId;
    private string? quote;

    public ObservableCollection<string> AccountNames { get; } = [];
    public ObservableCollection<MailOutgoingFile> Files { get; } = [];

    public int AccountIndex
    {
        get => accountIndex;
        set
        {
            if (SetProperty(ref accountIndex, value < 0 ? 0 : value) && accountIndex < accounts.Count)
            {
                UseTemplate = accounts[accountIndex].UseTemplate;
            }
        }
    }

    public string To { get => to; set => SetProperty(ref to, value ?? string.Empty); }
    public string Cc { get => cc; set => SetProperty(ref cc, value ?? string.Empty); }
    public string Subject { get => subject; set => SetProperty(ref subject, value ?? string.Empty); }
    public string Text { get => text; set => SetProperty(ref text, value ?? string.Empty); }
    public bool UseTemplate { get => useTemplate; set => SetProperty(ref useTemplate, value); }
    public string Title { get => title; private set => SetProperty(ref title, value); }
    public string QuoteText => quote ?? string.Empty;
    public bool HasQuote => !string.IsNullOrWhiteSpace(quote);

    public bool IsBusy
    {
        get => isBusy;
        private set => SetProperty(ref isBusy, value);
    }

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    /// <param name="mode">new, reply, replyall, forward.</param>
    public async Task LoadAsync(string mode, Guid? messageId)
    {
        IsBusy = true;
        try
        {
            accounts = await api.GetMailAccountsAsync(CancellationToken.None);
            AccountNames.Clear();
            foreach (var account in accounts) AccountNames.Add(account.Address);
            var index = Math.Max(0, accounts.ToList().FindIndex(a => a.IsDefault));
            MailMessageDetail? original = messageId is Guid id ? await api.GetMailMessageAsync(id, CancellationToken.None) : null;
            if (original is not null)
            {
                var own = accounts.ToList().FindIndex(a => a.Id == original.AccountId);
                if (own >= 0) index = own;
            }

            accountIndex = -1;
            AccountIndex = index;
            if (accounts.Count == 0)
            {
                StatusText = "Nema povezanog mail naloga. Povežite ga na webu: Moj nalog → Mail nalozi.";
                return;
            }

            if (original is null) return;
            var ownAddress = accounts[AccountIndex].Address;
            var originalSubject = original.Subject ?? string.Empty;
            switch (mode)
            {
                case "reply":
                case "replyall":
                    Title = mode == "reply" ? "Odgovor" : "Odgovor svima";
                    inReplyToId = original.Id;
                    To = original.FromAddress;
                    if (mode == "replyall")
                    {
                        var others = Split(original.To).Concat(Split(original.Cc))
                            .Where(a => !a.Equals(ownAddress, StringComparison.OrdinalIgnoreCase) && !a.Equals(original.FromAddress, StringComparison.OrdinalIgnoreCase))
                            .Distinct(StringComparer.OrdinalIgnoreCase);
                        Cc = string.Join(", ", others);
                    }

                    Subject = originalSubject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? originalSubject : "Re: " + originalSubject;
                    break;
                case "forward":
                    Title = "Prosledi";
                    Subject = originalSubject.StartsWith("Fwd:", StringComparison.OrdinalIgnoreCase) ? originalSubject : "Fwd: " + originalSubject;
                    break;
            }

            quote = original.QuoteText;
            RaisePropertyChanged(nameof(QuoteText));
            RaisePropertyChanged(nameof(HasQuote));
        }
        catch (Exception ex)
        {
            StatusText = ApiClient.DescribeError(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void AddFiles(IEnumerable<FileResult> picked)
    {
        foreach (var file in picked)
        {
            Files.Add(new MailOutgoingFile(file.FileName, file.ContentType ?? "application/octet-stream", file.OpenReadAsync));
        }
    }

    public void RemoveFile(MailOutgoingFile file) => Files.Remove(file);

    /// <summary>True when sent; the message is in StatusText either way.</summary>
    public async Task<bool> SendAsync()
    {
        if (IsBusy) return false;
        if (accounts.Count == 0 || AccountIndex >= accounts.Count)
        {
            StatusText = "Nema mail naloga za slanje.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(To))
        {
            StatusText = "Unesite primaoca.";
            return false;
        }

        IsBusy = true;
        StatusText = "Šaljem…";
        try
        {
            StatusText = await api.SendMailAsync(accounts[AccountIndex].Id, To.Trim(), string.IsNullOrWhiteSpace(Cc) ? null : Cc.Trim(),
                Subject.Trim(), BuildHtml(), UseTemplate, inReplyToId, Files.ToList(), CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            StatusText = ApiClient.DescribeError(ex);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private string BuildHtml()
    {
        var html = new StringBuilder("<div>")
            .Append(WebUtility.HtmlEncode(Text.TrimEnd()).Replace("\r\n", "\n").Replace("\n", "<br>"))
            .Append("</div>");
        if (HasQuote)
        {
            html.Append("<br><blockquote style=\"margin:0 0 0 8px;padding-left:10px;border-left:3px solid #cbd5e1;color:#475569\">")
                .Append(WebUtility.HtmlEncode(quote!.Trim()).Replace("\r\n", "\n").Replace("\n", "<br>"))
                .Append("</blockquote>");
        }

        return html.ToString();
    }

    private static IEnumerable<string> Split(string? list)
        => (list ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.Contains('<') && x.EndsWith('>') ? x[(x.LastIndexOf('<') + 1)..^1] : x)
            .Where(x => x.Contains('@'));
}
