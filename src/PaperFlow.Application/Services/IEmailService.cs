namespace PaperFlow.Services;

public interface IEmailService
{
    Task<ServiceResult> EnviarAsync(string destinatario, string assunto, string corpoHtml, CancellationToken cancellationToken = default);
}

public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 25;
    public bool UseSsl { get; set; }
    public bool UseStartTls { get; set; } = true;
    public string Usuario { get; set; } = string.Empty;
    public string Senha { get; set; } = string.Empty;
    public string Remetente { get; set; } = string.Empty;
    public string NomeRemetente { get; set; } = "PaperFlow";
    public int TimeoutSegundos { get; set; } = 30;
}
