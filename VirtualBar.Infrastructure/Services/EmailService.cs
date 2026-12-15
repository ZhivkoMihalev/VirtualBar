using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;

namespace VirtualBar.Infrastructure.Services;

public sealed class EmailService(IOptions<EmailSettings> options) : IEmailService
{
    private readonly EmailSettings _settings = options.Value;

    internal static string NormalizeLanguage(string? language) =>
        language == "en" ? "en" : "bg";

    /// <summary>The logo every email shows at its top, served with the site's files (#251).</summary>
    internal const string LogoPath = "/brand/caskly-email-logo.png";

    internal static string GetSubject(string lang) =>
        lang == "en" ? "caskly.bar — Password Reset" : "caskly.bar — Нулиране на парола";

    internal static string GetConfirmationSubject(string lang) =>
        lang == "en" ? "caskly.bar — Confirm your email" : "caskly.bar — Потвърди имейла си";

    /// <summary>
    /// The logo's absolute address: a mail client loads it from the site (<c>Email:FrontendBaseUrl</c>), and shows no
    /// SVG, hence a PNG.
    /// </summary>
    internal string LogoUrl => _settings.FrontendBaseUrl.TrimEnd('/') + LogoPath;

    public async Task SendPasswordResetAsync(string toEmail, string resetLink, string language, CancellationToken cancellationToken)
    {
        var lang = NormalizeLanguage(language);
        var htmlBody = await RenderTemplateAsync(
            $"VirtualBar.Infrastructure.EmailTemplates.reset-password.{lang}.html",
            ("{{resetLink}}", resetLink),
            LogoUrl,
            cancellationToken);

        await SendAsync(toEmail, GetSubject(lang), htmlBody, cancellationToken);
    }

    public async Task SendEmailConfirmationAsync(string toEmail, string confirmationLink, string language, CancellationToken cancellationToken)
    {
        var lang = NormalizeLanguage(language);
        var htmlBody = await RenderTemplateAsync(
            $"VirtualBar.Infrastructure.EmailTemplates.confirm-email.{lang}.html",
            ("{{confirmationLink}}", confirmationLink),
            LogoUrl,
            cancellationToken);

        await SendAsync(toEmail, GetConfirmationSubject(lang), htmlBody, cancellationToken);
    }

    private static async Task<string> RenderTemplateAsync(
        string resourceName,
        (string Placeholder, string Value) link,
        string logoUrl,
        CancellationToken cancellationToken)
    {
        var assembly = typeof(EmailService).Assembly;

        await using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Email template '{resourceName}' not found.");
        using var reader = new StreamReader(stream);
        var template = await reader.ReadToEndAsync(cancellationToken);

        return template
            .Replace(link.Placeholder, link.Value)
            .Replace("{{logoUrl}}", logoUrl)
            .Replace("{{year}}", DateTime.UtcNow.Year.ToString());
    }

    private async Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_settings.FromName, _settings.FromAddress));
        message.To.Add(MailboxAddress.Parse(toEmail));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        if (!string.IsNullOrWhiteSpace(_settings.PickupDirectory))
        {
            await WriteToPickupDirectoryAsync(message, _settings.PickupDirectory, cancellationToken);
            return;
        }

        using var client = new SmtpClient();
        await client.ConnectAsync(_settings.SmtpHost, _settings.SmtpPort, SecureSocketOptions.StartTls, cancellationToken);
        await client.AuthenticateAsync(_settings.Username, _settings.Password, cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    // The file gets its .eml name only once it is complete, so whoever reads the directory never sees half an email.
    private static async Task WriteToPickupDirectoryAsync(MimeMessage message, string directory, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var name = $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}";
        var partialPath = Path.Combine(directory, name + ".partial");

        await message.WriteToAsync(partialPath, cancellationToken);
        File.Move(partialPath, Path.Combine(directory, name + ".eml"));
    }
}
