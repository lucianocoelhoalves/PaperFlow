using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Services;

[DisallowConcurrentExecution]
public sealed class MovimentoPedidosJob : IJob
{
    private readonly IJobAgendadoService _jobs;
    private readonly IJobExecucaoService _execucoes;
    private readonly IRelatorioMovimentoService _relatorio;
    private readonly IRelatorioMovimentoHtmlRenderer _renderer;
    private readonly IEmailService _email;

    public MovimentoPedidosJob(
        IJobAgendadoService jobs,
        IJobExecucaoService execucoes,
        IRelatorioMovimentoService relatorio,
        IRelatorioMovimentoHtmlRenderer renderer,
        IEmailService email)
    {
        _jobs = jobs;
        _execucoes = execucoes;
        _relatorio = relatorio;
        _renderer = renderer;
        _email = email;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var idJobAgendado = context.MergedJobDataMap.GetInt(JobConstants.IdJobAgendadoKey);
        if (idJobAgendado <= 0)
        {
            return;
        }

        var origem = ObterOrigem(context);
        var referencia = ObterReferencia(origem, context);
        var trigger = context.Trigger?.Key?.ToString() ?? context.FireInstanceId;

        var inicio = await _execucoes.IniciarAsync(idJobAgendado, referencia, origem, trigger);
        if (!inicio.Success || inicio.Value == null)
        {
            return;
        }

        var idExecucao = inicio.Value.IdJobExecucao;

        try
        {
            var job = await _jobs.ObterAsync(idJobAgendado);
            if (job == null)
            {
                await _execucoes.FalharAsync(idExecucao, "Job agendado não encontrado.");
                return;
            }

            if (job.Tipo != JobAgendadoTipo.MovimentoPedidos)
            {
                await _execucoes.FalharAsync(idExecucao, "Tipo de job não suportado.");
                return;
            }

            var periodo = job.Frequencia == JobAgendadoFrequencia.Intervalo
                ? TimeSpan.FromMinutes(job.IntervaloMinutos ?? 5)
                : (TimeSpan?)null;
            var relatorio = await _relatorio.GerarAsync(referencia, periodo);
            var semMovimentacao = relatorio.ResumoGeral.Pedidos == 0;

            if (semMovimentacao && !job.EnviarSemMovimentacao)
            {
                await _execucoes.ConcluirAsync(idExecucao, new JobExecucaoConclusao
                {
                    Resultado = "Sem movimentação no período; e-mail não enviado conforme configuração."
                });
                return;
            }

            var rotuloReferencia = periodo.HasValue
                ? referencia.ToString("dd/MM/yyyy HH:mm")
                : referencia.ToString("dd/MM/yyyy");
            var assunto = $"PaperFlow - Movimentação de pedidos - {rotuloReferencia}";
            var envio = await _email.EnviarAsync(job.Email, assunto, _renderer.Renderizar(relatorio), cancellationToken);
            await _execucoes.RegistrarEmailAsync(
                idExecucao,
                job.Email,
                assunto,
                envio.Success ? JobEmailStatus.Enviado : JobEmailStatus.Falhou,
                envio.Success ? null : envio.Message);

            if (!envio.Success)
            {
                await _execucoes.FalharAsync(idExecucao, $"Falha no envio de e-mail: {envio.Message}");
                return;
            }

            await _execucoes.ConcluirAsync(idExecucao, new JobExecucaoConclusao
            {
                QuantidadePedidos = relatorio.ResumoGeral.Pedidos,
                Pacotes = relatorio.ResumoGeral.Pacotes,
                ValorTotal = relatorio.ResumoGeral.ValorTotal,
                EnviouEmail = true,
                Resultado = semMovimentacao
                    ? "Relatório enviado sem movimentação no período."
                    : $"Relatório enviado com {relatorio.ResumoGeral.Pedidos} pedido(s)."
            });
        }
        catch (Exception ex)
        {
            await _execucoes.FalharAsync(idExecucao, ex.ToString());
        }
    }

    private static JobAgendadoOrigem ObterOrigem(IJobExecutionContext context)
    {
        var valor = context.MergedJobDataMap.GetString(JobConstants.OrigemKey);
        return Enum.TryParse<JobAgendadoOrigem>(valor, out var origem) ? origem : JobAgendadoOrigem.Agendado;
    }

    private static DateTime ObterReferencia(JobAgendadoOrigem origem, IJobExecutionContext context)
    {
        var agora = PaperFlowTime.Now;
        var comMinuto = new DateTime(agora.Year, agora.Month, agora.Day, agora.Hour, agora.Minute, 0);
        if (origem != JobAgendadoOrigem.Agendado)
        {
            return comMinuto;
        }

        if (context.Trigger is ICronTrigger cron)
        {
            var instante = new DateTimeOffset(DateTime.SpecifyKind(agora, DateTimeKind.Local));
            return TimeZoneInfo.ConvertTime(instante, cron.TimeZone).DateTime.Date;
        }

        if (context.Trigger is IDailyTimeIntervalTrigger or ICalendarIntervalTrigger)
        {
            return agora.Date;
        }

        return comMinuto;
    }
}
