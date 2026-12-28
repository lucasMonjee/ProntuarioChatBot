using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ProntuarioChatBot.Application.Abstractions;

namespace ProntuarioChatBot.Infrastructure.Services;

/// <summary>Envio por SMTP (configurável na tela de integrações). Sem SMTP, nada é enviado.</summary>
public sealed class SmtpEmailSender(IRuntimeSettings settings, IHostEnvironment env, ILogger<SmtpEmailSender> log)
    : IEmailSender
{
    public async Task<bool> SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        var smtp = await settings.GetSmtpAsync(ct);
        if (!smtp.IsConfigured)
        {
            log.LogWarning("SMTP não configurado: e-mail '{Subject}' não foi enviado.", subject);
            // Somente em desenvolvimento o conteúdo (que traz o link de redefinição) vai para o log.
            if (env.IsDevelopment()) log.LogInformation("[DEV] E-mail para {To}: {Body}", to, htmlBody);
            return false;
        }

        try
        {
            using var client = new SmtpClient(smtp.Host, smtp.Port) { EnableSsl = smtp.EnableSsl };
            if (!string.IsNullOrWhiteSpace(smtp.User))
                client.Credentials = new NetworkCredential(smtp.User, smtp.Password);
            using var message = new MailMessage(smtp.From, to, subject, htmlBody) { IsBodyHtml = true };
            await client.SendMailAsync(message, ct);
            return true;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Falha ao enviar e-mail '{Subject}'.", subject);
            return false;
        }
    }
}
