using PaperFlow.Services;
using Radzen;

namespace PaperFlow.Tests;

public class AppNotificationServiceTests
{
    [Fact]
    public void Resultado_ComSucessoESemMensagem_DeveUsarMensagemPadraoDeSucesso()
    {
        var servico = CriarServico(out var notificacoes);

        servico.Resultado(ServiceResult.Ok());

        var mensagem = Assert.Single(notificacoes.Messages);
        Assert.Equal(NotificationSeverity.Success, mensagem.Severity);
        Assert.Equal("Sucesso", mensagem.Summary);
        Assert.Equal("Operação concluída com sucesso.", mensagem.Detail);
        Assert.Equal(5000d, Convert.ToDouble(mensagem.Duration));
        Assert.True(mensagem.ShowProgress);
        Assert.True(mensagem.CloseOnClick);
    }

    [Fact]
    public void Resultado_ComSucessoEMensagem_DeveUsarMensagemEResumoInformados()
    {
        var servico = CriarServico(out var notificacoes);

        servico.Resultado(ServiceResult.Ok("Salvo com sucesso."), "Operação");

        var mensagem = Assert.Single(notificacoes.Messages);
        Assert.Equal(NotificationSeverity.Success, mensagem.Severity);
        Assert.Equal("Operação", mensagem.Summary);
        Assert.Equal("Salvo com sucesso.", mensagem.Detail);
    }

    [Fact]
    public void Resultado_ComFalhaEErrosDeCampo_DeveNotificarApenasMensagemGeral()
    {
        var servico = CriarServico(out var notificacoes);
        var erros = new Dictionary<string, string[]>
        {
            ["Nome"] = new[] { "Erro por campo não exibido." }
        };

        servico.Resultado(ServiceResult.Fail("Revise os campos destacados.", erros));

        var mensagem = Assert.Single(notificacoes.Messages);
        Assert.Equal(NotificationSeverity.Error, mensagem.Severity);
        Assert.Equal("Erro", mensagem.Summary);
        Assert.Equal("Revise os campos destacados.", mensagem.Detail);
        Assert.DoesNotContain("Erro por campo não exibido.", mensagem.Detail);
    }

    [Fact]
    public void Resultado_ComFalhaEErrosSemMensagem_DeveUsarMensagemPadraoDeErros()
    {
        var servico = CriarServico(out var notificacoes);
        var erros = new Dictionary<string, string[]>
        {
            ["Nome"] = new[] { "Erro do campo." }
        };

        servico.Resultado(ServiceResult.Fail(null, erros));

        Assert.Equal("Revise os campos destacados.", Assert.Single(notificacoes.Messages).Detail);
    }

    [Fact]
    public void Resultado_ComFalhaSemErrosESemMensagem_DeveUsarMensagemPadraoDeFalha()
    {
        var servico = CriarServico(out var notificacoes);

        servico.Resultado(ServiceResult.Fail(null));

        Assert.Equal("Não foi possível concluir a operação.", Assert.Single(notificacoes.Messages).Detail);
    }

    private static AppNotificationService CriarServico(out NotificationService notificacoes)
    {
        notificacoes = new NotificationService();
        return new AppNotificationService(notificacoes);
    }
}
