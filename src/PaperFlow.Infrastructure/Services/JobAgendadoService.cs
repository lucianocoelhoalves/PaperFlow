using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PaperFlow.Models;
using PaperFlow.Observability;
using PaperFlow.Services.Enums;
using PaperFlow.Validators;

namespace PaperFlow.Services;

public sealed class JobAgendadoService : IJobAgendadoService, IJobAgendadoConsulta
{
    private const string MensagemFalhaSincronizacao =
        "Os dados do job foram salvos, mas a sincronização do agendamento falhou. " +
        "O agendamento pode não estar ativo até a próxima inicialização.";

    private readonly IDbContextFactory<PaperFlowContext> _factory;
    private readonly JobAgendadoValidator _validator;
    private readonly IJobSchedulerOperacoesInternas _scheduler;
    private readonly IJobSchedulerConsulta _consulta;
    private readonly JobSchedulerSerialization _serializacao;
    private readonly IAppClock _clock;
    private readonly ILogger<JobAgendadoService> _logger;

    public JobAgendadoService(
        IDbContextFactory<PaperFlowContext> factory,
        JobAgendadoValidator validator,
        IJobSchedulerOperacoesInternas scheduler,
        IJobSchedulerConsulta consulta,
        JobSchedulerSerialization serializacao,
        IAppClock clock,
        ILogger<JobAgendadoService> logger)
    {
        _factory = factory;
        _validator = validator;
        _scheduler = scheduler;
        _consulta = consulta;
        _serializacao = serializacao;
        _clock = clock;
        _logger = logger;
    }

    public async Task<IReadOnlyList<JobAgendadoModel>> ListarAsync()
    {
        await using var context = await _factory.CreateDbContextAsync();
        var jobs = await context.JobsAgendados
            .AsNoTracking()
            .OrderBy(job => job.Nome)
            .ToListAsync();

        if (jobs.Count == 0)
        {
            return jobs;
        }

        var ids = jobs.Select(job => job.IdJobAgendado).ToList();
        var resumos = await context.JobExecucoes
            .AsNoTracking()
            .Where(execucao => ids.Contains(execucao.IdJobAgendado))
            .GroupBy(execucao => execucao.IdJobAgendado)
            .Select(grupo => new
            {
                IdJobAgendado = grupo.Key,
                UltimaExecucao = grupo.Max(execucao => (DateTime?)execucao.IniciadoEm),
                PossuiExecucoes = grupo.Any()
            })
            .ToDictionaryAsync(item => item.IdJobAgendado);

        var emExecucao = await context.JobExecucoes
            .AsNoTracking()
            .Where(execucao => ids.Contains(execucao.IdJobAgendado)
                && (execucao.Status == JobExecucaoStatus.Executando || execucao.Status == JobExecucaoStatus.Aguardando))
            .Select(execucao => execucao.IdJobAgendado)
            .Distinct()
            .ToHashSetAsync();

        var agendamentos = await _consulta.ObterAgendamentosAsync(ids);

        foreach (var job in jobs)
        {
            if (resumos.TryGetValue(job.IdJobAgendado, out var resumo))
            {
                job.UltimaExecucao = resumo.UltimaExecucao;
                job.PodeExcluir = !resumo.PossuiExecucoes;
            }

            if (!agendamentos.TryGetValue(job.IdJobAgendado, out var agendamento))
            {
                job.Estado = ObterEstado(job, emExecucao, null);
                continue;
            }

            job.ProximaExecucao = agendamento.ProximaExecucaoUtc.HasValue
                ? PaperFlowTime.ParaHorarioLocal(agendamento.ProximaExecucaoUtc.Value)
                : null;
            job.Estado = ObterEstado(job, emExecucao, agendamento.Estado);
        }

        return jobs;
    }

    public async Task<IReadOnlyDictionary<int, string>> ObterEstadosAsync()
    {
        var jobs = await ListarAsync();
        return jobs.ToDictionary(job => job.IdJobAgendado, job => job.Estado ?? "Agendado");
    }

