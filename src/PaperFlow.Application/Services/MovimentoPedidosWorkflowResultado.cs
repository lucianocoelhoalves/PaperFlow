#nullable enable

namespace PaperFlow.Services;

public sealed class MovimentoPedidosWorkflowResultado
{
    public bool Idempotente { get; private init; }

    public bool Cancelado { get; private init; }

    public JobExecucaoResultado? Falha { get; private init; }

    public Exception? ExcecaoOriginal { get; private init; }

    public JobExecucaoResultadoCategoria? CategoriaFalhaSecundaria { get; private init; }

    public Exception? ExcecaoFalhaSecundaria { get; private init; }

    public static MovimentoPedidosWorkflowResultado Sucesso() => new();

    public static MovimentoPedidosWorkflowResultado ComIdempotencia() => new() { Idempotente = true };

    public static MovimentoPedidosWorkflowResultado ComFalha(
        JobExecucaoResultado falha,
        Exception? excecaoOriginal = null,
        JobExecucaoResultadoCategoria? categoriaFalhaSecundaria = null,
        Exception? excecaoFalhaSecundaria = null) => new()
        {
            Falha = falha,
            ExcecaoOriginal = excecaoOriginal,
            CategoriaFalhaSecundaria = categoriaFalhaSecundaria,
            ExcecaoFalhaSecundaria = excecaoFalhaSecundaria
        };

    public static MovimentoPedidosWorkflowResultado ComCancelamento(
        Exception excecaoOriginal,
        JobExecucaoResultadoCategoria? categoriaFalhaSecundaria = null,
        Exception? excecaoFalhaSecundaria = null) => new()
        {
            Cancelado = true,
            ExcecaoOriginal = excecaoOriginal,
            CategoriaFalhaSecundaria = categoriaFalhaSecundaria,
            ExcecaoFalhaSecundaria = excecaoFalhaSecundaria
        };
}
