using PaperFlow.Services.Enums;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class DashboardPeriodoValidatorTests
{
    private readonly DashboardPeriodoValidator _validador = new();

    [Theory]
    [InlineData(DashboardPeriodo.Hoje)]
    [InlineData(DashboardPeriodo.SemanaAtual)]
    [InlineData(DashboardPeriodo.EsteMes)]
    [InlineData(DashboardPeriodo.MesAnterior)]
    [InlineData(DashboardPeriodo.Ultimos3Meses)]
    [InlineData(DashboardPeriodo.Ultimos6Meses)]
    [InlineData(DashboardPeriodo.AnoAtual)]
    public void Validate_PeriodoNaoPersonalizado_DeveRetornarSemErros(DashboardPeriodo periodo)
    {
        var erros = _validador.Validate(periodo);

        Assert.False(erros.HasErrors);
        Assert.Null(DashboardPeriodoValidator.ObterPrimeiraMensagem(erros));
    }

    [Fact]
    public void Validate_PersonalizadoSemDatas_DeveMarcarAmbosOsCamposComMensagemCanonica()
    {
        var erros = _validador.Validate(DashboardPeriodo.Personalizado);

        Assert.True(erros.HasErrors);
        Assert.Equal(2, erros.Count);
        Assert.Equal(
            new[] { DashboardPeriodoValidator.MensagemDatasObrigatorias },
            erros[DashboardPeriodoValidator.CampoDataInicial]);
        Assert.Equal(
            new[] { DashboardPeriodoValidator.MensagemDatasObrigatorias },
            erros[DashboardPeriodoValidator.CampoDataFinal]);
        Assert.Equal(
            DashboardPeriodoValidator.MensagemDatasObrigatorias,
            DashboardPeriodoValidator.ObterPrimeiraMensagem(erros));
    }

    [Fact]
    public void Validate_PersonalizadoSemDataFinal_DeveMarcarApenasDataFinal()
    {
        var erros = _validador.Validate(DashboardPeriodo.Personalizado, new DateTime(2026, 11, 1));

        var erro = Assert.Single(erros);
        Assert.Equal(DashboardPeriodoValidator.CampoDataFinal, erro.Key);
        Assert.Equal(
            new[] { DashboardPeriodoValidator.MensagemDatasObrigatorias },
            erro.Value);
    }

    [Fact]
    public void Validate_PersonalizadoComDatasInvertidas_DeveMarcarDataInicial()
    {
        var erros = _validador.Validate(
            DashboardPeriodo.Personalizado,
            new DateTime(2026, 11, 20),
            new DateTime(2026, 11, 19));

        var erro = Assert.Single(erros);
        Assert.Equal(DashboardPeriodoValidator.CampoDataInicial, erro.Key);
        Assert.Equal(
            new[] { DashboardPeriodoValidator.MensagemIntervaloInvertido },
            erro.Value);
    }

    [Fact]
    public void Validate_PersonalizadoComHorasInvertidasNoMesmoDia_DeveRetornarSemErros()
    {
        var erros = _validador.Validate(
            DashboardPeriodo.Personalizado,
            new DateTime(2026, 11, 19, 23, 59, 59),
            new DateTime(2026, 11, 19, 0, 0, 0));

        Assert.False(erros.HasErrors);
        Assert.Null(DashboardPeriodoValidator.ObterPrimeiraMensagem(erros));
    }
}
