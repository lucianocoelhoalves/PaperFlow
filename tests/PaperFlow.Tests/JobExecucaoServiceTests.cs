using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;

namespace PaperFlow.Tests;

public class JobExecucaoServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private JobExecucaoService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _service = new JobExecucaoService(_database.Factory);
        return _database.SeedAsync(new JobAgendadoModel
        {
            Nome = "Job de teste",
            Email = "teste@example.com"
        });
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    private async Task<int> IdJobAsync()
    {
        await using var context = _database.CreateContext();
        return await context.JobsAgendados.Select(job => job.IdJobAgendado).SingleAsync();
    }

    private async Task<List<JobExecucaoModel>> ListarAsync()
    {
        await using var context = _database.CreateContext();
        return await context.JobExecucoes.AsNoTracking().Include(item => item.Emails).ToListAsync();
    }

    [Fact]
    public async Task IniciarAsync_PrimeiraExecucao_DeveRegistrarEmExecucao()
    {
        var id = await IdJobAsync();

        var resultado = await _service.IniciarAsync(
            id,
            new DateTime(2026, 11, 23, 10, 30, 45),
            JobAgendadoOrigem.Agendado,
            "paperflow-triggers.job");

        Assert.True(resultado.Success);
        Assert.NotNull(resultado.Value);
        Assert.Equal(JobExecucaoStatus.Executando, resultado.Value.Status);
        Assert.Equal(new DateTime(2026, 11, 23, 10, 30, 0), resultado.Value.DataReferencia);
        Assert.Single(await ListarAsync());
    }

    [Fact]
    public async Task IniciarAsync_ReferenciaRepetida_DeveNegarNovaExecucao()
    {
        var id = await IdJobAsync();
        var referencia = new DateTime(2026, 11, 23, 8, 0, 0);
        await _service.IniciarAsync(id, referencia, JobAgendadoOrigem.Agendado, "trigger-1");

        var resultado = await _service.IniciarAsync(id, referencia, JobAgendadoOrigem.Manual, "trigger-2");

        Assert.False(resultado.Success);
        Assert.Equal(
            "Já existe uma execução em andamento ou concluída para a data de referência informada.",
            resultado.Message);
        Assert.Single(await ListarAsync());
    }

    [Fact]
    public async Task ConcluirAsync_DeveRegistrarResultadoECompararTotais()
    {
        var id = await IdJobAsync();
        var inicio = await _service.IniciarAsync(id, new DateTime(2026, 11, 23), JobAgendadoOrigem.Agendado, "trigger");

        var resultado = await _service.ConcluirAsync(inicio.Value.IdJobExecucao, new JobExecucaoConclusao
        {
            QuantidadePedidos = 3,
            Pacotes = 7,
            ValorTotal = 125.5,
            EnviouEmail = true,
            Resultado = "Relatório enviado."
        });

        Assert.True(resultado.Success);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Concluido, execucao.Status);
        Assert.Equal(3, execucao.QuantidadePedidos);
        Assert.Equal(7, execucao.Pacotes);
        Assert.Equal(125.5, execucao.ValorTotal);
        Assert.True(execucao.EnviouEmail);
        Assert.Equal("Relatório enviado.", execucao.Resultado);
        Assert.NotNull(execucao.FinalizadoEm);
    }

    [Fact]
    public async Task RegistrarEmailAsync_ComSucesso_DeveMarcarExecucaoComEnvio()
    {
        var id = await IdJobAsync();
        var inicio = await _service.IniciarAsync(id, new DateTime(2026, 11, 23), JobAgendadoOrigem.Manual, "trigger");

        var resultado = await _service.RegistrarEmailAsync(
            inicio.Value.IdJobExecucao,
            "destino@example.com",
            "Relatório",
            JobEmailStatus.Enviado,
            null);

        Assert.True(resultado.Success);
        var execucao = Assert.Single(await ListarAsync());
        Assert.True(execucao.EnviouEmail);
        var email = Assert.Single(execucao.Emails);
        Assert.Equal("destino@example.com", email.Destinatario);
        Assert.Equal(JobEmailStatus.Enviado, email.Status);
        Assert.NotNull(email.EnviadoEm);
    }

    [Fact]
    public async Task RecuperarExecucoesInterrompidasAsync_DeveFalharApenasExecucoesAntigas()
    {
        var id = await IdJobAsync();
        var agora = PaperFlowTime.Now;
        await _database.SeedAsync(
            new JobExecucaoModel
            {
                IdJobAgendado = id,
                DataReferencia = agora.AddDays(-1),
                IniciadoEm = agora.AddHours(-2),
                Status = JobExecucaoStatus.Executando
            },
            new JobExecucaoModel
            {
                IdJobAgendado = id,
                DataReferencia = agora,
                IniciadoEm = agora.AddMinutes(-5),
                Status = JobExecucaoStatus.Executando
            });

        await _service.RecuperarExecucoesInterrompidasAsync();

        var execucoes = await ListarAsync();
        Assert.Equal(2, execucoes.Count);
        Assert.Single(execucoes, item => item.Status == JobExecucaoStatus.Falhou);
        Assert.Single(execucoes, item => item.Status == JobExecucaoStatus.Executando);
        Assert.Contains(execucoes, item => item.ErroDetalhes == "Execução interrompida pela aplicação.");
    }
}
