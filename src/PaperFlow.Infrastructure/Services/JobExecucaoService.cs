using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Services.Enums;

namespace PaperFlow.Services;

public sealed class JobExecucaoService : IJobExecucaoService
{
    private static readonly JobExecucaoResultado ResultadoIniciado = new(
        JobExecucaoResultadoCategoria.Sucesso,
        "Execução iniciada.");

    private static readonly JobExecucaoResultado ResultadoDuplicidade = new(
        JobExecucaoResultadoCategoria.Duplicidade,
        JobExecucaoResultado.MensagemDuplicidade);

    private static readonly JobExecucaoResultado ResultadoPersistenciaInicio = new(
        JobExecucaoResultadoCategoria.Persistencia,
        "Não foi possível iniciar a execução do job.");

    private static readonly JobExecucaoResultado ResultadoConclusao = new(
        JobExecucaoResultadoCategoria.Sucesso,
        "Execução concluída com sucesso.");

    private static readonly JobExecucaoResultado ResultadoPersistenciaConclusao = new(
        JobExecucaoResultadoCategoria.Persistencia,
        "Não foi possível registrar a conclusão da execução.");

    private static readonly JobExecucaoResultado ResultadoFalhaGenerica = new(
        JobExecucaoResultadoCategoria.Infraestrutura,
        "A execução falhou.");

    private static readonly JobExecucaoResultado ResultadoPersistenciaFalha = new(
        JobExecucaoResultadoCategoria.Persistencia,
        "Não foi possível registrar a falha da execução.");

    private static readonly JobExecucaoResultado ResultadoCancelamento = new(
        JobExecucaoResultadoCategoria.Cancelamento,
        "Execução cancelada.");

    private static readonly JobExecucaoResultado ResultadoPersistenciaCancelamento = new(
        JobExecucaoResultadoCategoria.Persistencia,
        "Não foi possível registrar o cancelamento da execução.");

    private static readonly JobExecucaoResultado ResultadoEmailSucesso = new(
        JobExecucaoResultadoCategoria.Email,
        "E-mail enviado com sucesso.");

    private static readonly JobExecucaoResultado ResultadoEmailFalha = new(
        JobExecucaoResultadoCategoria.Email,
        "Não foi possível enviar o e-mail.");

    private static readonly JobExecucaoResultado ResultadoPersistenciaEmail = new(
        JobExecucaoResultadoCategoria.Persistencia,
        "Não foi possível registrar o envio de e-mail.");

    private static readonly IReadOnlySet<string> IndicesDeduplicacao = new HashSet<string>(StringComparer.Ordinal)
    {
        "IX_JobExecucao_IdJobAgendado_DataReferencia_Status_Executando",
        "IX_JobExecucao_IdJobAgendado_DataReferencia_Concluido"
    };

    private readonly IDbContextFactory<PaperFlowContext> _factory;

    public JobExecucaoService(IDbContextFactory<PaperFlowContext> factory) => _factory = factory;

    public async Task<ServiceResult<JobExecucaoModel>> IniciarAsync(
        int idJobAgendado,
        DateTime dataReferencia,
        JobAgendadoOrigem origem,
        string jobTrigger)
    {
        await using var context = await _factory.CreateDbContextAsync();

        if (!await context.JobsAgendados.AnyAsync(job => job.IdJobAgendado == idJobAgendado))
        {
            return ServiceResult<JobExecucaoModel>.Fail("Job agendado não encontrado.");
        }

        var referencia = PaperFlowTime.Normalize(new DateTime(
            dataReferencia.Year,
            dataReferencia.Month,
            dataReferencia.Day,
            dataReferencia.Hour,
            dataReferencia.Minute,
            0));
        var existente = await context.JobExecucoes.AnyAsync(execucao =>
            execucao.IdJobAgendado == idJobAgendado
            && execucao.DataReferencia == referencia
            && (execucao.Status == JobExecucaoStatus.Executando || execucao.Status == JobExecucaoStatus.Concluido));

        if (existente)
        {
            return ServiceResult<JobExecucaoModel>.Fail(ResultadoDuplicidade.MensagemSegura);
        }

        var execucao = new JobExecucaoModel
        {
            IdJobAgendado = idJobAgendado,
            DataReferencia = referencia,
            Origem = origem,
            IniciadoEm = PaperFlowTime.Now,
            Status = JobExecucaoStatus.Executando,
            JobTrigger = Limit(jobTrigger, 128),
            Resultado = Limit(ResultadoIniciado.MensagemSegura, 1000)
        };

        try
        {
            context.JobExecucoes.Add(execucao);
            var alteracoes = await context.SaveChangesAsync();
            return alteracoes > 0
                ? ServiceResult<JobExecucaoModel>.Ok(execucao)
                : ServiceResult<JobExecucaoModel>.Fail(ResultadoPersistenciaInicio.MensagemSegura);
        }
        catch (DbUpdateException ex)
        {
            var resultado = EhDuplicidadeExecucao(ex) ? ResultadoDuplicidade : ResultadoPersistenciaInicio;
            return ServiceResult<JobExecucaoModel>.Fail(resultado.MensagemSegura);
        }
    }