    public async Task<JobAgendadoModel> ObterAsync(int id)
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.JobsAgendados.AsNoTracking().FirstOrDefaultAsync(job => job.IdJobAgendado == id);
    }

    public async Task<ServiceResult<JobAgendadoModel>> SalvarAsync(JobAgendadoModel job, bool inclusao)
    {
        using var serializacao = await _serializacao.EnterAsync();

        var erros = _validator.Validate(job, inclusao);
        if (erros.HasErrors)
        {
            return ServiceResult<JobAgendadoModel>.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        await using var context = await _factory.CreateDbContextAsync();
        var nome = job.Nome.Trim();
        var email = job.Email.Trim();

        if (await context.JobsAgendados.AnyAsync(item =>
                item.Nome.ToLower() == nome.ToLower() &&
                (inclusao || item.IdJobAgendado != job.IdJobAgendado)))
        {
            erros.AddError(nameof(job.Nome), "Já existe um job com este nome.");
            return ServiceResult<JobAgendadoModel>.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        var agora = _clock.Now;
        JobAgendadoModel entidade;

        if (inclusao)
        {
            entidade = new JobAgendadoModel
            {
                Nome = nome,
                Email = email,
                Tipo = JobAgendadoTipo.MovimentoPedidos,
                Frequencia = job.Frequencia,
                HoraDiaria = NormalizarHora(job.HoraDiaria),
                DiasSemana = NormalizarDiasSemana(job.DiasSemana),
                IntervaloMinutos = job.Frequencia == JobAgendadoFrequencia.Intervalo ? job.IntervaloMinutos : null,
                Ativo = job.Ativo,
                EnviarSemMovimentacao = job.EnviarSemMovimentacao,
                DataCriacao = agora,
                DataAtualizacao = agora
            };
            context.JobsAgendados.Add(entidade);
        }
        else
        {
            entidade = await context.JobsAgendados.FirstOrDefaultAsync(item => item.IdJobAgendado == job.IdJobAgendado);
            if (entidade == null)
            {
                return ServiceResult<JobAgendadoModel>.Fail("Job agendado não encontrado.");
            }

            entidade.Nome = nome;
            entidade.Email = email;
            entidade.Frequencia = job.Frequencia;
            entidade.HoraDiaria = NormalizarHora(job.HoraDiaria);
            entidade.DiasSemana = NormalizarDiasSemana(job.DiasSemana);
            entidade.IntervaloMinutos = job.Frequencia == JobAgendadoFrequencia.Intervalo ? job.IntervaloMinutos : null;
            entidade.Ativo = job.Ativo;
            entidade.EnviarSemMovimentacao = job.EnviarSemMovimentacao;
            entidade.DataAtualizacao = agora;
        }

        try
        {
            await context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return ServiceResult<JobAgendadoModel>.Fail("Não foi possível salvar o job agendado.");
        }

        var sincronizado = await SincronizarAsync(entidade, inclusao ? "Criacao" : "Alteracao");
        return sincronizado
            ? ServiceResult<JobAgendadoModel>.Ok(entidade, inclusao
                ? "Job agendado criado com sucesso."
                : "Job agendado alterado com sucesso.")
            : ServiceResult<JobAgendadoModel>.Fail(MensagemFalhaSincronizacao);
    }

    public async Task<ServiceResult> ExcluirAsync(int id)
    {
        using var serializacao = await _serializacao.EnterAsync();

        await using var context = await _factory.CreateDbContextAsync();
        var job = await context.JobsAgendados
            .Include(item => item.Execucoes)
            .FirstOrDefaultAsync(item => item.IdJobAgendado == id);

        if (job == null)
        {
            return ServiceResult.Fail("Job agendado não encontrado.");
        }

        if (job.Execucoes.Count > 0)
        {
            return ServiceResult.Fail("Não é possível excluir o job: existe histórico de execuções vinculado.");
        }

        try
        {
            await _scheduler.RemoverAsync(id);
        }
        catch (Exception)
        {
            return ServiceResult.Fail("Não foi possível remover o agendamento do job.");
        }

        context.JobsAgendados.Remove(job);
        try
        {
            await context.SaveChangesAsync();
            return ServiceResult.Ok("Job agendado excluído com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível excluir o job agendado.");
        }
    }

    public async Task<ServiceResult> AlternarAtivoAsync(int id, bool ativo)
    {
        using var serializacao = await _serializacao.EnterAsync();

        await using var context = await _factory.CreateDbContextAsync();
        var job = await context.JobsAgendados.FirstOrDefaultAsync(item => item.IdJobAgendado == id);
        if (job == null)
        {
            return ServiceResult.Fail("Job agendado não encontrado.");
        }

        job.Ativo = ativo;
        job.DataAtualizacao = _clock.Now;

        try
        {
            await context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível alterar o status do job.");
        }

        var sincronizado = await SincronizarAsync(job, ativo ? "Ativacao" : "Desativacao");
        return sincronizado
            ? ServiceResult.Ok(ativo
                ? "Job ativado com sucesso."
                : "Job desativado com sucesso.")
            : ServiceResult.Fail(MensagemFalhaSincronizacao);
    }

    public async Task<JobPainelModel> ObterPainelAsync()
    {
        await using var context = await _factory.CreateDbContextAsync();
        var hoje = _clock.Now.Date;
        var limite = hoje.AddDays(-7);
        var ids = await context.JobsAgendados.Select(job => job.IdJobAgendado).ToListAsync();
        var agendamentos = await _consulta.ObterAgendamentosAsync(ids);

        return new JobPainelModel
        {
            JobsAtivos = await context.JobsAgendados.CountAsync(job => job.Ativo),
            ExecucoesHoje = await context.JobExecucoes.CountAsync(execucao => execucao.IniciadoEm >= hoje),
            ProximaExecucao = agendamentos.Values
                .Where(item => item.ProximaExecucaoUtc.HasValue)
                .Select(item => PaperFlowTime.ParaHorarioLocal(item.ProximaExecucaoUtc.Value))
                .OrderBy(item => item)
                .FirstOrDefault(),
            FalhasPeriodo = await context.JobExecucoes.CountAsync(execucao =>
                execucao.Status == JobExecucaoStatus.Falhou && execucao.IniciadoEm >= limite)
        };
    }

    private async Task<bool> SincronizarAsync(JobAgendadoModel job, string operacao)
    {
        try
        {
            await _scheduler.SincronizarAsync(job);
            return true;
        }
        catch (Exception ex)
        {
            var campos = ExceptionLogging.ObterCampos(ex);
            _logger.LogError(
                "Falha ao sincronizar agendamento do Quartz após persistência. Operacao={Operacao}; IdJobAgendado={IdJobAgendado}; ExceptionType={ExceptionType}; DatabaseExceptionType={DatabaseExceptionType}; SqlState={SqlState}",
                operacao,
                job.IdJobAgendado,
                campos.ExceptionType,
                campos.DatabaseExceptionType,
                campos.SqlState);
            return false;
        }
    }

    private static string ObterEstado(JobAgendadoModel job, ISet<int> emExecucao, string estadoAgendamento)
    {
        if (!job.Ativo)
        {
            return "Inativo";
        }

        return emExecucao.Contains(job.IdJobAgendado) ? "Em execução" : estadoAgendamento;
    }

    private static TimeSpan NormalizarHora(TimeSpan hora) =>
        new(hora.Hours, hora.Minutes, 0);

    private static string NormalizarDiasSemana(string dias)
    {
        var normalizados = (dias ?? string.Empty)
            .Where(caracter => caracter is >= '0' and <= '6')
            .Distinct()
            .OrderBy(caracter => caracter)
            .ToArray();

        return normalizados.Length == 0 ? "12345" : new string(normalizados);
    }
}
