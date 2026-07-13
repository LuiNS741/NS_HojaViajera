namespace NS_ERP.Services
{
    public class EmailMessage
    {
        public string To { get; set; } = string.Empty;
        public string? Cc { get; set; }
        public string? Bcc { get; set; }

        public string Subject { get; set; } = string.Empty;
        public string HtmlBody { get; set; } = string.Empty;
        public string? TextBody { get; set; }

        public bool IsHighPriority { get; set; }
    }

    public interface IEmailSender
    {
        Task<(bool Exitoso, string? Error)> SendAsync(
            EmailMessage message,
            CancellationToken cancellationToken = default);
    }
}