    public async Task<ServiceResult> ConcluirAsync(int idJobExecucao, JobExecucaoConclusao conclusao)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var agora = PaperFlowTime.Now;
        var duracao = await ObterDuracaoSegundosAsync(context, idJobExecucao, agora);
        var resultado = Limit(conclusao.Resultado, 1000) ?? ResultadoConclusao.MensagemSegura;

        try
        {
            var alteracoes = await context.JobExecucoes
                .Where(execucao =>
                    execucao.IdJobExecucao == idJobExecucao
                    && execucao.Status != JobExecucaoStatus.Concluido
                    && execucao.Status != JobExecucaoStatus.Falhou
                    && execucao.Status != JobExecucaoStatus.Cancelado)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(execucao => execucao.Status, JobExecucaoStatus.Concluido)
                    .SetProperty(execucao => execucao.FinalizadoEm, agora)
                    .SetProperty(execucao => execucao.DuracaoSegundos, duracao)
                    .SetProperty(execucao => execucao.QuantidadePedidos, conclusao.QuantidadePedidos)
                    .SetProperty(execucao => execucao.Pacotes, conclusao.Pacotes)
                    .SetProperty(execucao => execucao.ValorTotal, conclusao.ValorTotal)
                    .SetProperty(execucao => execucao.EnviouEmail, conclusao.EnviouEmail)
                    .SetProperty(execucao => execucao.Resultado, resultado)
                    .SetProperty(execucao => execucao.ErroDetalhes, (string)null));

