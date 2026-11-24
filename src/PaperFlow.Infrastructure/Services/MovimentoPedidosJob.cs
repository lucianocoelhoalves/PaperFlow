using Microsoft.Extensions.Logging;
using PaperFlow.Observability;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Services;

[DisallowConcurrentExecution]
public sealed class MovimentoPedidosJob : IJob
{
    private const string MensagemJobNaoEncontrado = "Job agendado não encontrado.";
    private const string MensagemTipoNaoSuportado = "Tipo de job não suportado.";

    private static readonly JobExecucaoResultado ResultadoIdentificadorInvalido = new(
        JobExecucaoResultadoCategoria.ValidacaoNegocio,
        "Identificador do job agendado ausente.");

    private static readonly JobExecucaoResultado ResultadoInicio = new(
        JobExecucaoResultadoCategoria.Persistencia,
        "Não foi possível iniciar a execução do job.");

    private static readonly JobExecucaoResultado ResultadoJobNaoEncontrado = new(
        JobExecucaoResultadoCategoria.ValidacaoNegocio,
        MensagemJobNaoEncontrado);

    private static readonly JobExecucaoResultado ResultadoTipoNaoSuportado = new(
        JobExecucaoResultadoCategoria.ValidacaoNegocio,
        MensagemTipoNaoSuportado);

    private static readonly JobExecucaoResultado ResultadoRelatorio = new(
        JobExecucaoResultadoCategoria.Relatorio,
        "Não foi possível gerar o relatório de movimentação.");

    private static readonly JobExecucaoResultado ResultadoEmail = new(
        JobExecucaoResultadoCategoria.Email,
        "Não foi possível enviar o e-mail.");

    private static readonly JobExecucaoResultado ResultadoConclusao = new(
        JobExecucaoResultadoCategoria.Persistencia,
        "Não foi possível registrar a conclusão da execução.");

    private static readonly JobExecucaoResultado ResultadoInfraestrutura = new(
        JobExecucaoResultadoCategoria.Infraestrutura,
        "Falha operacional não classificada na execução do job.");

    private static readonly JobExecucaoResultado ResultadoCancelamento = new(
        JobExecucaoResultadoCategoria.Cancelamento,
        "Execução cancelada.");

    private readonly IJobAgendadoService _jobs;
    private readonly IJobExecucaoService _execucoes;
    private readonly IRelatorioMovimentoService _relatorio;
    private readonly IRelatorioMovimentoHtmlRenderer _renderer;
    private readonly IEmailService _email;
    private readonly ILogger<MovimentoPedidosJob> _logger;

