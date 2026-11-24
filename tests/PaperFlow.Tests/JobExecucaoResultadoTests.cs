using PaperFlow.Services;

namespace PaperFlow.Tests;

public class JobExecucaoResultadoTests
{
    [Theory]
    [InlineData(JobExecucaoResultadoCategoria.Sucesso)]
    [InlineData(JobExecucaoResultadoCategoria.ValidacaoNegocio)]
    [InlineData(JobExecucaoResultadoCategoria.Duplicidade)]
    [InlineData(JobExecucaoResultadoCategoria.Persistencia)]
    [InlineData(JobExecucaoResultadoCategoria.Relatorio)]
    [InlineData(JobExecucaoResultadoCategoria.Email)]
    [InlineData(JobExecucaoResultadoCategoria.Infraestrutura)]
    [InlineData(JobExecucaoResultadoCategoria.Cancelamento)]
    public void Construtor_CategoriaValida_DevePreservarCategoria(JobExecucaoResultadoCategoria categoria)
    {
        var resultado = new JobExecucaoResultado(categoria, "Execução registrada.");

        Assert.Equal(categoria, resultado.Categoria);
    }

    [Fact]
    public void Categorias_DevemSerExatamenteAsOitoDefinidas()
    {
        Assert.Equal(8, Enum.GetValues<JobExecucaoResultadoCategoria>().Length);
    }

    [Fact]
    public void Construtor_DevePreservarMensagemSegura()
    {
        const string mensagem = "  Relatório gerado e enviado.  ";

        var resultado = new JobExecucaoResultado(JobExecucaoResultadoCategoria.Sucesso, mensagem);

        Assert.Equal(mensagem, resultado.MensagemSegura);
    }

    [Fact]
    public void Construtor_ComCodigo_DevePreservarCodigo()
    {
        var resultado = new JobExecucaoResultado(
            JobExecucaoResultadoCategoria.Relatorio,
            "Relatório gerado.",
            "REL-2026-11-24");

        Assert.Equal("REL-2026-11-24", resultado.Codigo);
    }

    [Fact]
    public void Construtor_SemCodigo_DeveManterCodigoNulo()
    {
        var resultado = new JobExecucaoResultado(
            JobExecucaoResultadoCategoria.Sucesso,
            "Execução concluída.");

        Assert.Null(resultado.Codigo);
    }

    [Fact]
    public void Construtor_ComCorrelationId_DevePreservarCorrelationId()
    {
        var resultado = new JobExecucaoResultado(
            JobExecucaoResultadoCategoria.Email,
            "E-mail enviado.",
            correlationId: "7f1c9d2e-4b6a-4f0e-9c11-0a2d3e4f5a6b");

        Assert.Equal("7f1c9d2e-4b6a-4f0e-9c11-0a2d3e4f5a6b", resultado.CorrelationId);
    }

    [Fact]
    public void Construtor_SemCorrelationId_DeveManterCorrelationIdNulo()
    {
        var resultado = new JobExecucaoResultado(
            JobExecucaoResultadoCategoria.Sucesso,
            "Execução concluída.");

        Assert.Null(resultado.CorrelationId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(999)]
    public void Construtor_CategoriaInvalida_DeveLancarArgumentOutOfRangeException(int categoriaInvalida)
    {
        var categoria = (JobExecucaoResultadoCategoria)categoriaInvalida;

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new JobExecucaoResultado(categoria, "Mensagem segura."));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   \t\r\n ")]
    public void Construtor_MensagemSeguraAusente_DeveLancarArgumentException(string? mensagem)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            new JobExecucaoResultado(JobExecucaoResultadoCategoria.Sucesso, mensagem!));
    }

    [Theory]
    [InlineData(JobExecucaoResultadoCategoria.Duplicidade)]
    [InlineData(JobExecucaoResultadoCategoria.Cancelamento)]
    public void Contrato_NaoDeveImporClassificacaoDerivada(JobExecucaoResultadoCategoria categoria)
    {
        var resultado = new JobExecucaoResultado(
            categoria,
            "Condição registrada sem classificação automática.");

        Assert.Equal(categoria, resultado.Categoria);

        var propriedades = typeof(JobExecucaoResultado)
            .GetProperties()
            .Select(propriedade => propriedade.Name)
            .ToArray();

        Assert.DoesNotContain("Sucesso", propriedades);
        Assert.DoesNotContain("Falha", propriedades);
        Assert.DoesNotContain("Cancelado", propriedades);
    }
}
