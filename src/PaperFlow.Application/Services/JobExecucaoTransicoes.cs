using System.Linq.Expressions;
using PaperFlow.Models;
using PaperFlow.Services.Enums;

namespace PaperFlow.Services;

internal enum JobExecucaoOperacao
{
    Concluir,
    Falhar,
    Cancelar,
    RegistrarEmail,
    Recuperar
}

internal static class JobExecucaoTransicoes
{
    private static readonly IReadOnlySet<JobExecucaoStatus> EstadosTerminais =
        new HashSet<JobExecucaoStatus>
        {
            JobExecucaoStatus.Concluido,
            JobExecucaoStatus.Falhou,
            JobExecucaoStatus.Cancelado
        };

    private static readonly Expression<Func<JobExecucaoModel, bool>> EstadoAlteravel =
        CriarExpressaoEstadoAlteravel();

    internal static bool EhTerminal(JobExecucaoStatus status) => EstadosTerminais.Contains(status);

    internal static bool PodeAlterar(JobExecucaoStatus status, JobExecucaoOperacao operacao) =>
        operacao switch
        {
            JobExecucaoOperacao.Concluir or
            JobExecucaoOperacao.Falhar or
            JobExecucaoOperacao.Cancelar or
            JobExecucaoOperacao.RegistrarEmail or
            JobExecucaoOperacao.Recuperar => !EhTerminal(status),
            _ => false
        };

    internal static Expression<Func<JobExecucaoModel, bool>> EmEstadoAlteravel(JobExecucaoOperacao operacao)
    {
        if (!PodeAlterar(JobExecucaoStatus.Executando, operacao))
        {
            throw new ArgumentOutOfRangeException(nameof(operacao));
        }

        return EstadoAlteravel;
    }

    private static Expression<Func<JobExecucaoModel, bool>> CriarExpressaoEstadoAlteravel()
    {
        var execucao = Expression.Parameter(typeof(JobExecucaoModel), "execucao");
        var status = Expression.Property(execucao, nameof(JobExecucaoModel.Status));
        Expression corpo = Expression.Constant(true);

        foreach (var statusTerminal in EstadosTerminais)
        {
            corpo = Expression.AndAlso(corpo, Expression.NotEqual(status, Expression.Constant(statusTerminal)));
        }

        return Expression.Lambda<Func<JobExecucaoModel, bool>>(corpo, execucao);
    }
}
