using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services.Enums;

namespace PaperFlow.Services;

public sealed class JobExecucaoService : IJobExecucaoService
{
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
            return ServiceResult<JobExecucaoModel>.Fail(
                "Já existe uma execução em andamento ou concluída para a data de referência informada.");
        }

        var execucao = new JobExecucaoModel
        {
            IdJobAgendado = idJobAgendado,
            DataReferencia = referencia,
            Origem = origem,
            IniciadoEm = PaperFlowTime.Now,
            Status = JobExecucaoStatus.Executando,
            JobTrigger = Limit(jobTrigger, 128)
        };

        try
        {
            context.JobExecucoes.Add(execucao);
            await context.SaveChangesAsync();
            return ServiceResult<JobExecucaoModel>.Ok(execucao);
        }
        catch (DbUpdateException)
        {
            return ServiceResult<JobExecucaoModel>.Fail(
                "Já existe uma execução em andamento ou concluída para a data de referência informada.");
        }
    }

    public async Task<ServiceResult> ConcluirAsync(int idJobExecucao, JobExecucaoConclusao conclusao)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var execucao = await context.JobExecucoes.FirstOrDefaultAsync(item => item.IdJobExecucao == idJobExecucao);
        if (execucao == null)
        {
            return ServiceResult.Fail("Execução não encontrada.");
        }

        var agora = PaperFlowTime.Now;
        execucao.Status = JobExecucaoStatus.Concluido;
        execucao.FinalizadoEm = agora;
        execucao.DuracaoSegundos = (int)Math.Max(0, (agora - execucao.IniciadoEm).TotalSeconds);
        execucao.QuantidadePedidos = conclusao.QuantidadePedidos;
        execucao.Pacotes = conclusao.Pacotes;
        execucao.ValorTotal = conclusao.ValorTotal;
        execucao.EnviouEmail = conclusao.EnviouEmail;
        execucao.Resultado = Limit(conclusao.Resultado, 1000);
        execucao.ErroDetalhes = null;

        try
        {
            await context.SaveChangesAsync();
            return ServiceResult.Ok("Execução concluída com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível registrar a conclusão da execução.");
        }
    }

    public async Task<ServiceResult> FalharAsync(int idJobExecucao, string motivo)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var execucao = await context.JobExecucoes.FirstOrDefaultAsync(item => item.IdJobExecucao == idJobExecucao);
        if (execucao == null)
        {
            return ServiceResult.Fail("Execução não encontrada.");
        }

        var agora = PaperFlowTime.Now;
        execucao.Status = JobExecucaoStatus.Falhou;
        execucao.FinalizadoEm = agora;
        execucao.DuracaoSegundos = (int)Math.Max(0, (agora - execucao.IniciadoEm).TotalSeconds);
        execucao.ErroDetalhes = Limit(motivo, 4000);
        execucao.Resultado = "A execução falhou.";

        try
        {
            await context.SaveChangesAsync();
            return ServiceResult.Ok("Falha registrada no histórico.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível registrar a falha da execução.");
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
        var execucao = await context.JobExecucoes.FirstOrDefaultAsync(item => item.IdJobExecucao == idJobExecucao);
        if (execucao == null)
        {
            return ServiceResult.Fail("Execução não encontrada.");
        }

        context.JobExecucaoEmails.Add(new JobExecucaoEmailModel
        {
            IdJobExecucao = idJobExecucao,
            Destinatario = Limit(destinatario, 128),
            Assunto = Limit(assunto, 255),
            Status = status,
            EnviadoEm = status == JobEmailStatus.Enviado ? PaperFlowTime.Now : null,
            Erro = Limit(erro, 2000)
        });

        if (status == JobEmailStatus.Enviado)
        {
            execucao.EnviouEmail = true;
        }

        try
        {
            await context.SaveChangesAsync();
            return ServiceResult.Ok("Envio de e-mail registrado.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível registrar o envio de e-mail.");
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
        var limite = PaperFlowTime.Now.AddHours(-1);
        var interrompidas = await context.JobExecucoes
            .Where(execucao =>
                (execucao.Status == JobExecucaoStatus.Executando || execucao.Status == JobExecucaoStatus.Aguardando)
                && execucao.IniciadoEm < limite)
            .ToListAsync();

        if (interrompidas.Count == 0)
        {
            return;
        }

        foreach (var execucao in interrompidas)
        {
            execucao.Status = JobExecucaoStatus.Falhou;
            execucao.FinalizadoEm = PaperFlowTime.Now;
            execucao.DuracaoSegundos = (int)Math.Max(0, (execucao.FinalizadoEm.Value - execucao.IniciadoEm).TotalSeconds);
            execucao.ErroDetalhes = "Execução interrompida pela aplicação.";
            execucao.Resultado = "A execução falhou.";
        }

        await context.SaveChangesAsync();
    }

    private static string Limit(string valor, int tamanho) =>
        string.IsNullOrWhiteSpace(valor) ? null : valor.Trim().Length <= tamanho ? valor.Trim() : valor.Trim()[..tamanho];
}
