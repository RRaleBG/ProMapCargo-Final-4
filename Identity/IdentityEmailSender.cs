namespace ProMapCargo.Api.Identity;

/// <summary>
/// Delivery channel for Identity generated links (password reset, email confirmation).
/// </summary>
public interface IIdentityEmailSender
{
    /// <summary>False while no e-mail provider is configured: then nothing can be delivered.</summary>
    bool CanSend { get; }

    Task SendPasswordResetLinkAsync(string email, string resetLink, CancellationToken cancellationToken = default);

    Task SendEmailConfirmationLinkAsync(string email, string confirmationLink, CancellationToken cancellationToken = default);
}

/// <summary>
/// Used until an SMTP/transactional provider is configured: delivers nothing. The links carry
/// a password reset token, so they are never written to the log (S8); without e-mail an
/// administrator sets a new password on Korisnici i pristup, and the page says so.
/// </summary>
public sealed class LoggingIdentityEmailSender(ILogger<LoggingIdentityEmailSender> logger) : IIdentityEmailSender
{
    public bool CanSend => false;

    public Task SendPasswordResetLinkAsync(string email, string resetLink, CancellationToken cancellationToken = default)
    {
        logger.LogInformation("Password reset requested, no e-mail provider configured: an administrator sets the new password.");
        return Task.CompletedTask;
    }

    public Task SendEmailConfirmationLinkAsync(string email, string confirmationLink, CancellationToken cancellationToken = default)
    {
        logger.LogInformation("E-mail confirmation requested, no e-mail provider configured.");
        return Task.CompletedTask;
    }
}
