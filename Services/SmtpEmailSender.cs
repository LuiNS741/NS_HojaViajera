using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Mail;

namespace NS_ERP.Services
{
    public class SmtpEmailSender : IEmailSender
    {
        private readonly EmailOptions _options;
        private readonly ILogger<SmtpEmailSender> _logger;

        public SmtpEmailSender(
            IOptions<EmailOptions> options,
            ILogger<SmtpEmailSender> logger)
        {
            _options = options.Value;
            _logger = logger;
        }

        public async Task<(bool Exitoso, string? Error)> SendAsync(
            EmailMessage message,
            CancellationToken cancellationToken = default)
        {
            var destinatariosFinales = message.To;

            if (_options.ModoPrueba && !string.IsNullOrWhiteSpace(_options.CorreoPrueba))
            {
                destinatariosFinales = _options.CorreoPrueba;
                message.Subject = $"[MODO PRUEBA] {message.Subject}";
                message.HtmlBody =
                    $@"
                    <div style='padding:12px;border:1px solid #f59e0b;background:#fffbeb;margin-bottom:14px;font-family:Arial'>
                        <b>Modo prueba activo.</b><br>
                        Destinatarios originales: {WebUtility.HtmlEncode(message.To)}<br>
                        CC original: {WebUtility.HtmlEncode(message.Cc ?? "")}<br>
                        BCC original: {WebUtility.HtmlEncode(message.Bcc ?? "")}
                    </div>
                    {message.HtmlBody}";
            }

            if (!_options.Enabled)
            {
                _logger.LogInformation(
                    "Correo deshabilitado. Para={To}. Asunto={Subject}",
                    destinatariosFinales,
                    message.Subject);

                return (true, null);
            }

            if (string.IsNullOrWhiteSpace(_options.Host) ||
                string.IsNullOrWhiteSpace(_options.FromEmail))
            {
                return (false, "Configuración SMTP incompleta. Revise la sección Email en appsettings.json.");
            }

            try
            {
                using var smtp = new SmtpClient(_options.Host, _options.Port)
                {
                    EnableSsl = _options.EnableSsl
                };

                if (!string.IsNullOrWhiteSpace(_options.Username))
                {
                    smtp.Credentials = new NetworkCredential(
                        _options.Username,
                        _options.Password);
                }

                using var mail = new MailMessage
                {
                    From = new MailAddress(_options.FromEmail, _options.FromName),
                    Subject = message.Subject,
                    Body = message.HtmlBody,
                    IsBodyHtml = true,
                    Priority = message.IsHighPriority ? MailPriority.High : MailPriority.Normal
                };

                AgregarDestinatarios(mail.To, destinatariosFinales);

                if (!_options.ModoPrueba)
                {
                    AgregarDestinatarios(mail.CC, message.Cc);
                    AgregarDestinatarios(mail.Bcc, message.Bcc);
                }

                await smtp.SendMailAsync(mail, cancellationToken);

                _logger.LogInformation(
                    "Correo enviado. Para={To}. Asunto={Subject}",
                    destinatariosFinales,
                    message.Subject);

                return (true, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error enviando correo. Para={To}. Asunto={Subject}",
                    destinatariosFinales,
                    message.Subject);

                return (false, ex.Message);
            }
        }

        private static void AgregarDestinatarios(
            MailAddressCollection collection,
            string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return;

            var correos = raw
                .Split(';', ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(x => x.Contains('@'))
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var correo in correos)
            {
                collection.Add(correo);
            }
        }
    }
}