    public MovimentoPedidosJob(
        IJobAgendadoService jobs,
        IJobExecucaoService execucoes,
        IRelatorioMovimentoService relatorio,
        IRelatorioMovimentoHtmlRenderer renderer,
        IEmailService email,
        ILogger<MovimentoPedidosJob> logger)
    {
        _jobs = jobs;
        _execucoes = execucoes;
        _relatorio = relatorio;
        _renderer = renderer;
        _email = email;
        _logger = logger;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var idJobAgendado = context.MergedJobDataMap.GetInt(JobConstants.IdJobAgendadoKey);
        if (idJobAgendado <= 0)
        {
            await SinalizarFalhaAsync(0, ResultadoIdentificadorInvalido, null);
            return;
        }

        var origem = ObterOrigem(context);
        var referencia = ObterReferencia(origem, context);
        var trigger = context.Trigger?.Key?.ToString() ?? context.FireInstanceId;

        var inicio = await _execucoes.IniciarAsync(idJobAgendado, referencia, origem, trigger);
        if (!inicio.Success || inicio.Value == null)
        {
            if (string.Equals(inicio.Message, JobExecucaoResultado.MensagemDuplicidade, StringComparison.Ordinal))
            {
                _logger.LogInformation(
                    "Execução reconhecida como idempotente. JobAgendado={IdJobAgendado} Referencia={DataReferencia}",
                    idJobAgendado,
                    referencia);
                return;
            }

            await SinalizarFalhaAsync(0, ResultadoInicio, null);
            return;
        }

        var idExecucao = inicio.Value.IdJobExecucao;
        var categoriaAtual = JobExecucaoResultadoCategoria.Infraestrutura;

        try
        {
            categoriaAtual = JobExecucaoResultadoCategoria.ValidacaoNegocio;
            var job = await _jobs.ObterAsync(idJobAgendado);
            if (job == null)
            {
                await SinalizarFalhaAsync(idExecucao, ResultadoJobNaoEncontrado, null);
                return;
            }

            if (job.Tipo != JobAgendadoTipo.MovimentoPedidos)
            {
                await SinalizarFalhaAsync(idExecucao, ResultadoTipoNaoSuportado, null);
                return;
            }

            var periodo = job.Frequencia == JobAgendadoFrequencia.Intervalo
                ? TimeSpan.FromMinutes(job.IntervaloMinutos ?? 5)
                : (TimeSpan?)null;

            categoriaAtual = JobExecucaoResultadoCategoria.Relatorio;
            var relatorio = await _relatorio.GerarAsync(referencia, periodo);
            if (relatorio?.ResumoGeral == null)
            {
                await SinalizarFalhaAsync(idExecucao, ResultadoRelatorio, null);
                return;
            }

            var semMovimentacao = relatorio.ResumoGeral.Pedidos == 0;
            if (semMovimentacao && !job.EnviarSemMovimentacao)
            {
                var conclusaoSemEnvio = await _execucoes.ConcluirAsync(idExecucao, new JobExecucaoConclusao
                {
                    Resultado = "Sem movimentação no período; e-mail não enviado conforme configuração."
                });
                if (!conclusaoSemEnvio.Success)
                {
                    await SinalizarFalhaAsync(idExecucao, ResultadoConclusao, null);
                }

                return;
            }

            categoriaAtual = JobExecucaoResultadoCategoria.Email;
            var rotuloReferencia = periodo.HasValue
                ? referencia.ToString("dd/MM/yyyy HH:mm")
                : referencia.ToString("dd/MM/yyyy");
            var assunto = $"PaperFlow - Movimentação de pedidos - {rotuloReferencia}";
            var corpo = _renderer.Renderizar(relatorio);
            var envio = await _email.EnviarAsync(job.Email, assunto, corpo, cancellationToken);

            var registroEmail = await _execucoes.RegistrarEmailAsync(
                idExecucao,
                job.Email,
                assunto,
                envio.Success ? JobEmailStatus.Enviado : JobEmailStatus.Falhou,
                envio.Success ? null : envio.Message);

            if (!registroEmail.Success)
            {
                RegistrarFalhaSecundaria(ResultadoEmail.Categoria);
                throw CriarExcecaoQuartz(ResultadoEmail, null);
            }

            if (!envio.Success)
            {
                throw CriarExcecaoQuartz(ResultadoEmail, null);
            }

            categoriaAtual = JobExecucaoResultadoCategoria.Persistencia;
            var conclusao = await _execucoes.ConcluirAsync(idExecucao, new JobExecucaoConclusao
            {
                QuantidadePedidos = relatorio.ResumoGeral.Pedidos,
                Pacotes = relatorio.ResumoGeral.Pacotes,
                ValorTotal = relatorio.ResumoGeral.ValorTotal,
                EnviouEmail = true,
                Resultado = semMovimentacao
                    ? "Relatório enviado sem movimentação no período."
                    : $"Relatório enviado com {relatorio.ResumoGeral.Pedidos} pedido(s)."
            });

            if (!conclusao.Success)
            {
                await SinalizarFalhaAsync(idExecucao, ResultadoConclusao, null);
            }
        }
        catch (JobExecutionException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await RegistrarCancelamentoAsync(idExecucao);
            _logger.LogInformation(
                "Execução cancelada e registrada sem sinalização de falha operacional. JobAgendado={IdJobAgendado}",
                idJobAgendado);
            throw;
        }
        catch (Exception ex)
        {
            var resultado = ObterResultado(categoriaAtual);
            await SinalizarFalhaAsync(idExecucao, resultado, ex);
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

    private static JobExecucaoResultado ObterResultado(JobExecucaoResultadoCategoria categoria) => categoria switch
    {
        JobExecucaoResultadoCategoria.ValidacaoNegocio => new JobExecucaoResultado(
            categoria,
            "Condição de negócio inválida para a execução do job."),
        JobExecucaoResultadoCategoria.Duplicidade => new JobExecucaoResultado(
            categoria,
            JobExecucaoResultado.MensagemDuplicidade),
        JobExecucaoResultadoCategoria.Persistencia => new JobExecucaoResultado(
            categoria,
            "Não foi possível registrar a execução do job."),
        JobExecucaoResultadoCategoria.Relatorio => ResultadoRelatorio,
        JobExecucaoResultadoCategoria.Email => ResultadoEmail,
        JobExecucaoResultadoCategoria.Infraestrutura => ResultadoInfraestrutura,
        JobExecucaoResultadoCategoria.Cancelamento => ResultadoCancelamento,
        _ => ResultadoInfraestrutura
    };

    private async Task SinalizarFalhaAsync(
        int idJobExecucao,
        JobExecucaoResultado resultado,
        Exception excecaoOriginal)
    {
        if (idJobExecucao > 0)
        {
            try
            {
                var registro = await _execucoes.FalharAsync(idJobExecucao, resultado);
                if (!registro.Success)
                {
                    RegistrarFalhaSecundaria(resultado.Categoria);
                }
            }
            catch (Exception ex)
            {
                RegistrarFalhaSecundaria(ex, resultado.Categoria);
            }
        }

        throw CriarExcecaoQuartz(resultado, excecaoOriginal);
    }

    private async Task RegistrarCancelamentoAsync(int idJobExecucao)
    {
        try
        {
            var registro = await _execucoes.CancelarAsync(idJobExecucao);
            if (!registro.Success)
            {
                RegistrarFalhaSecundaria(JobExecucaoResultadoCategoria.Cancelamento);
            }
        }
        catch (Exception ex)
        {
            RegistrarFalhaSecundaria(ex, JobExecucaoResultadoCategoria.Cancelamento);
        }
    }

    private void RegistrarFalhaSecundaria(JobExecucaoResultadoCategoria categoria) =>
        _logger.LogError(
            "Falha secundária ao registrar a execução. Categoria={Categoria}",
            categoria);

    private void RegistrarFalhaSecundaria(Exception exception, JobExecucaoResultadoCategoria categoria)
    {
        var campos = ExceptionLogging.ObterCampos(exception);
        _logger.LogError(
            "Falha secundária ao registrar a execução. Categoria={Categoria} TipoExcecao={ExceptionType} TipoBanco={DatabaseExceptionType} SqlState={SqlState}",
            categoria,
            campos.ExceptionType,
            campos.DatabaseExceptionType,
            campos.SqlState);
    }

    private static JobExecutionException CriarExcecaoQuartz(
        JobExecucaoResultado resultado,
        Exception excecaoOriginal)
    {
        return excecaoOriginal == null
            ? new JobExecutionException(resultado.MensagemSegura)
            {
                RefireImmediately = false,
                UnscheduleFiringTrigger = false,
                UnscheduleAllTriggers = false
            }
            : new JobExecutionException(resultado.MensagemSegura, excecaoOriginal)
            {
                RefireImmediately = false,
                UnscheduleFiringTrigger = false,
                UnscheduleAllTriggers = false
            };
    }
}
