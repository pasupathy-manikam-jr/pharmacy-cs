using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Pharmacy.Stock;

/// Laravel's mailer for the `Mail` config section: "log" writes the message to the log, "smtp" sends it.
public static class Mailer
{
    public static async Task Send(IServiceProvider services, MimeMessage message, CancellationToken cancellationToken = default)
    {
        var config = services.GetRequiredService<IConfiguration>().GetSection("Mail");
        if (message.From.Count == 0) message.From.Add(new MailboxAddress(config["FromName"], config["FromAddress"] ?? throw new InvalidOperationException("Mail:FromAddress is not set.")));

        switch (config["Mailer"])
        {
            case "log":
                services.GetRequiredService<ILoggerFactory>().CreateLogger("Pharmacy.Mail")
                    .LogInformation("Mail to {To}: {Subject}\n{Body}", message.To, message.Subject, message.TextBody);
                return;
            case "smtp":
                using (var smtp = new SmtpClient())
                {
                    await smtp.ConnectAsync(config["Host"] ?? throw new InvalidOperationException("Mail:Host is not set."), config.GetValue("Port", 587), SecureSocketOptions.Auto, cancellationToken);
                    if (config["Username"] is { Length: > 0 } username)
                        await smtp.AuthenticateAsync(username, config["Password"] ?? "", cancellationToken);
                    await smtp.SendAsync(new SendRequest(message), cancellationToken);
                    await smtp.DisconnectAsync(true, cancellationToken);
                }
                return;
            case var mailer:
                throw new InvalidOperationException($"Unsupported Mail:Mailer '{mailer}'.");
        }
    }
}
