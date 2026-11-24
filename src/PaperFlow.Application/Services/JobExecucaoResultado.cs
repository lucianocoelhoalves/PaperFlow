#nullable enable

namespace PaperFlow.Services;

public enum JobExecucaoResultadoCategoria
{
    Sucesso = 1,
    ValidacaoNegocio = 2,
    Duplicidade = 3,
    Persistencia = 4,
    Relatorio = 5,
    Email = 6,
    Infraestrutura = 7,
    Cancelamento = 8
}

public sealed record JobExecucaoResultado
{
    public const string MensagemDuplicidade =
        "Já existe uma execução em andamento ou concluída para a data de referência informada.";

    public JobExecucaoResultadoCategoria Categoria { get; }

    public string MensagemSegura { get; }

    public string? Codigo { get; }

    public string? CorrelationId { get; }

    public JobExecucaoResultado(
        JobExecucaoResultadoCategoria categoria,
        string mensagemSegura,
        string? codigo = null,
        string? correlationId = null)
    {
        if (!Enum.IsDefined(categoria))
        {
            throw new ArgumentOutOfRangeException(nameof(categoria), categoria, "Categoria de resultado de execução inválida.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(mensagemSegura);

        Categoria = categoria;
        MensagemSegura = mensagemSegura;
        Codigo = codigo;
        CorrelationId = correlationId;
    }
}
