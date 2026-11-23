using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using PaperFlow.Services;

namespace PaperFlow.Services;

public sealed class SmtpEmailService : IEmailService
{
    private readonly EmailOptions _options;

    public SmtpEmailService(IOptions<EmailOptions> options) => _options = options.Value;

    public async Task<ServiceResult> EnviarAsync(
        string destinatario,
        string assunto,
        string corpoHtml,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Host) || string.IsNullOrWhiteSpace(_options.Remetente))
        {
            return ServiceResult.Fail("smtp não configurado.");
        }

        if (string.IsNullOrWhiteSpace(destinatario))
        {
            return ServiceResult.Fail("Destinatário do e-mail não informado.");
        }

        try
        {
            var mensagem = new MimeMessage();
            mensagem.From.Add(new MailboxAddress(_options.NomeRemetente, _options.Remetente));
            mensagem.To.Add(MailboxAddress.Parse(destinatario));
            mensagem.Subject = assunto ?? string.Empty;
            mensagem.Body = new BodyBuilder { HtmlBody = corpoHtml }.ToMessageBody();

            var opcoesSocket = _options.UseSsl
                ? SecureSocketOptions.SslOnConnect
                : _options.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None;

            using var cliente = new SmtpClient();
            cliente.Timeout = Math.Max(1, _options.TimeoutSegundos) * 1000;
            await cliente.ConnectAsync(_options.Host, _options.Port, opcoesSocket, cancellationToken);

            if (!string.IsNullOrWhiteSpace(_options.Usuario))
            {
                await cliente.AuthenticateAsync(_options.Usuario, _options.Senha ?? string.Empty, cancellationToken);
            }

            await cliente.SendAsync(mensagem, cancellationToken);
            await cliente.DisconnectAsync(true, cancellationToken);
            return ServiceResult.Ok("E-mail enviado com sucesso.");
        }
        catch (Exception ex)
        {
            return ServiceResult.Fail($"Não foi possível enviar o e-mail: {ex.Message}");
        }
    }
}
