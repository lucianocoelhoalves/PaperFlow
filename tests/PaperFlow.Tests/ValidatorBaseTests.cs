using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class ValidatorBaseTests
{
    private sealed class TestValidator : ValidatorBase
    {
        public const string Campo = "Campo";
        public const string Mensagem = "Mensagem de erro.";

        public static void Required(string? valor, ValidationErrors erros) =>
            Required(valor!, Campo, Mensagem, erros);

        public static void MaxLength(string? valor, int tamanhoMaximo, ValidationErrors erros) =>
            MaxLength(valor!, tamanhoMaximo, Campo, Mensagem, erros);

        public static void Matches(string? valor, string padrao, ValidationErrors erros) =>
            Matches(valor!, padrao, Campo, Mensagem, erros);

        public static void MinValue(int valor, int minimo, ValidationErrors erros) =>
            MinValue(valor, minimo, Campo, Mensagem, erros);

        public static void MinValue(double valor, double minimo, ValidationErrors erros) =>
            MinValue(valor, minimo, Campo, Mensagem, erros);

        public static void MaiorQue(double valor, double minimo, ValidationErrors erros) =>
            MaiorQue(valor, minimo, Campo, Mensagem, erros);
    }

    private static void AssertSemErros(ValidationErrors erros)
    {
        Assert.False(erros.HasErrors);
        Assert.Empty(erros);
    }

    private static void AssertErro(ValidationErrors erros)
    {
        Assert.True(erros.HasErrors);
        Assert.Contains(TestValidator.Campo, erros.Keys);
        Assert.Equal(new[] { TestValidator.Mensagem }, erros[TestValidator.Campo]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   \t")]
    public void Required_ValorAusente_DeveAdicionarErro(string? valor)
    {
        var erros = new ValidationErrors();

        TestValidator.Required(valor, erros);

        AssertErro(erros);
    }

    [Theory]
    [InlineData("valor")]
    [InlineData(" valor ")]
    [InlineData("0")]
    public void Required_ValorPreenchido_NaoDeveAdicionarErro(string valor)
    {
        var erros = new ValidationErrors();

        TestValidator.Required(valor, erros);

        AssertSemErros(erros);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    public void MaxLength_ValorVazio_NaoDeveAdicionarErro(string? valor)
    {
        var erros = new ValidationErrors();

        TestValidator.MaxLength(valor, 0, erros);

        AssertSemErros(erros);
    }

    [Fact]
    public void MaxLength_ValorAbaixoDoLimite_NaoDeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MaxLength(new string('A', 4), 5, erros);

        AssertSemErros(erros);
    }

    [Fact]
    public void MaxLength_ValorIgualAoLimite_NaoDeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MaxLength(new string('A', 5), 5, erros);

        AssertSemErros(erros);
    }

    [Fact]
    public void MaxLength_ValorAcimaDoLimite_DeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MaxLength(new string('A', 6), 5, erros);

        AssertErro(erros);
    }

    [Fact]
    public void MaxLength_ValorComEspacosNasExtremidadesDentroDoLimite_NaoDeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MaxLength($"  {new string('A', 5)}  ", 5, erros);

        AssertSemErros(erros);
    }

    [Fact]
    public void MaxLength_ValorComEspacosNasExtremidadesAcimaDoLimite_DeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MaxLength($"  {new string('A', 6)}  ", 5, erros);

        AssertErro(erros);
    }

    [Fact]
    public void MaxLength_LimiteZeroComValorNaoVazio_DeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MaxLength("A", 0, erros);

        AssertErro(erros);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Matches_ValorVazio_NaoDeveAdicionarErro(string? valor)
    {
        var erros = new ValidationErrors();

        TestValidator.Matches(valor, @"^[A-Za-z]{2}$", erros);

        AssertSemErros(erros);
    }

    [Theory]
    [InlineData("PR")]
    [InlineData("pr")]
    public void Matches_ValorValido_NaoDeveAdicionarErro(string valor)
    {
        var erros = new ValidationErrors();

        TestValidator.Matches(valor, @"^[A-Za-z]{2}$", erros);

        AssertSemErros(erros);
    }

    [Theory]
    [InlineData("P")]
    [InlineData("PR1")]
    [InlineData("1A")]
    public void Matches_ValorInvalido_DeveAdicionarErro(string valor)
    {
        var erros = new ValidationErrors();

        TestValidator.Matches(valor, @"^[A-Za-z]{2}$", erros);

        AssertErro(erros);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void MinValue_InteiroAbaixoDoMinimo_DeveAdicionarErro(int valor)
    {
        var erros = new ValidationErrors();

        TestValidator.MinValue(valor, 1, erros);

        AssertErro(erros);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(int.MaxValue)]
    public void MinValue_InteiroIgualOuAcimaDoMinimo_NaoDeveAdicionarErro(int valor)
    {
        var erros = new ValidationErrors();

        TestValidator.MinValue(valor, 1, erros);

        AssertSemErros(erros);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.01)]
    [InlineData(0.99)]
    [InlineData(double.MinValue)]
    public void MinValue_DoubleAbaixoDoMinimo_DeveAdicionarErro(double valor)
    {
        var erros = new ValidationErrors();

        TestValidator.MinValue(valor, 1.0, erros);

        AssertErro(erros);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.01)]
    [InlineData(double.MaxValue)]
    public void MinValue_DoubleIgualOuAcimaDoMinimo_NaoDeveAdicionarErro(double valor)
    {
        var erros = new ValidationErrors();

        TestValidator.MinValue(valor, 1.0, erros);

        AssertSemErros(erros);
    }

    [Fact]
    public void MinValue_DoubleIgualAoMinimoZero_NaoDeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MinValue(0.0, 0.0, erros);

        AssertSemErros(erros);
    }

    [Fact]
    public void MinValue_DoubleMenosInfinito_DeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MinValue(double.NegativeInfinity, 0.0, erros);

        AssertErro(erros);
    }

    [Fact]
    public void MinValue_DoubleNaN_NaoDeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MinValue(double.NaN, 0.0, erros);

        AssertSemErros(erros);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.99)]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.MinValue)]
    public void MaiorQue_ValorIgualOuAbaixoDoMinimo_DeveAdicionarErro(double valor)
    {
        var erros = new ValidationErrors();

        TestValidator.MaiorQue(valor, 1.0, erros);

        AssertErro(erros);
    }

    [Theory]
    [InlineData(1.01)]
    [InlineData(double.MaxValue)]
    public void MaiorQue_ValorAcimaDoMinimo_NaoDeveAdicionarErro(double valor)
    {
        var erros = new ValidationErrors();

        TestValidator.MaiorQue(valor, 1.0, erros);

        AssertSemErros(erros);
    }

    [Fact]
    public void MaiorQue_ValorIgualAZero_DeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MaiorQue(0.0, 0.0, erros);

        AssertErro(erros);
    }

    [Fact]
    public void MaiorQue_ValorPositivoProximoDeZero_NaoDeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MaiorQue(double.Epsilon, 0.0, erros);

        AssertSemErros(erros);
    }

    [Fact]
    public void MaiorQue_ValorNaN_NaoDeveAdicionarErro()
    {
        var erros = new ValidationErrors();

        TestValidator.MaiorQue(double.NaN, 0.0, erros);

        AssertSemErros(erros);
    }
}
