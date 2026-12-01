using PaperFlow.Services;

namespace PaperFlow.Tests;

public class ServiceResultTests
{
    [Fact]
    public void Ok_SemMensagem_DeveMarcarSucessoComMensagemNulaEErrosVazios()
    {
        var resultado = ServiceResult.Ok();

        Assert.True(resultado.Success);
        Assert.Null(resultado.Message);
        Assert.NotNull(resultado.Errors);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public void Ok_ComMensagem_DevePreservarMensagem()
    {
        var resultado = ServiceResult.Ok("Operação concluída.");

        Assert.True(resultado.Success);
        Assert.Equal("Operação concluída.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public void Fail_SemErros_DeveMarcarFalhaComDicionarioVazio()
    {
        var resultado = ServiceResult.Fail("Falha.");

        Assert.False(resultado.Success);
        Assert.Equal("Falha.", resultado.Message);
        Assert.NotNull(resultado.Errors);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public void Fail_ComErros_DeveManterMensagemEReferenciaDoDicionario()
    {
        var erros = new Dictionary<string, string[]>
        {
            ["Campo"] = new[] { "Erro do campo." }
        };

        var resultado = ServiceResult.Fail("Revise os campos destacados.", erros);

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Same(erros, resultado.Errors);
    }

    [Fact]
    public void Fail_SemMensagem_DeveManterMensagemNula()
    {
        var resultado = ServiceResult.Fail(null);

        Assert.False(resultado.Success);
        Assert.Null(resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FromApi_DevePreservarSucessoEMensagemInformados(bool sucesso)
    {
        var resultado = ServiceResult.FromApi(sucesso, "Mensagem da API.");

        Assert.Equal(sucesso, resultado.Success);
        Assert.Equal("Mensagem da API.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public void FromApi_ComErros_DeveManterReferenciaDoDicionario()
    {
        var erros = new Dictionary<string, string[]>
        {
            ["Campo"] = new[] { "Erro da API." }
        };

        var resultado = ServiceResult.FromApi(false, "Falha da API.", erros);

        Assert.Same(erros, resultado.Errors);
    }

    [Fact]
    public void ServiceResultGenerico_Ok_DevePreservarValor()
    {
        var resultado = ServiceResult<int>.Ok(42, "Valor obtido.");

        Assert.True(resultado.Success);
        Assert.Equal(42, resultado.Value);
        Assert.Equal("Valor obtido.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public void ServiceResultGenerico_Fail_DeveManterValorPadraoEErros()
    {
        var erros = new Dictionary<string, string[]>
        {
            ["Campo"] = new[] { "Erro do campo." }
        };

        var resultado = ServiceResult<int>.Fail("Falha.", erros);

        Assert.False(resultado.Success);
        Assert.Equal(0, resultado.Value);
        Assert.Same(erros, resultado.Errors);
    }

    [Fact]
    public void ServiceResultGenerico_FromApi_DevePreservarValorSucessoEMensagem()
    {
        var resultado = ServiceResult<string>.FromApi(true, "valor", "Mensagem.", null);

        Assert.True(resultado.Success);
        Assert.Equal("valor", resultado.Value);
        Assert.Equal("Mensagem.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public void PaperFlowTime_FusoHorario_DeveSerAmericaSaoPaulo()
    {
        Assert.Equal("America/Sao_Paulo", PaperFlowTime.FusoHorario.Id);
    }

    [Fact]
    public void PaperFlowTime_ParaHorarioLocal_DeveConverterUtcParaOFusoConfigurado()
    {
        var utc = new DateTime(2026, 11, 25, 13, 0, 0, DateTimeKind.Utc);

        var local = PaperFlowTime.ParaHorarioLocal(utc);

        Assert.Equal(new DateTime(2026, 11, 25, 10, 0, 0), local);
        Assert.Equal(DateTimeKind.Unspecified, local.Kind);
    }

    [Fact]
    public void PaperFlowTime_Agora_DeveUsarOffsetDoFusoConfigurado()
    {
        var agora = PaperFlowTime.Agora;

        Assert.Equal(TimeSpan.FromHours(-3), agora.Offset);
        Assert.Equal(DateTimeKind.Unspecified, PaperFlowTime.Now.Kind);
    }
}
