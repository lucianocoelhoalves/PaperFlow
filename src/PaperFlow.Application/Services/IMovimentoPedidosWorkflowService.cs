using PaperFlow.Services.Enums;

namespace PaperFlow.Services;

public interface IMovimentoPedidosWorkflowService
{
    Task<MovimentoPedidosWorkflowResultado> ExecutarAsync(
        int idJobAgendado,
        DateTime dataReferencia,
        JobAgendadoOrigem origem,
        string jobTrigger,
        CancellationToken cancellationToken = default);
}
