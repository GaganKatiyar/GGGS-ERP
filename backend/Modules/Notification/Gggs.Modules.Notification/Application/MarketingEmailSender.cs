using System.Net.Mail;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Notification.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Gggs.Modules.Notification.Application;

/// <summary>
/// Marketing email through the Marketing sender: its own connection, else the default sender's, else
/// the system's. The campaign writes the whole message, so no band or signature is added here.
/// </summary>
internal sealed class MarketingEmailSender(
    EmailSenderResolver senders,
    IOrganisationMessageSender messageSender,
    INotificationChannel channel,
    ILogger<MarketingEmailSender> logger) : IMarketingEmailSender
{
    public async Task<MarketingSender> SenderAsync(CancellationToken cancellationToken = default)
    {
        ResolvedSender from = await senders.ResolveAsync(EmailModules.MarketingKey, cancellationToken);
        EmailConnections connections = await messageSender.EmailConnectionsAsync(cancellationToken);
        HashSet<Guid> usable = [.. connections.Options.Where(option => option.IsActive).Select(option => option.Id)];
        Guid? chosen = from.ConnectionId ?? connections.RouteConnectionId;
        bool delivers = (chosen is { } id && usable.Contains(id)) || channel.Delivers;
        return new MarketingSender(from.FromName, from.FromAddress, from.ReplyTo, delivers, from.IsPaused);
    }

    public async Task<MarketingSendResult> SendAsync(MarketingEmail email, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        ResolvedSender from = await senders.ResolveAsync(EmailModules.MarketingKey, cancellationToken);
        var outgoing = new OutgoingEmail(email.To, email.Subject, email.TextBody, email.HtmlBody, from.FromName, from.FromAddress, from.ReplyTo);
        try
        {
            if (await messageSender.SendEmailAsync(outgoing, from.ConnectionId, cancellationToken) is { } own)
            {
                return own.Succeeded
                    ? new MarketingSendResult(MarketingSendOutcome.Sent, $"Sent through {own.ConnectionName}.")
                    : new MarketingSendResult(MarketingSendOutcome.Failed, own.Message);
            }

            await channel.SendAsync(OutboundMessage.From(outgoing), cancellationToken);
            return channel.Delivers
                ? new MarketingSendResult(MarketingSendOutcome.Sent, "Sent through the system's sender.")
                : new MarketingSendResult(MarketingSendOutcome.NotSent, "No mail connection is set up, so the email was written to the server log and not sent.");
        }
        catch (SmtpFailedRecipientException exception) when (exception.StatusCode is SmtpStatusCode.MailboxUnavailable or SmtpStatusCode.MailboxNameNotAllowed)
        {
            return new MarketingSendResult(MarketingSendOutcome.Rejected, "The mail server says this mailbox does not exist.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "A marketing email via {Channel} failed.", channel.Name);
            return new MarketingSendResult(MarketingSendOutcome.Failed, exception.Message);
        }
    }
}
