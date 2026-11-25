
using PaperFlow.Models;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class EnderecoValidatorTests
{
    private readonly EnderecoValidator _validator = new();

    private static EnderecoModel CriarEndereco()
    {
        return new EnderecoModel
        {
            Logradouro = "Rua das Flores",
            Numero = "123",
            Complemento = "Apto 10",
            Bairro = "Centro",
            Cidade = "Curitiba",
            Estado = "PR",
            CEP = "80000-000"
        };
    }

    [Fact]
    public void Validate_EnderecoValido_NaoDeveRetornarErros()
    {
        var endereco = CriarEndereco();

        var erros = _validator.Validate(endereco);

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(nameof(EnderecoModel.Logradouro), null)]
    [InlineData(nameof(EnderecoModel.Logradouro), "")]
    [InlineData(nameof(EnderecoModel.Logradouro), " ")]
    [InlineData(nameof(EnderecoModel.Numero), null)]
    [InlineData(nameof(EnderecoModel.Numero), "")]
    [InlineData(nameof(EnderecoModel.Numero), " ")]
    [InlineData(nameof(EnderecoModel.Bairro), null)]
    [InlineData(nameof(EnderecoModel.Bairro), "")]
    [InlineData(nameof(EnderecoModel.Bairro), " ")]
    [InlineData(nameof(EnderecoModel.Cidade), null)]
    [InlineData(nameof(EnderecoModel.Cidade), "")]
    [InlineData(nameof(EnderecoModel.Cidade), " ")]
    [InlineData(nameof(EnderecoModel.Estado), null)]
    [InlineData(nameof(EnderecoModel.Estado), "")]
    [InlineData(nameof(EnderecoModel.Estado), " ")]
    [InlineData(nameof(EnderecoModel.CEP), null)]
    [InlineData(nameof(EnderecoModel.CEP), "")]
    [InlineData(nameof(EnderecoModel.CEP), " ")]
    public void Validate_CampoObrigatorioAusente_DeveRetornarErro(
        string campo,
        string? valor)
    {
        var endereco = CriarEndereco();

        switch (campo)
        {
            case nameof(EnderecoModel.Logradouro):
                endereco.Logradouro = valor!;
                break;
            case nameof(EnderecoModel.Numero):
                endereco.Numero = valor!;
                break;
            case nameof(EnderecoModel.Bairro):
                endereco.Bairro = valor!;
                break;
            case nameof(EnderecoModel.Cidade):
                endereco.Cidade = valor!;
                break;
            case nameof(EnderecoModel.Estado):
                endereco.Estado = valor!;
                break;
            case nameof(EnderecoModel.CEP):
                endereco.CEP = valor!;
                break;
        }

        var erros = _validator.Validate(endereco);

        Assert.True(erros.HasErrors);
        Assert.Contains(campo, erros.Keys);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("ABC")]
    [InlineData("1A")]
    public void Validate_EstadoComFormatoInvalido_DeveRetornarErro(string estado)
    {
        var endereco = CriarEndereco();
        endereco.Estado = estado;

        var erros = _validator.Validate(endereco);

        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(EnderecoModel.Estado), erros.Keys);
    }

    [Theory]
    [InlineData("80000-000")]
    [InlineData("80000000")]
    public void Validate_CEPComFormatoValido_NaoDeveRetornarErros(string cep)
    {
        var endereco = CriarEndereco();
        endereco.CEP = cep;

        var erros = _validator.Validate(endereco);

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData("8000000")]
    [InlineData("800000000")]
    [InlineData("8000A-000")]
    public void Validate_CEPComFormatoInvalido_DeveRetornarErro(string cep)
    {
        var endereco = CriarEndereco();
        endereco.CEP = cep;

        var erros = _validator.Validate(endereco);

        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(EnderecoModel.CEP), erros.Keys);
    }

    [Fact]
    public void Validate_ComplementoVazio_NaoDeveRetornarErros()
    {
        var endereco = CriarEndereco();
        endereco.Complemento = "";

        var erros = _validator.Validate(endereco);

        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void Validate_CamposObrigatoriosAusentes_DeveUsarMensagensCanonicasPorCampo()
    {
        var endereco = new EnderecoModel();

        var erros = _validator.Validate(endereco);

        Assert.Equal(6, erros.Count);
        Assert.Equal(new[] { "Informe o logradouro." }, erros[nameof(EnderecoModel.Logradouro)]);
        Assert.Equal(new[] { "Informe o número." }, erros[nameof(EnderecoModel.Numero)]);
        Assert.Equal(new[] { "Informe o bairro." }, erros[nameof(EnderecoModel.Bairro)]);
        Assert.Equal(new[] { "Informe a cidade." }, erros[nameof(EnderecoModel.Cidade)]);
        Assert.Equal(new[] { "Informe o estado." }, erros[nameof(EnderecoModel.Estado)]);
        Assert.Equal(new[] { "Informe o CEP." }, erros[nameof(EnderecoModel.CEP)]);
    }

    [Theory]
    [InlineData("pr")]
    [InlineData("pR")]
    [InlineData("ZZ")]
    public void Validate_EstadoComDuasLetras_DeveSerAceitoIndependenteDaCaixa(string estado)
    {
        var endereco = CriarEndereco();
        endereco.Estado = estado;

        var erros = _validator.Validate(endereco);

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData("8000-0000")]
    [InlineData("80000-00")]
    public void Validate_CEPComHifenDeslocado_DeveUsarMensagemCanonica(string cep)
    {
        var endereco = CriarEndereco();
        endereco.CEP = cep;

        var erros = _validator.Validate(endereco);

        Assert.Equal(
            new[] { "Informe um CEP válido com 8 dígitos." },
            erros[nameof(EnderecoModel.CEP)]);
    }

    [Fact]
    public void Validate_CEPComEspacosNasExtremidades_DeveUsarMensagemCanonica()
    {
        var endereco = CriarEndereco();
        endereco.CEP = " 80000-000";

        var erros = _validator.Validate(endereco);

        Assert.Equal(
            new[] { "Informe um CEP válido com 8 dígitos." },
            erros[nameof(EnderecoModel.CEP)]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Validate_ComplementoNaoInformado_NaoDeveRetornarErros(string? complemento)
    {
        var endereco = CriarEndereco();
        endereco.Complemento = complemento!;

        var erros = _validator.Validate(endereco);

        Assert.False(erros.HasErrors);
    }
}
