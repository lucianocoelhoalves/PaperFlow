using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class ValidationErrorsTests
{
    [Fact]
    public void HasErrors_SemErros_DeveRetornarFalse()
    {
        var errors = new ValidationErrors();

        Assert.False(errors.HasErrors);
    }

    [Fact]
    public void HasErrors_ComErro_DeveRetornarTrue()
    {
        var errors = new ValidationErrors();

        errors.AddError("Campo", "Mensagem");

        Assert.True(errors.HasErrors);
    }

    [Fact]
    public void AddError_CampoNovo_DeveAdicionarCampoEMensagem()
    {
        var errors = new ValidationErrors();

        errors.AddError("Campo", "Primeira mensagem");

        var entry = Assert.Single(errors);
        Assert.Equal("Campo", entry.Key);
        Assert.Equal(new[] { "Primeira mensagem" }, entry.Value);
    }

    [Fact]
    public void AddError_MensagemDiferenteNoMesmoCampo_DeveAcumularMensagens()
    {
        var errors = new ValidationErrors();
        errors.AddError("Campo", "Primeira mensagem");

        errors.AddError("Campo", "Segunda mensagem");

        Assert.Equal(new[] { "Primeira mensagem", "Segunda mensagem" }, errors["Campo"]);
    }

    [Fact]
    public void AddError_MensagemRepetida_DeveManterApenasUmaOcorrencia()
    {
        var errors = new ValidationErrors();
        errors.AddError("Campo", "Mensagem");

        errors.AddError("Campo", "Mensagem");

        Assert.Equal(new[] { "Mensagem" }, errors["Campo"]);
    }

    [Fact]
    public void AddError_CamposDiferentes_DeveManterMensagensSeparadas()
    {
        var errors = new ValidationErrors();

        errors.AddError("Campo1", "Erro 1");
        errors.AddError("Campo2", "Erro 2");

        Assert.Equal(2, errors.Count);
        Assert.Equal(new[] { "Erro 1" }, errors["Campo1"]);
        Assert.Equal(new[] { "Erro 2" }, errors["Campo2"]);
    }

    [Fact]
    public void AddError_CampoEMensagemVazios_DeveAdicionarMensagem()
    {
        var errors = new ValidationErrors();

        errors.AddError(string.Empty, string.Empty);

        Assert.True(errors.HasErrors);
        Assert.Equal(new[] { string.Empty }, errors[string.Empty]);
    }

    [Fact]
    public void AddError_CampoNulo_DeveLancarArgumentNullException()
    {
        var errors = new ValidationErrors();

        Assert.Throws<ArgumentNullException>(() => errors.AddError(null!, "Mensagem"));
    }

    [Fact]
    public void ToDictionary_SemErros_DeveRetornarDicionarioVazio()
    {
        var errors = new ValidationErrors();

        var resultado = errors.ToDictionary();

        Assert.Empty(resultado);
    }

    [Fact]
    public void ToDictionary_ComErros_DeveConverterMensagensEmArrays()
    {
        var errors = new ValidationErrors();
        errors.AddError("Campo1", "Erro 1");
        errors.AddError("Campo1", "Erro 2");
        errors.AddError("Campo2", "Erro 3");

        var resultado = errors.ToDictionary();

        Assert.Equal(2, resultado.Count);
        Assert.Equal(new[] { "Erro 1", "Erro 2" }, resultado["Campo1"]);
        Assert.Equal(new[] { "Erro 3" }, resultado["Campo2"]);
    }

    [Fact]
    public void ToDictionary_AposAlterarOrigem_NaoDeveAlterarResultado()
    {
        var errors = new ValidationErrors();
        errors.AddError("Campo", "Erro 1");

        var resultado = errors.ToDictionary();
        errors["Campo"].Add("Erro 2");
        resultado["OutroCampo"] = new[] { "Erro 3" };

        Assert.Equal(new[] { "Erro 1" }, resultado["Campo"]);
        Assert.False(errors.ContainsKey("OutroCampo"));
    }
}
