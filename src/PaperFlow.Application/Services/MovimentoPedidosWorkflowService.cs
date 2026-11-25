#nullable enable

using PaperFlow.Services.Enums;

namespace PaperFlow.Services;

public sealed class MovimentoPedidosWorkflowService : IMovimentoPedidosWorkflowService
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

    private readonly IJobAgendadoConsulta _jobs;
    private readonly IJobExecucaoService _execucoes;
    private readonly IRelatorioMovimentoService _relatorio;
    private readonly IRelatorioMovimentoHtmlRenderer _renderer;
    private readonly IEmailService _email;

    public MovimentoPedidosWorkflowService(
        IJobAgendadoConsulta jobs,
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

    public async Task<MovimentoPedidosWorkflowResultado> ExecutarAsync(
        int idJobAgendado,
        DateTime dataReferencia,
        JobAgendadoOrigem origem,
        string jobTrigger,
        CancellationToken cancellationToken = default)
    {
        if (idJobAgendado <= 0)
        {
            return MovimentoPedidosWorkflowResultado.ComFalha(ResultadoIdentificadorInvalido);
        }

        var inicio = await _execucoes.IniciarAsync(idJobAgendado, dataReferencia, origem, jobTrigger);
        if (!inicio.Success || inicio.Value == null)
        {
            if (string.Equals(inicio.Message, JobExecucaoResultado.MensagemDuplicidade, StringComparison.Ordinal))
            {
                return MovimentoPedidosWorkflowResultado.ComIdempotencia();
            }

            return MovimentoPedidosWorkflowResultado.ComFalha(ResultadoInicio);
        }

        var idExecucao = inicio.Value.IdJobExecucao;
        var categoriaAtual = JobExecucaoResultadoCategoria.Infraestrutura;

        try
        {
            categoriaAtual = JobExecucaoResultadoCategoria.ValidacaoNegocio;
            var job = await _jobs.ObterAsync(idJobAgendado);
            if (job == null)
            {
                return await SinalizarFalhaAsync(idExecucao, ResultadoJobNaoEncontrado);
            }

            if (job.Tipo != JobAgendadoTipo.MovimentoPedidos)
            {
                return await SinalizarFalhaAsync(idExecucao, ResultadoTipoNaoSuportado);
            }

            var periodo = job.Frequencia == JobAgendadoFrequencia.Intervalo
                ? TimeSpan.FromMinutes(job.IntervaloMinutos ?? 5)
                : (TimeSpan?)null;

            categoriaAtual = JobExecucaoResultadoCategoria.Relatorio;
            var relatorio = await _relatorio.GerarAsync(dataReferencia, periodo);
            if (relatorio?.ResumoGeral == null)
            {
                return await SinalizarFalhaAsync(idExecucao, ResultadoRelatorio);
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
                    return await SinalizarFalhaAsync(idExecucao, ResultadoConclusao);
                }

                return MovimentoPedidosWorkflowResultado.Sucesso();
            }

            categoriaAtual = JobExecucaoResultadoCategoria.Email;
            var rotuloReferencia = periodo.HasValue
                ? dataReferencia.ToString("dd/MM/yyyy HH:mm")
                : dataReferencia.ToString("dd/MM/yyyy");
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
                return MovimentoPedidosWorkflowResultado.ComFalha(
                    ResultadoEmail,
                    null,
                    ResultadoEmail.Categoria);
            }

            if (!envio.Success)
            {
                return MovimentoPedidosWorkflowResultado.ComFalha(ResultadoEmail);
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
                return await SinalizarFalhaAsync(idExecucao, ResultadoConclusao);
            }

            return MovimentoPedidosWorkflowResultado.Sucesso();
        }
        catch (OperationCanceledException excecaoOriginal) when (cancellationToken.IsCancellationRequested)
        {
            return await RegistrarCancelamentoAsync(idExecucao, excecaoOriginal);
        }
        catch (Exception ex)
        {
            var resultado = ObterResultado(categoriaAtual);
            return await SinalizarFalhaAsync(idExecucao, resultado, ex);
        }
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

    private async Task<MovimentoPedidosWorkflowResultado> SinalizarFalhaAsync(
        int idJobExecucao,
        JobExecucaoResultado resultado,
        Exception? excecaoOriginal = null)
    {
        JobExecucaoResultadoCategoria? categoriaFalhaSecundaria = null;
        Exception? excecaoFalhaSecundaria = null;

        if (idJobExecucao > 0)
        {
            try
            {
                var registro = await _execucoes.FalharAsync(idJobExecucao, resultado);
                if (!registro.Success)
                {
                    categoriaFalhaSecundaria = resultado.Categoria;
                }
            }
            catch (Exception ex)
            {
                categoriaFalhaSecundaria = resultado.Categoria;
                excecaoFalhaSecundaria = ex;
            }
        }

        return MovimentoPedidosWorkflowResultado.ComFalha(
            resultado,
            excecaoOriginal,
            categoriaFalhaSecundaria,
            excecaoFalhaSecundaria);
    }

    private async Task<MovimentoPedidosWorkflowResultado> RegistrarCancelamentoAsync(
        int idJobExecucao,
        OperationCanceledException excecaoOriginal)
    {
        JobExecucaoResultadoCategoria? categoriaFalhaSecundaria = null;
        Exception? excecaoFalhaSecundaria = null;

        try
        {
            var registro = await _execucoes.CancelarAsync(idJobExecucao);
            if (!registro.Success)
            {
                categoriaFalhaSecundaria = JobExecucaoResultadoCategoria.Cancelamento;
            }
        }
        catch (Exception ex)
        {
            categoriaFalhaSecundaria = JobExecucaoResultadoCategoria.Cancelamento;
            excecaoFalhaSecundaria = ex;
        }

        return MovimentoPedidosWorkflowResultado.ComCancelamento(
            excecaoOriginal,
            categoriaFalhaSecundaria,
            excecaoFalhaSecundaria);
    }
}