            return alteracoes > 0
                ? ServiceResult.Ok(ResultadoConclusao.MensagemSegura)
                : await TransicaoNaoPermitidaAsync(context, idJobExecucao, "conclusão");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail(ResultadoPersistenciaConclusao.MensagemSegura);
        }
    }

    public Task<ServiceResult> FalharAsync(int idJobExecucao, string motivo) =>
        FalharAsync(idJobExecucao, ResultadoFalhaGenerica);

    public async Task<ServiceResult> FalharAsync(int idJobExecucao, JobExecucaoResultado resultado)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var agora = PaperFlowTime.Now;
        var duracao = await ObterDuracaoSegundosAsync(context, idJobExecucao, agora);
        var mensagem = Limit(resultado.MensagemSegura, 1000);

        try
        {
            var alteracoes = await context.JobExecucoes
                .Where(execucao =>
                    execucao.IdJobExecucao == idJobExecucao
                    && execucao.Status != JobExecucaoStatus.Concluido
                    && execucao.Status != JobExecucaoStatus.Falhou
                    && execucao.Status != JobExecucaoStatus.Cancelado)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(execucao => execucao.Status, JobExecucaoStatus.Falhou)
                    .SetProperty(execucao => execucao.FinalizadoEm, agora)
                    .SetProperty(execucao => execucao.DuracaoSegundos, duracao)
                    .SetProperty(execucao => execucao.Resultado, mensagem)
                    .SetProperty(execucao => execucao.ErroDetalhes, (string)null));

            return alteracoes > 0
                ? ServiceResult.Ok("Falha registrada no histórico.")
                : await TransicaoNaoPermitidaAsync(context, idJobExecucao, "falha");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail(ResultadoPersistenciaFalha.MensagemSegura);
        }
    }

    public async Task<ServiceResult> CancelarAsync(int idJobExecucao)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var agora = PaperFlowTime.Now;
        var duracao = await ObterDuracaoSegundosAsync(context, idJobExecucao, agora);

        try
        {
            var alteracoes = await context.JobExecucoes
                .Where(execucao =>
                    execucao.IdJobExecucao == idJobExecucao
                    && (execucao.Status == JobExecucaoStatus.Aguardando
                        || execucao.Status == JobExecucaoStatus.Executando))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(execucao => execucao.Status, JobExecucaoStatus.Cancelado)
                    .SetProperty(execucao => execucao.FinalizadoEm, agora)
                    .SetProperty(execucao => execucao.DuracaoSegundos, duracao)
                    .SetProperty(execucao => execucao.Resultado, ResultadoCancelamento.MensagemSegura)
                    .SetProperty(execucao => execucao.ErroDetalhes, (string)null));

            if (alteracoes > 0)
            {
                return ServiceResult.Ok(ResultadoCancelamento.MensagemSegura);
            }

            var status = await ObterStatusAsync(context, idJobExecucao);
            if (status == JobExecucaoStatus.Cancelado)
            {
                return ServiceResult.Ok(ResultadoCancelamento.MensagemSegura);
            }

            return status == null
                ? ServiceResult.Fail("Execução não encontrada.")
                : ServiceResult.Fail("Execução já encerrada; cancelamento ignorado.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail(ResultadoPersistenciaCancelamento.MensagemSegura);
        }
    }

    public async Task<ServiceResult> RegistrarEmailAsync(
        int idJobExecucao,
        string destinatario,
        string assunto,
        JobEmailStatus status,
        string erro)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var agora = PaperFlowTime.Now;
        var duracao = await ObterDuracaoSegundosAsync(context, idJobExecucao, agora);
        var enviado = status == JobEmailStatus.Enviado;
        var resultadoEmail = enviado ? ResultadoEmailSucesso : ResultadoEmailFalha;
        var mensagem = Limit(resultadoEmail.MensagemSegura, 1000);

        try
        {
            var alteracoes = enviado
                ? await context.JobExecucoes
                    .Where(execucao =>
                        execucao.IdJobExecucao == idJobExecucao
                        && execucao.Status != JobExecucaoStatus.Concluido
                        && execucao.Status != JobExecucaoStatus.Falhou
                        && execucao.Status != JobExecucaoStatus.Cancelado)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(execucao => execucao.EnviouEmail, true))
                : await context.JobExecucoes
                    .Where(execucao =>
                        execucao.IdJobExecucao == idJobExecucao
                        && execucao.Status != JobExecucaoStatus.Concluido
                        && execucao.Status != JobExecucaoStatus.Falhou
                        && execucao.Status != JobExecucaoStatus.Cancelado)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(execucao => execucao.EnviouEmail, false)
                        .SetProperty(execucao => execucao.Status, JobExecucaoStatus.Falhou)
                        .SetProperty(execucao => execucao.FinalizadoEm, agora)
                        .SetProperty(execucao => execucao.DuracaoSegundos, duracao)
                        .SetProperty(execucao => execucao.Resultado, mensagem)
                        .SetProperty(execucao => execucao.ErroDetalhes, (string)null));

            if (alteracoes == 0)
            {
                var statusAtual = await ObterStatusAsync(context, idJobExecucao);
                return statusAtual == null
                    ? ServiceResult.Fail("Execução não encontrada.")
                    : ServiceResult.Fail("Execução já encerrada; registro de e-mail ignorado.");
            }

            context.JobExecucaoEmails.Add(new JobExecucaoEmailModel
            {
                IdJobExecucao = idJobExecucao,
                Destinatario = Limit(destinatario, 128),
                Assunto = Limit(assunto, 255),
                Status = status,
                EnviadoEm = enviado ? agora : null,
                Erro = enviado ? null : Limit(resultadoEmail.MensagemSegura, 2000)
            });

            var gravados = await context.SaveChangesAsync();
            return gravados > 0
                ? ServiceResult.Ok(enviado
                    ? "Envio de e-mail registrado."
                    : "Falha de envio registrada no histórico.")
                : ServiceResult.Fail(ResultadoPersistenciaEmail.MensagemSegura);
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail(ResultadoPersistenciaEmail.MensagemSegura);
        }
    }

    public async Task<IReadOnlyList<JobExecucaoModel>> ListarAsync(int idJobAgendado)
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.JobExecucoes
            .AsNoTracking()
            .Include(execucao => execucao.Emails)
            .Where(execucao => execucao.IdJobAgendado == idJobAgendado)
            .OrderByDescending(execucao => execucao.IniciadoEm)
            .ThenByDescending(execucao => execucao.IdJobExecucao)
            .ToListAsync();
    }

    public async Task RecuperarExecucoesInterrompidasAsync()
    {
        await using var context = await _factory.CreateDbContextAsync();
        var agora = PaperFlowTime.Now;
        var limite = agora.AddHours(-1);
        var interrompidas = await context.JobExecucoes
            .AsNoTracking()
            .Where(execucao =>
                (execucao.Status == JobExecucaoStatus.Executando || execucao.Status == JobExecucaoStatus.Aguardando)
                && execucao.IniciadoEm < limite)
            .Select(execucao => new { execucao.IdJobExecucao, execucao.IniciadoEm })
            .ToListAsync();

        foreach (var execucao in interrompidas)
        {
            var duracao = (int)Math.Max(0, (agora - execucao.IniciadoEm).TotalSeconds);
            await context.JobExecucoes
                .Where(item =>
                    item.IdJobExecucao == execucao.IdJobExecucao
                    && (item.Status == JobExecucaoStatus.Executando || item.Status == JobExecucaoStatus.Aguardando))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, JobExecucaoStatus.Falhou)
                    .SetProperty(item => item.FinalizadoEm, agora)
                    .SetProperty(item => item.DuracaoSegundos, duracao)
                    .SetProperty(item => item.ErroDetalhes, "Execução interrompida pela aplicação.")
                    .SetProperty(item => item.Resultado, "A execução falhou."));
        }
    }

    private static async Task<ServiceResult> TransicaoNaoPermitidaAsync(
        PaperFlowContext context,
        int idJobExecucao,
        string operacao)
    {
        var status = await ObterStatusAsync(context, idJobExecucao);
        return status == null
            ? ServiceResult.Fail("Execução não encontrada.")
            : ServiceResult.Fail($"Execução já encerrada; {operacao} ignorada.");
    }

    private static async Task<int?> ObterDuracaoSegundosAsync(
        PaperFlowContext context,
        int idJobExecucao,
        DateTime agora)
    {
        var iniciadoEm = await context.JobExecucoes
            .AsNoTracking()
            .Where(execucao => execucao.IdJobExecucao == idJobExecucao)
            .Select(execucao => (DateTime?)execucao.IniciadoEm)
            .SingleOrDefaultAsync();

        return iniciadoEm.HasValue ? (int)Math.Max(0, (agora - iniciadoEm.Value).TotalSeconds) : null;
    }

    private static Task<JobExecucaoStatus?> ObterStatusAsync(PaperFlowContext context, int idJobExecucao) =>
        context.JobExecucoes
            .AsNoTracking()
            .Where(execucao => execucao.IdJobExecucao == idJobExecucao)
            .Select(execucao => (JobExecucaoStatus?)execucao.Status)
            .SingleOrDefaultAsync();

    private static bool EhDuplicidadeExecucao(DbUpdateException exception)
    {
        var pendentes = new Stack<Exception>();
        var visitados = new HashSet<Exception>();
        pendentes.Push(exception);

        while (pendentes.Count > 0)
        {
            var atual = pendentes.Pop();
            if (!visitados.Add(atual))
            {
                continue;
            }

            if (atual is PostgresException postgres
                && postgres.SqlState == PostgresErrorCodes.UniqueViolation
                && postgres.ConstraintName != null
                && IndicesDeduplicacao.Contains(postgres.ConstraintName))
            {
                return true;
            }

            if (atual.InnerException != null)
            {
                pendentes.Push(atual.InnerException);
            }

            if (atual is AggregateException aggregate)
            {
                foreach (var interna in aggregate.InnerExceptions)
                {
                    pendentes.Push(interna);
                }
            }
        }

        return false;
    }

    private static string Limit(string valor, int tamanho) =>
        string.IsNullOrWhiteSpace(valor) ? null : valor.Trim().Length <= tamanho ? valor.Trim() : valor.Trim()[..tamanho];
}
