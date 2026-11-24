using PaperFlow.Models;
using PaperFlow.Services.Enums;

namespace PaperFlow.Services;

public interface IJobExecucaoService
{
    Task<ServiceResult<JobExecucaoModel>> IniciarAsync(
        int idJobAgendado,
        DateTime dataReferencia,
        JobAgendadoOrigem origem,
        string jobTrigger);

    Task<ServiceResult> ConcluirAsync(int idJobExecucao, JobExecucaoConclusao conclusao);

    Task<ServiceResult> FalharAsync(int idJobExecucao, string motivo);

    Task<ServiceResult> FalharAsync(int idJobExecucao, JobExecucaoResultado resultado);

    Task<ServiceResult> CancelarAsync(int idJobExecucao);

    Task<ServiceResult> RegistrarEmailAsync(
        int idJobExecucao,
        string destinatario,
        string assunto,
        JobEmailStatus status,
        string erro);

    Task<IReadOnlyList<JobExecucaoModel>> ListarAsync(int idJobAgendado);

    Task RecuperarExecucoesInterrompidasAsync();
}
