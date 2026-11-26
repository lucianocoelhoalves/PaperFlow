using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;

namespace PaperFlow.Tests;

public class JobExecucaoServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private readonly TestAppClock _clock = new();
    private JobExecucaoService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _service = new JobExecucaoService(_database.Factory, _clock);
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

    private async Task<int> CriarExecucaoAsync(
        JobExecucaoStatus status,
        DateTime? iniciadoEm = null)
    {
        var id = await IdJobAsync();
        await _database.SeedAsync(new JobExecucaoModel
        {
            IdJobAgendado = id,
            DataReferencia = new DateTime(2026, 11, 23),
            IniciadoEm = iniciadoEm ?? PaperFlowTime.Now.AddMinutes(-5),
            Status = status,
            Resultado = "Execução iniciada."
        });

        return (await ListarAsync()).Single().IdJobExecucao;
    }

    private JobExecucaoService CriarServicoComFalha(Exception falha) =>
        new(new FabricaComFalha(_database.Options, falha), _clock);

    private static DbUpdateException CriarFalhaPostgres(string sqlState, string constraintName) =>
        new("Falha técnica de persistência.", new PostgresException(
            messageText: "detalhe técnico sensível",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: sqlState,
            constraintName: constraintName));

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
        Assert.Equal("Execução iniciada.", resultado.Value.Resultado);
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
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Executando, execucao.Status);
        Assert.Null(execucao.ErroDetalhes);
    }

    [Fact]
    public async Task IniciarAsync_ViolacaoUnicaDeDeduplicacao_DeveNegarComoDuplicidade()
    {
        var id = await IdJobAsync();
        var servico = CriarServicoComFalha(CriarFalhaPostgres(
            PostgresErrorCodes.UniqueViolation,
            "IX_JobExecucao_IdJobAgendado_DataReferencia_Status_Executando"));

        var resultado = await servico.IniciarAsync(
            id,
            new DateTime(2026, 11, 23, 9, 0, 0),
            JobAgendadoOrigem.Agendado,
            "trigger");

        Assert.False(resultado.Success);
        Assert.Equal(
            "Já existe uma execução em andamento ou concluída para a data de referência informada.",
            resultado.Message);
        Assert.Empty(await ListarAsync());
    }

    [Fact]
    public async Task IniciarAsync_ViolacaoUnicaForaDeduplicacao_DeveClassificarPersistencia()
    {
        var id = await IdJobAsync();
        var servico = CriarServicoComFalha(CriarFalhaPostgres(
            PostgresErrorCodes.UniqueViolation,
            "IX_JobAgendado_Nome"));

        var resultado = await servico.IniciarAsync(
            id,
            new DateTime(2026, 11, 23, 9, 0, 0),
            JobAgendadoOrigem.Agendado,
            "trigger");

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível iniciar a execução do job.", resultado.Message);
        Assert.DoesNotContain("Já existe", resultado.Message);
    }

    [Fact]
    public async Task IniciarAsync_FalhaPersistenciaGenerica_DeveClassificarPersistencia()
    {
        var id = await IdJobAsync();
        var servico = CriarServicoComFalha(
            new DbUpdateException("Falha técnica.", new InvalidOperationException("segredo")));

        var resultado = await servico.IniciarAsync(
            id,
            new DateTime(2026, 11, 23, 9, 0, 0),
            JobAgendadoOrigem.Agendado,
            "trigger");

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível iniciar a execução do job.", resultado.Message);
        Assert.DoesNotContain("segredo", resultado.Message);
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
        Assert.Null(execucao.ErroDetalhes);
        Assert.NotNull(execucao.FinalizadoEm);
    }

    [Fact]
    public async Task ConcluirAsync_ExecucaoJaConcluida_NaoDeveSobrescrever()
    {
        var id = await IdJobAsync();
        var inicio = await _service.IniciarAsync(id, new DateTime(2026, 11, 23), JobAgendadoOrigem.Agendado, "trigger");
        await _service.ConcluirAsync(inicio.Value.IdJobExecucao, new JobExecucaoConclusao
        {
            QuantidadePedidos = 3,
            Pacotes = 7,
            ValorTotal = 125.5,
            Resultado = "Primeiro resultado."
        });

        var resultado = await _service.ConcluirAsync(inicio.Value.IdJobExecucao, new JobExecucaoConclusao
        {
            QuantidadePedidos = 99,
            Pacotes = 99,
            ValorTotal = 999,
            Resultado = "Resultado sobrescrito."
        });

        Assert.False(resultado.Success);
        Assert.Equal("Execução já encerrada; conclusão ignorada.", resultado.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(3, execucao.QuantidadePedidos);
        Assert.Equal(7, execucao.Pacotes);
        Assert.Equal(125.5, execucao.ValorTotal);
        Assert.Equal("Primeiro resultado.", execucao.Resultado);
    }

    [Fact]
    public async Task FalharAsync_ExecucaoConcluida_NaoDeveMarcarFalha()
    {
        var id = await IdJobAsync();
        var inicio = await _service.IniciarAsync(id, new DateTime(2026, 11, 23), JobAgendadoOrigem.Agendado, "trigger");
        await _service.ConcluirAsync(inicio.Value.IdJobExecucao, new JobExecucaoConclusao
        {
            Resultado = "Relatório enviado."
        });

        var resultado = await _service.FalharAsync(
            inicio.Value.IdJobExecucao,
            new JobExecucaoResultado(JobExecucaoResultadoCategoria.Email, "Falha de e-mail."));

        Assert.False(resultado.Success);
        Assert.Equal("Execução já encerrada; falha ignorada.", resultado.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Concluido, execucao.Status);
        Assert.Equal("Relatório enviado.", execucao.Resultado);
        Assert.Null(execucao.ErroDetalhes);
    }

    [Fact]
    public async Task FalharAsync_ComResultadoSeguro_DevePersistirMensagemSegura()
    {
        var id = await IdJobAsync();
        var inicio = await _service.IniciarAsync(id, new DateTime(2026, 11, 23), JobAgendadoOrigem.Agendado, "trigger");

        var resultado = await _service.FalharAsync(
            inicio.Value.IdJobExecucao,
            new JobExecucaoResultado(
                JobExecucaoResultadoCategoria.ValidacaoNegocio,
                "Job agendado não encontrado.",
                "VAL-1",
                "correlacao-1"));

        Assert.True(resultado.Success);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.Equal("Job agendado não encontrado.", execucao.Resultado);
        Assert.Null(execucao.ErroDetalhes);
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
        Assert.Null(email.Erro);
    }

    [Fact]
    public async Task RegistrarEmailAsync_ComFalha_DeveRegistrarFalhaSeguraSemMarcarEnvio()
    {
        var id = await IdJobAsync();
        await _database.SeedAsync(new JobExecucaoModel
        {
            IdJobAgendado = id,
            DataReferencia = new DateTime(2026, 11, 23),
            IniciadoEm = PaperFlowTime.Now.AddMinutes(-5),
            Status = JobExecucaoStatus.Executando,
            QuantidadePedidos = 3,
            Pacotes = 7,
            ValorTotal = 125.5,
            Resultado = "Execução iniciada."
        });
        var idExecucao = (await ListarAsync()).Single().IdJobExecucao;

        var resultado = await _service.RegistrarEmailAsync(
            idExecucao,
            "destino@example.com",
            "Relatório",
            JobEmailStatus.Falhou,
            "MailKit 535 5.7.8 segredo de autorização");

        Assert.True(resultado.Success);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.False(execucao.EnviouEmail);
        Assert.Equal("Não foi possível enviar o e-mail.", execucao.Resultado);
        Assert.Null(execucao.ErroDetalhes);
        Assert.Equal(3, execucao.QuantidadePedidos);
        Assert.Equal(7, execucao.Pacotes);
        Assert.Equal(125.5, execucao.ValorTotal);
        var email = Assert.Single(execucao.Emails);
        Assert.Equal(JobEmailStatus.Falhou, email.Status);
        Assert.Null(email.EnviadoEm);
        Assert.Equal("Não foi possível enviar o e-mail.", email.Erro);
        Assert.DoesNotContain("segredo de autorização", email.Erro);
    }

    [Fact]
    public async Task RegistrarEmailAsync_ExecucaoConcluida_NaoDeveRegistrar()
    {
        var id = await IdJobAsync();
        var inicio = await _service.IniciarAsync(id, new DateTime(2026, 11, 23), JobAgendadoOrigem.Agendado, "trigger");
        await _service.ConcluirAsync(inicio.Value.IdJobExecucao, new JobExecucaoConclusao
        {
            Resultado = "Sem movimentação no período; e-mail não enviado conforme configuração."
        });

        var resultado = await _service.RegistrarEmailAsync(
            inicio.Value.IdJobExecucao,
            "destino@example.com",
            "Relatório",
            JobEmailStatus.Enviado,
            null);

        Assert.False(resultado.Success);
        Assert.Equal("Execução já encerrada; registro de e-mail ignorado.", resultado.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Concluido, execucao.Status);
        Assert.Empty(execucao.Emails);
    }

    [Fact]
    public async Task RegistrarEmailAsync_QuandoInsercaoDoHistoricoFalha_DeveReverterAtualizacao()
    {
        var id = await IdJobAsync();
        await _database.SeedAsync(new JobExecucaoModel
        {
            IdJobAgendado = id,
            DataReferencia = new DateTime(2026, 11, 23),
            IniciadoEm = PaperFlowTime.Now.AddMinutes(-5),
            Status = JobExecucaoStatus.Executando,
            QuantidadePedidos = 3,
            Pacotes = 7,
            ValorTotal = 125.5,
            Resultado = "Execução iniciada."
        });
        var idExecucao = (await ListarAsync()).Single().IdJobExecucao;

        await _database.ExecuteSqlAsync("""
            CREATE TRIGGER FalhaInsercaoEmail
            BEFORE INSERT ON "JobExecucaoEmail"
            BEGIN
                SELECT RAISE(ABORT, 'falha de inserção');
            END;
            """);

        var resultado = await _service.RegistrarEmailAsync(
            idExecucao,
            "destino@example.com",
            "Relatório",
            JobEmailStatus.Enviado,
            null);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível registrar o envio de e-mail.", resultado.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Executando, execucao.Status);
        Assert.False(execucao.EnviouEmail);
        Assert.Null(execucao.FinalizadoEm);
        Assert.Null(execucao.DuracaoSegundos);
        Assert.Equal("Execução iniciada.", execucao.Resultado);
        Assert.Empty(execucao.Emails);
    }

    [Fact]
    public async Task RegistrarEmailAsync_QuandoCommitFalha_DeveReverterAtualizacaoEHistorico()
    {
        var id = await IdJobAsync();
        await _database.SeedAsync(new JobExecucaoModel
        {
            IdJobAgendado = id,
            DataReferencia = new DateTime(2026, 11, 23),
            IniciadoEm = PaperFlowTime.Now.AddMinutes(-5),
            Status = JobExecucaoStatus.Executando,
            Resultado = "Execução iniciada."
        });
        var idExecucao = (await ListarAsync()).Single().IdJobExecucao;
        var servico = new JobExecucaoService(new FabricaComInterceptador(
            _database.Options,
            new InterceptadorFalhaCommit()), _clock);

        var resultado = await servico.RegistrarEmailAsync(
            idExecucao,
            "destino@example.com",
            "Relatório",
            JobEmailStatus.Enviado,
            null);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível registrar o envio de e-mail.", resultado.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Executando, execucao.Status);
        Assert.False(execucao.EnviouEmail);
        Assert.Null(execucao.FinalizadoEm);
        Assert.Empty(execucao.Emails);
    }

    [Fact]
    public void JobExecucaoStatus_DevePreservarValoresHistoricosEAdicionarCancelado()
    {
        Assert.Equal(0, (int)JobExecucaoStatus.Aguardando);
        Assert.Equal(1, (int)JobExecucaoStatus.Executando);
        Assert.Equal(2, (int)JobExecucaoStatus.Concluido);
        Assert.Equal(3, (int)JobExecucaoStatus.Falhou);
        Assert.Equal(4, (int)JobExecucaoStatus.Cancelado);
        Assert.Equal(5, Enum.GetValues<JobExecucaoStatus>().Length);
        Assert.Equal("Cancelado", new JobExecucaoModel { Status = JobExecucaoStatus.Cancelado }.StatusDescricao);
    }

    [Fact]
    public void Migration_AdicionarStatusCancelado_NaoDeveAlterarEsquema()
    {
        var tipo = typeof(PaperFlow.Migrations.AdicionarStatusCancelado);
        var migration = Activator.CreateInstance(tipo)!;
        var metodoUp = tipo.GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic);
        var metodoDown = tipo.GetMethod("Down", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(metodoUp);
        Assert.NotNull(metodoDown);

        var up = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        var down = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        metodoUp.Invoke(migration, new object[] { up });
        metodoDown.Invoke(migration, new object[] { down });

        Assert.Empty(up.Operations);
        Assert.Empty(down.Operations);
    }

    [Fact]
    public void Modelo_StatusCancelado_DeveSerMapeadoComoInteiroSemCheckConstraint()
    {
        using var context = _database.CreateContext();
        var script = context.Database.GenerateCreateScript();

        Assert.Contains("JobExecucao", script, StringComparison.Ordinal);
        Assert.Contains("Status", script, StringComparison.Ordinal);
        Assert.DoesNotContain("CHECK", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CancelarAsync_ExecucaoEmExecucao_DeveRegistrarCancelamentoSeguro()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);

        var resultado = await _service.CancelarAsync(idExecucao);

        Assert.True(resultado.Success);
        Assert.Equal("Execução cancelada.", resultado.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Cancelado, execucao.Status);
        Assert.Equal("Execução cancelada.", execucao.Resultado);
        Assert.Null(execucao.ErroDetalhes);
        Assert.NotNull(execucao.FinalizadoEm);
        Assert.NotNull(execucao.DuracaoSegundos);
    }

    [Fact]
    public async Task CancelarAsync_ExecucaoAguardando_DeveRegistrarCancelamento()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Aguardando);

        var resultado = await _service.CancelarAsync(idExecucao);

        Assert.True(resultado.Success);
        Assert.Equal(JobExecucaoStatus.Cancelado, Assert.Single(await ListarAsync()).Status);
    }

    [Fact]
    public async Task CancelarAsync_ExecucaoJaCancelada_DeveSerIdempotente()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Cancelado);
        var antes = Assert.Single(await ListarAsync());

        var resultado = await _service.CancelarAsync(idExecucao);

        Assert.True(resultado.Success);
        var depois = Assert.Single(await ListarAsync());
        Assert.Equal(antes.Status, depois.Status);
        Assert.Equal(antes.Resultado, depois.Resultado);
        Assert.Equal(antes.FinalizadoEm, depois.FinalizadoEm);
    }

    [Fact]
    public async Task CancelarAsync_ExecucaoConcluida_NaoDeveSobrescrever()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Concluido);
        var antes = Assert.Single(await ListarAsync());

        var resultado = await _service.CancelarAsync(idExecucao);

        Assert.False(resultado.Success);
        Assert.Equal("Execução já encerrada; cancelamento ignorado.", resultado.Message);
        var depois = Assert.Single(await ListarAsync());
        Assert.Equal(antes.Status, depois.Status);
        Assert.Equal(antes.Resultado, depois.Resultado);
    }

    [Fact]
    public async Task CancelarAsync_ExecucaoInexistente_DeveRetornarFalha()
    {
        var resultado = await _service.CancelarAsync(9999);

        Assert.False(resultado.Success);
        Assert.Equal("Execução não encontrada.", resultado.Message);
    }

    [Fact]
    public async Task CancelarAsync_AposConclusaoPersistida_ConclusaoVenceCancelamento()
    {
        var id = await IdJobAsync();
        var inicio = await _service.IniciarAsync(id, new DateTime(2026, 11, 23), JobAgendadoOrigem.Agendado, "trigger");
        await _service.ConcluirAsync(inicio.Value.IdJobExecucao, new JobExecucaoConclusao
        {
            Resultado = "Conclusão persistida."
        });

        var cancelamento = await _service.CancelarAsync(inicio.Value.IdJobExecucao);

        Assert.False(cancelamento.Success);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Concluido, execucao.Status);
        Assert.Equal("Conclusão persistida.", execucao.Resultado);
    }

    [Fact]
    public async Task CancelarAsync_AposCancelamentoPersistido_ConclusaoEFalhaNaoSobrescrevem()
    {
        var id = await IdJobAsync();
        var inicio = await _service.IniciarAsync(id, new DateTime(2026, 11, 23), JobAgendadoOrigem.Agendado, "trigger");
        var cancelamento = await _service.CancelarAsync(inicio.Value.IdJobExecucao);
        Assert.True(cancelamento.Success);

        var conclusao = await _service.ConcluirAsync(inicio.Value.IdJobExecucao, new JobExecucaoConclusao
        {
            Resultado = "Conclusão posterior."
        });
        var falha = await _service.FalharAsync(
            inicio.Value.IdJobExecucao,
            new JobExecucaoResultado(JobExecucaoResultadoCategoria.Email, "Falha posterior."));

        Assert.False(conclusao.Success);
        Assert.Equal("Execução já encerrada; conclusão ignorada.", conclusao.Message);
        Assert.False(falha.Success);
        Assert.Equal("Execução já encerrada; falha ignorada.", falha.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Cancelado, execucao.Status);
        Assert.Equal("Execução cancelada.", execucao.Resultado);
    }

    [Fact]
    public async Task RegistrarEmailAsync_ExecucaoCancelada_NaoDeveRegistrar()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Cancelado);

        var resultado = await _service.RegistrarEmailAsync(
            idExecucao,
            "destino@example.com",
            "Relatório",
            JobEmailStatus.Enviado,
            null);

        Assert.False(resultado.Success);
        Assert.Equal("Execução já encerrada; registro de e-mail ignorado.", resultado.Message);
        Assert.Empty(Assert.Single(await ListarAsync()).Emails);
    }

    [Fact]
    public async Task RecuperarExecucoesInterrompidasAsync_NaoDeveAlterarExecucoesCanceladas()
    {
        var id = await IdJobAsync();
        var agora = PaperFlowTime.Now;
        await _database.SeedAsync(new JobExecucaoModel
        {
            IdJobAgendado = id,
            DataReferencia = agora.AddDays(-1),
            IniciadoEm = agora.AddHours(-2),
            Status = JobExecucaoStatus.Cancelado,
            Resultado = "Execução cancelada."
        });

        await _service.RecuperarExecucoesInterrompidasAsync();

        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Cancelado, execucao.Status);
        Assert.Equal("Execução cancelada.", execucao.Resultado);
    }

    [Fact]
    public async Task RecuperarExecucoesInterrompidasAsync_DeveFalharApenasExecucoesAntigas()
    {
        var id = await IdJobAsync();
        var agora = _clock.Now;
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

    [Fact]
    public async Task RecuperarExecucoesInterrompidasAsync_DeveRespeitarTodosOsEstadosETolerancia()
    {
        var id = await IdJobAsync();
        var agora = _clock.Now;
        var antigo = agora.AddHours(-2);
        var recente = agora.AddMinutes(-5);

        static JobExecucaoModel NovaExecucao(
            int idJobAgendado,
            DateTime referencia,
            DateTime iniciadoEm,
            JobExecucaoStatus status,
            string? resultado = null) => new()
            {
                IdJobAgendado = idJobAgendado,
                DataReferencia = referencia,
                IniciadoEm = iniciadoEm,
                Status = status,
                Resultado = resultado
            };

        await _database.SeedAsync(
            NovaExecucao(id, new DateTime(2026, 11, 1), antigo, JobExecucaoStatus.Aguardando),
            NovaExecucao(id, new DateTime(2026, 11, 2), antigo, JobExecucaoStatus.Executando),
            NovaExecucao(id, new DateTime(2026, 11, 3), antigo, JobExecucaoStatus.Concluido, "Concluído."),
            NovaExecucao(id, new DateTime(2026, 11, 4), antigo, JobExecucaoStatus.Falhou, "Falhou."),
            NovaExecucao(id, new DateTime(2026, 11, 5), antigo, JobExecucaoStatus.Cancelado, "Execução cancelada."),
            NovaExecucao(id, new DateTime(2026, 11, 6), recente, JobExecucaoStatus.Executando),
            NovaExecucao(id, new DateTime(2026, 11, 7), recente, JobExecucaoStatus.Aguardando));

        await _service.RecuperarExecucoesInterrompidasAsync();

        var execucoes = await ListarAsync();
        Assert.Equal(7, execucoes.Count);
        var porReferencia = execucoes.ToDictionary(item => item.DataReferencia.Date);
        foreach (var dia in new[] { 1, 2 })
        {
            var recuperada = porReferencia[new DateTime(2026, 11, dia)];
            Assert.Equal(JobExecucaoStatus.Falhou, recuperada.Status);
            Assert.Equal("Execução interrompida pela aplicação.", recuperada.ErroDetalhes);
            Assert.Equal("A execução falhou.", recuperada.Resultado);
            Assert.NotNull(recuperada.FinalizadoEm);
            Assert.NotNull(recuperada.DuracaoSegundos);
        }

        Assert.Equal(JobExecucaoStatus.Concluido, porReferencia[new DateTime(2026, 11, 3)].Status);
        Assert.Equal(JobExecucaoStatus.Falhou, porReferencia[new DateTime(2026, 11, 4)].Status);
        Assert.Equal(JobExecucaoStatus.Cancelado, porReferencia[new DateTime(2026, 11, 5)].Status);
        Assert.Equal(JobExecucaoStatus.Executando, porReferencia[new DateTime(2026, 11, 6)].Status);
        Assert.Equal(JobExecucaoStatus.Aguardando, porReferencia[new DateTime(2026, 11, 7)].Status);
        Assert.DoesNotContain(execucoes, item =>
            item.DataReferencia.Day >= 3 && item.ErroDetalhes == "Execução interrompida pela aplicação.");
    }

    [Fact]
    public async Task RecuperarExecucoesInterrompidasAsync_QuandoPersistenciaFalha_DevePropagarSemAlterarEstado()
    {
        var id = await IdJobAsync();
        await _database.SeedAsync(new JobExecucaoModel
        {
            IdJobAgendado = id,
            DataReferencia = new DateTime(2026, 11, 23),
            IniciadoEm = _clock.Now.AddHours(-2),
            Status = JobExecucaoStatus.Executando,
            Resultado = "Execução iniciada."
        });
        var interceptador = new InterceptadorAtualizacaoExecucao
        {
            Falha = new DbUpdateException("Falha técnica de persistência.")
        };
        var servico = new JobExecucaoService(new FabricaComInterceptador(_database.Options, interceptador), _clock);

        await Assert.ThrowsAsync<DbUpdateException>(() => servico.RecuperarExecucoesInterrompidasAsync());

        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Executando, execucao.Status);
        Assert.Null(execucao.ErroDetalhes);
        Assert.Null(execucao.FinalizadoEm);
    }

    [Fact]
    public async Task RecuperarExecucoesInterrompidasAsync_ViaInterfaceEspecifica_DevePreservarComportamentoEIdempotencia()
    {
        var id = await IdJobAsync();
        await _database.SeedAsync(new JobExecucaoModel
        {
            IdJobAgendado = id,
            DataReferencia = new DateTime(2026, 11, 23),
            IniciadoEm = _clock.Now.AddHours(-2),
            Status = JobExecucaoStatus.Executando,
            Resultado = "Execução iniciada."
        });
        IJobExecucaoRecuperacao recuperacao = _service;

        await recuperacao.RecuperarExecucoesInterrompidasAsync();

        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.Equal("Execução interrompida pela aplicação.", execucao.ErroDetalhes);
        var finalizadoEm = execucao.FinalizadoEm;

        await recuperacao.RecuperarExecucoesInterrompidasAsync();

        execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.Equal(finalizadoEm, execucao.FinalizadoEm);
    }

    private sealed class FabricaComFalha : IDbContextFactory<PaperFlowContext>
    {
        private readonly DbContextOptions<PaperFlowContext> _options;
        private readonly Exception _falha;

        public FabricaComFalha(DbContextOptions<PaperFlowContext> options, Exception falha)
        {
            _options = options;
            _falha = falha;
        }

        public PaperFlowContext CreateDbContext() => new ContextoComFalha(_options, _falha);

        public Task<PaperFlowContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class ContextoComFalha : PaperFlowContext
    {
        private readonly Exception _falha;

        public ContextoComFalha(DbContextOptions<PaperFlowContext> options, Exception falha) : base(options) =>
            _falha = falha;

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<int>(_falha);
    }
}
