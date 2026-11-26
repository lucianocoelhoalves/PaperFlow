
using PaperFlow.Models;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class ClienteValidatorTests
{
    private readonly ClienteValidator _validator = new();

    private static ClienteModel CriarCliente(string? nome = "Cliente Teste")
    {
        return new ClienteModel
        {
            Nome = nome!,
            Email = "cliente@teste.com",
            Senha = "senha-teste",
            CPF = "12345678901234",
            DataNascimento = new DateTime(2000, 1, 1)
        };
    }

    [Fact]
    public void Validate_NomeValido_NaoDeveRetornarErros()
    {
        // Arrange
        var cliente = CriarCliente();

        // Act
        var erros = _validator.Validate(cliente, inclusao: true);

        // Assert
        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    public void Validate_NomeAusente_DeveRetornarErro(string? nome)
    {
        // Arrange
        var cliente = CriarCliente(nome);

        // Act
        var erros = _validator.Validate(cliente, inclusao: true);

        // Assert
        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(ClienteModel.Nome), erros.Keys);
        Assert.Contains(
            "Informe o nome do cliente.",
            erros[nameof(ClienteModel.Nome)]);
    }

    [Fact]
    public void Validate_NomeCom255Caracteres_NaoDeveRetornarErros()
    {
        // Arrange
        var cliente = CriarCliente(new string('A', 255));

        // Act
        var erros = _validator.Validate(cliente, inclusao: true);

        // Assert
        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void Validate_NomeCom256Caracteres_DeveRetornarErro()
    {
        // Arrange
        var cliente = CriarCliente(new string('A', 256));

        // Act
        var erros = _validator.Validate(cliente, inclusao: true);

        // Assert
        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(ClienteModel.Nome), erros.Keys);
        Assert.Contains(
            "O nome deve ter no máximo 255 caracteres.",
            erros[nameof(ClienteModel.Nome)]);
    }

    [Fact]
    public void Validate_NomeComEspacosNasExtremidades_DeveConsiderarTrim()
    {
        // Arrange
        var cliente = CriarCliente($" {new string('A', 255)} ");

        // Act
        var erros = _validator.Validate(cliente, inclusao: true);

        // Assert
        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void Validate_InclusaoFalse_DeveIgnorarParametroEUsarMesmasRegras()
    {
        var cliente = CriarCliente(" ");

        var erros = _validator.Validate(cliente, inclusao: false);

        Assert.Equal(
            new[] { "Informe o nome do cliente." },
            erros[nameof(ClienteModel.Nome)]);
    }

    [Fact]
    public void Validate_NomeCom256CaracteresAposTrim_DeveUsarMensagemDeLimite()
    {
        var cliente = CriarCliente($" {new string('A', 256)} ");

        var erros = _validator.Validate(cliente, inclusao: true);

        Assert.Equal(
            new[] { "O nome deve ter no máximo 255 caracteres." },
            erros[nameof(ClienteModel.Nome)]);
    }

    [Fact]
    public void Validate_CamposNaoValidados_ComValoresInvalidos_NaoDeveRetornarErros()
    {
        var cliente = CriarCliente();
        cliente.Email = "email-invalido";
        cliente.Senha = null!;
        cliente.CPF = "123";
        cliente.DataNascimento = new DateTime(2026, 11, 26);

        var erros = _validator.Validate(cliente, inclusao: true);

        Assert.False(erros.HasErrors);
    }
}
