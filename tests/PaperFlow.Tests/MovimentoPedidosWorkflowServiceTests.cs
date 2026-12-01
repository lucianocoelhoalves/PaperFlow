using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;

namespace PaperFlow.Tests;

public class MovimentoPedidosWorkflowServiceTests
{
    private const string MensagemIdentificadorInvalido = "Identificador do job agendado ausente.";
    private const string MensagemJobNaoEncontrado = "Job agendado não encontrado.";
    private const string MensagemTipoNaoSuportado = "Tipo de job não suportado.";
    private const string MensagemRelatorio = "Não foi possível gerar o relatório de movimentação.";
    private const string MensagemEmail = "Não foi possível enviar o e-mail.";
    private const string MensagemConclusao = "Não foi possível registrar a conclusão da execução.";
    private const string MensagemPersistencia = "Não foi possível registrar a execução do job.";
    private const string MensagemInicio = "Não foi possível iniciar a execução do job.";
    private const string MensagemCancelamento = "Execução cancelada.";
    private static readonly DateTime Referencia = new(2026, 11, 24, 10, 30, 0);

    private static RelatorioMovimentoData CriarRelatorio(int pedidos) => new()
    {
        DataReferencia = new DateTime(2026, 11, 24),
        ResumoGeral = new RelatorioMovimentoResumo
        {
            Pedidos = pedidos,
            Pacotes = pedidos * 2,
            ValorTotal = pedidos * 10.5
        }
    };

    private static JobAgendadoModel CriarAgendado(bool enviarSemMovimentacao = true) => new()
    {
        IdJobAgendado = 123,
        Nome = "Job de teste",
        Email = "destino@example.com",
        Tipo = JobAgendadoTipo.MovimentoPedidos,
        Frequencia = JobAgendadoFrequencia.Intervalo,
        IntervaloMinutos = 15,
        EnviarSemMovimentacao = enviarSemMovimentacao
    };

    private static (
        MovimentoPedidosWorkflowService Servico,
        ExecucoesFalso Execucoes,
        EmailFalso Email) CriarServico(
            ExecucoesFalso? execucoes = null,
            JobsFalso? jobs = null,
            RelatorioFalso? relatorio = null,
            EmailFalso? email = null)
    {
        execucoes ??= new ExecucoesFalso();
        jobs ??= new JobsFalso { Job = CriarAgendado() };
        relatorio ??= new RelatorioFalso();
        email ??= new EmailFalso();
        var servico = new MovimentoPedidosWorkflowService(
            jobs,
            execucoes,
            relatorio,
            new RendererFalso(),
            email);
        return (servico, execucoes, email);
    }

    private static Task<MovimentoPedidosWorkflowResultado> ExecutarAsync(
        MovimentoPedidosWorkflowService servico,
        int idJobAgendado = 123,
        CancellationToken cancellationToken = default) =>
        servico.ExecutarAsync(
            idJobAgendado,
            Referencia,
            JobAgendadoOrigem.Manual,
            "trigger-teste",
            cancellationToken);

    [Fact]
    public async Task ExecutarAsync_Sucesso_DeveRegistrarEmailEConcluir()
    {
        var (servico, execucoes, email) = CriarServico();

        var resultado = await ExecutarAsync(servico);

        Assert.False(resultado.Idempotente);
        Assert.False(resultado.Cancelado);
        Assert.Null(resultado.Falha);
        Assert.Null(resultado.CategoriaFalhaSecundaria);
        Assert.Empty(execucoes.Falhas);
        var registro = Assert.Single(execucoes.Emails);
        Assert.Equal("destino@example.com", registro.Destinatario);
        Assert.Equal(JobEmailStatus.Enviado, registro.Status);
        var envio = Assert.Single(email.Envios);
        Assert.Equal("destino@example.com", envio.Destinatario);
        Assert.Equal("PaperFlow - Movimentação de pedidos - 24/11/2026 10:30", envio.Assunto);
        Assert.Contains("<html>", envio.Corpo);
        var conclusao = Assert.Single(execucoes.Conclusoes);
        Assert.Equal(2, conclusao.QuantidadePedidos);
        Assert.Equal(4, conclusao.Pacotes);
        Assert.Equal(21, conclusao.ValorTotal);
        Assert.True(conclusao.EnviouEmail);
        Assert.Equal("Relatório enviado com 2 pedido(s).", conclusao.Resultado);
    }

    [Fact]
    public async Task ExecutarAsync_DevePropagarTokenDoChamadorAoServicoDeEmail()
    {
        using var cancellation = new CancellationTokenSource();
        var (servico, _, email) = CriarServico();

        var resultado = await ExecutarAsync(servico, cancellationToken: cancellation.Token);

        Assert.Null(resultado.Falha);
        var envio = Assert.Single(email.Envios);
        Assert.Equal(cancellation.Token, envio.Token);
        Assert.True(envio.Token.CanBeCanceled);
        Assert.False(envio.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task ExecutarAsync_IdJobAgendadoInvalido_NaoDeveIniciarExecucao()
    {
        var (servico, execucoes, email) = CriarServico();

        var resultado = await ExecutarAsync(servico, idJobAgendado: 0);

        var falha = Assert.IsType<JobExecucaoResultado>(resultado.Falha);
        Assert.Equal(JobExecucaoResultadoCategoria.ValidacaoNegocio, falha.Categoria);
        Assert.Equal(MensagemIdentificadorInvalido, falha.MensagemSegura);
        Assert.Null(resultado.ExcecaoOriginal);
        Assert.Equal(0, execucoes.Inicios);
        Assert.Empty(email.Envios);
    }

    [Fact]
    public async Task ExecutarAsync_JobNaoEncontrado_DeveRegistrarFalhaSegura()
    {
        var (servico, execucoes, email) = CriarServico(
            jobs: new JobsFalso { Job = null });

        var resultado = await ExecutarAsync(servico);

        Assert.Equal(MensagemJobNaoEncontrado, Assert.IsType<JobExecucaoResultado>(resultado.Falha).MensagemSegura);
        var persistida = Assert.Single(execucoes.Falhas);
        Assert.Equal(JobExecucaoResultadoCategoria.ValidacaoNegocio, persistida.Categoria);
        Assert.Equal(MensagemJobNaoEncontrado, persistida.MensagemSegura);
        Assert.Empty(execucoes.Conclusoes);
        Assert.Empty(email.Envios);
    }

    [Fact]
    public async Task ExecutarAsync_ExcecaoNaConsultaDoJob_DeveRegistrarFalhaDePersistencia()
    {
        var (servico, execucoes, email) = CriarServico(
            jobs: new JobsFalso { Falha = new InvalidOperationException("falha-leitura-secreta") });

        var resultado = await ExecutarAsync(servico);

        var falha = Assert.IsType<JobExecucaoResultado>(resultado.Falha);
        Assert.Equal(JobExecucaoResultadoCategoria.Persistencia, falha.Categoria);
        Assert.Equal(MensagemPersistencia, falha.MensagemSegura);
        Assert.IsType<InvalidOperationException>(resultado.ExcecaoOriginal);
        var persistida = Assert.Single(execucoes.Falhas);
        Assert.Equal(JobExecucaoResultadoCategoria.Persistencia, persistida.Categoria);
        Assert.Equal(MensagemPersistencia, persistida.MensagemSegura);
        Assert.DoesNotContain("falha-leitura-secreta", persistida.MensagemSegura);
        Assert.Equal(1, execucoes.Inicios);
        Assert.Empty(execucoes.Conclusoes);
        Assert.Empty(execucoes.Cancelamentos);
        Assert.Empty(execucoes.Emails);
        Assert.Empty(email.Envios);
        Assert.False(resultado.Idempotente);
        Assert.False(resultado.Cancelado);
    }

    [Fact]
    public async Task ExecutarAsync_TipoNaoSuportado_DeveRegistrarFalhaSegura()
    {
        var agendado = CriarAgendado();
        agendado.Tipo = (JobAgendadoTipo)99;
        var (servico, execucoes, email) = CriarServico(
            jobs: new JobsFalso { Job = agendado });

        var resultado = await ExecutarAsync(servico);

        Assert.Equal(MensagemTipoNaoSuportado, Assert.IsType<JobExecucaoResultado>(resultado.Falha).MensagemSegura);
        var persistida = Assert.Single(execucoes.Falhas);
        Assert.Equal(JobExecucaoResultadoCategoria.ValidacaoNegocio, persistida.Categoria);
        Assert.Equal(MensagemTipoNaoSuportado, persistida.MensagemSegura);
        Assert.Empty(execucoes.Conclusoes);
        Assert.Empty(email.Envios);
    }

    [Fact]
    public async Task ExecutarAsync_FalhaNaGeracaoDoRelatorio_DeveRegistrarFalhaSegura()
    {
        var falha = new InvalidOperationException("segredo técnico");
        var (servico, execucoes, email) = CriarServico(
            relatorio: new RelatorioFalso { Falha = falha });

        var resultado = await ExecutarAsync(servico);

        var reportada = Assert.IsType<JobExecucaoResultado>(resultado.Falha);
        Assert.Same(falha, resultado.ExcecaoOriginal);
        Assert.Null(resultado.CategoriaFalhaSecundaria);
        var persistida = Assert.Single(execucoes.Falhas);
        Assert.Equal(JobExecucaoResultadoCategoria.Relatorio, persistida.Categoria);
        Assert.Equal(MensagemRelatorio, persistida.MensagemSegura);
        Assert.Equal(MensagemRelatorio, reportada.MensagemSegura);
        Assert.DoesNotContain("segredo técnico", reportada.MensagemSegura);
        Assert.Empty(execucoes.Conclusoes);
        Assert.Empty(email.Envios);
    }

    [Fact]
    public async Task ExecutarAsync_FalhaSecundariaComResultadoNegativo_DevePreservarOriginal()
    {
        var falha = new InvalidOperationException("segredo original");
        var execucoes = new ExecucoesFalso
        {
            FalharResultado = ServiceResult.Fail("detalhe técnico secundário")
        };
        var (servico, _, _) = CriarServico(
            execucoes: execucoes,
            relatorio: new RelatorioFalso { Falha = falha });

        var resultado = await ExecutarAsync(servico);

        Assert.Same(falha, resultado.ExcecaoOriginal);
        Assert.Equal(JobExecucaoResultadoCategoria.Relatorio, resultado.CategoriaFalhaSecundaria);
        Assert.Null(resultado.ExcecaoFalhaSecundaria);
        Assert.Single(execucoes.Falhas);
    }

    [Fact]
    public async Task ExecutarAsync_FalharAsyncLancaExcecao_DevePreservarOriginal()
    {
        var falha = new InvalidOperationException("segredo original");
        var secundaria = new InvalidOperationException("segredo secundário");
        var execucoes = new ExecucoesFalso { FalharExcecao = secundaria };
        var (servico, _, _) = CriarServico(
            execucoes: execucoes,
            relatorio: new RelatorioFalso { Falha = falha });

        var resultado = await ExecutarAsync(servico);

        Assert.Same(falha, resultado.ExcecaoOriginal);
        Assert.Equal(JobExecucaoResultadoCategoria.Relatorio, resultado.CategoriaFalhaSecundaria);
        Assert.Same(secundaria, resultado.ExcecaoFalhaSecundaria);
    }

    [Fact]
    public async Task ExecutarAsync_ConclusaoFalhaEFalhaPosteriorFalha_DeveRegistrarSemDuplicar()
    {
        var execucoes = new ExecucoesFalso
        {
            ConcluirResultado = ServiceResult.Fail("falha técnica na conclusão"),
            FalharResultado = ServiceResult.Fail("falha técnica no registro")
        };
        var (servico, _, _) = CriarServico(execucoes: execucoes);

        var resultado = await ExecutarAsync(servico);

        Assert.Equal(MensagemConclusao, Assert.IsType<JobExecucaoResultado>(resultado.Falha).MensagemSegura);
        Assert.Equal(JobExecucaoResultadoCategoria.Persistencia, resultado.CategoriaFalhaSecundaria);
        Assert.Null(resultado.ExcecaoFalhaSecundaria);
        Assert.Single(execucoes.Conclusoes);
        var persistida = Assert.Single(execucoes.Falhas);
        Assert.Equal(JobExecucaoResultadoCategoria.Persistencia, persistida.Categoria);
        Assert.Equal(MensagemConclusao, persistida.MensagemSegura);
    }

    [Fact]
    public async Task ExecutarAsync_RegistroDeEmailFalha_DeveRegistrarFalhaPrimariaSemFalhaSecundaria()
    {
        var execucoes = new ExecucoesFalso
        {
            RegistrarEmailResultado = ServiceResult.Fail("detalhe técnico do registro")
        };
        var email = new EmailFalso
        {
            Resultado = ServiceResult.Fail("MailKit 535 segredo de autenticação")
        };
        var (servico, _, _) = CriarServico(execucoes: execucoes, email: email);

        var resultado = await ExecutarAsync(servico);

        var falha = Assert.IsType<JobExecucaoResultado>(resultado.Falha);
        Assert.Equal(MensagemEmail, falha.MensagemSegura);
        Assert.Null(resultado.CategoriaFalhaSecundaria);
        Assert.Null(resultado.ExcecaoOriginal);
        Assert.Null(resultado.ExcecaoFalhaSecundaria);
        var persistida = Assert.Single(execucoes.Falhas);
        Assert.Equal(JobExecucaoResultadoCategoria.Email, persistida.Categoria);
        var registro = Assert.Single(execucoes.Emails);
        Assert.Equal(JobEmailStatus.Falhou, registro.Status);
        Assert.Equal(MensagemEmail, registro.Erro);
        Assert.DoesNotContain("MailKit", registro.Erro);
        Assert.DoesNotContain("segredo de autenticação", registro.Erro);
        Assert.Empty(execucoes.Conclusoes);
    }

    [Fact]
    public async Task ExecutarAsync_RegistroDeEmailEFalhaDeSinalizacaoFalham_DeveExporFalhaSecundaria()
    {
        var execucoes = new ExecucoesFalso
        {
            RegistrarEmailResultado = ServiceResult.Fail("detalhe técnico do registro"),
            FalharResultado = ServiceResult.Fail("execução já encerrada")
        };
        var email = new EmailFalso
        {
            Resultado = ServiceResult.Fail("segredo SMTP")
        };
        var (servico, _, _) = CriarServico(execucoes: execucoes, email: email);

        var resultado = await ExecutarAsync(servico);

        Assert.Equal(MensagemEmail, Assert.IsType<JobExecucaoResultado>(resultado.Falha).MensagemSegura);
        Assert.Equal(JobExecucaoResultadoCategoria.Email, resultado.CategoriaFalhaSecundaria);
        Assert.Null(resultado.ExcecaoOriginal);
        Assert.Null(resultado.ExcecaoFalhaSecundaria);
        var persistida = Assert.Single(execucoes.Falhas);
        Assert.Equal(JobExecucaoResultadoCategoria.Email, persistida.Categoria);
        Assert.Single(execucoes.Emails);
        Assert.Empty(execucoes.Conclusoes);
    }

    [Fact]
    public async Task ExecutarAsync_RegistroDeEmailFalhaESinalizacaoLanca_DevePreservarExcecaoSecundaria()
    {
        var excecaoRegistro = new InvalidOperationException("falha de persistência");
        var execucoes = new ExecucoesFalso
        {
            RegistrarEmailResultado = ServiceResult.Fail("detalhe técnico do registro"),
            FalharExcecao = excecaoRegistro
        };
        var (servico, _, _) = CriarServico(execucoes: execucoes, email: new EmailFalso());

        var resultado = await ExecutarAsync(servico);

        Assert.Equal(MensagemEmail, Assert.IsType<JobExecucaoResultado>(resultado.Falha).MensagemSegura);
        Assert.Equal(JobExecucaoResultadoCategoria.Email, resultado.CategoriaFalhaSecundaria);
        Assert.Null(resultado.ExcecaoOriginal);
        Assert.Same(excecaoRegistro, resultado.ExcecaoFalhaSecundaria);
        Assert.Single(execucoes.Falhas);
        Assert.Empty(execucoes.Conclusoes);
    }

    [Fact]
    public async Task ExecutarAsync_FalhaNoEnvioComRegistroSucesso_DeveEvitarSegundaFalha()
    {
        var email = new EmailFalso
        {
            Resultado = ServiceResult.Fail("segredo SMTP")
        };
        var (servico, execucoes, _) = CriarServico(email: email);

        var resultado = await ExecutarAsync(servico);

        Assert.Equal(MensagemEmail, Assert.IsType<JobExecucaoResultado>(resultado.Falha).MensagemSegura);
        Assert.Null(resultado.CategoriaFalhaSecundaria);
        Assert.Empty(execucoes.Falhas);
        Assert.Empty(execucoes.Conclusoes);
        var registro = Assert.Single(execucoes.Emails);
        Assert.Equal(JobEmailStatus.Falhou, registro.Status);
        Assert.Equal(MensagemEmail, registro.Erro);
        Assert.DoesNotContain("segredo SMTP", registro.Erro);
    }

    [Fact]
    public async Task ExecutarAsync_DuplicidadeEsperada_DeveRetornarIdempotente()
    {
        var execucoes = new ExecucoesFalso
        {
            IniciarResultado = ServiceResult<JobExecucaoModel>.Fail(JobExecucaoResultado.MensagemDuplicidade)
        };
        var (servico, _, email) = CriarServico(execucoes: execucoes);

        var resultado = await ExecutarAsync(servico);

        Assert.True(resultado.Idempotente);
        Assert.False(resultado.Cancelado);
        Assert.Null(resultado.Falha);
        Assert.Equal(1, execucoes.Inicios);
        Assert.Empty(execucoes.Falhas);
        Assert.Empty(execucoes.Conclusoes);
        Assert.Empty(email.Envios);
    }

    [Fact]
    public async Task ExecutarAsync_FalhaDeInicializacao_DeveRetornarFalhaSemPersistir()
    {
        var execucoes = new ExecucoesFalso
        {
            IniciarResultado = ServiceResult<JobExecucaoModel>.Fail(MensagemInicio)
        };
        var (servico, _, email) = CriarServico(execucoes: execucoes);

        var resultado = await ExecutarAsync(servico);

        Assert.Equal(MensagemInicio, Assert.IsType<JobExecucaoResultado>(resultado.Falha).MensagemSegura);
        Assert.Equal(1, execucoes.Inicios);
        Assert.Empty(execucoes.Falhas);
        Assert.Empty(execucoes.Conclusoes);
        Assert.Empty(email.Envios);
    }

    [Fact]
    public async Task ExecutarAsync_CancelamentoComTokenCancelado_DeveRegistrarCancelamento()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var cancelada = new OperationCanceledException("cancelamento solicitado", cancellation.Token);
        var email = new EmailFalso { Falha = cancelada };
        var (servico, execucoes, _) = CriarServico(email: email);

        var resultado = await ExecutarAsync(servico, cancellationToken: cancellation.Token);

        Assert.True(resultado.Cancelado);
        Assert.Null(resultado.Falha);
        Assert.Same(cancelada, resultado.ExcecaoOriginal);
        Assert.Null(resultado.CategoriaFalhaSecundaria);
        Assert.Equal(10, Assert.Single(execucoes.Cancelamentos));
        Assert.Empty(execucoes.Falhas);
        Assert.Empty(execucoes.Conclusoes);
    }

    [Fact]
    public async Task ExecutarAsync_CancelamentoComPersistenciaNegativa_DeveRegistrarFalhaSecundaria()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var execucoes = new ExecucoesFalso
        {
            CancelarResultado = ServiceResult.Fail("detalhe técnico do cancelamento")
        };
        var email = new EmailFalso
        {
            Falha = new OperationCanceledException("cancelamento solicitado", cancellation.Token)
        };
        var (servico, _, _) = CriarServico(execucoes: execucoes, email: email);

        var resultado = await ExecutarAsync(servico, cancellationToken: cancellation.Token);

        Assert.True(resultado.Cancelado);
        Assert.Equal(JobExecucaoResultadoCategoria.Cancelamento, resultado.CategoriaFalhaSecundaria);
        Assert.Null(resultado.ExcecaoFalhaSecundaria);
        Assert.Single(execucoes.Cancelamentos);
        Assert.Empty(execucoes.Falhas);
    }

    [Fact]
    public async Task ExecutarAsync_CancelamentoComExcecaoNaPersistencia_DevePreservarOriginal()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var secundaria = new InvalidOperationException("segredo secundário");
        var execucoes = new ExecucoesFalso { CancelarExcecao = secundaria };
        var cancelada = new OperationCanceledException("cancelamento solicitado", cancellation.Token);
        var email = new EmailFalso { Falha = cancelada };
        var (servico, _, _) = CriarServico(execucoes: execucoes, email: email);

        var resultado = await ExecutarAsync(servico, cancellationToken: cancellation.Token);

        Assert.Same(cancelada, resultado.ExcecaoOriginal);
        Assert.Equal(JobExecucaoResultadoCategoria.Cancelamento, resultado.CategoriaFalhaSecundaria);
        Assert.Same(secundaria, resultado.ExcecaoFalhaSecundaria);
        Assert.Single(execucoes.Cancelamentos);
    }

    [Fact]
    public async Task ExecutarAsync_OperationCanceledExceptionSemTokenCancelado_DeveRegistrarFalhaOperacional()
    {
        var cancelada = new OperationCanceledException("cancelamento sem token");
        var email = new EmailFalso { Falha = cancelada };
        var (servico, execucoes, _) = CriarServico(email: email);

        var resultado = await ExecutarAsync(servico);

        Assert.False(resultado.Cancelado);
        var falha = Assert.IsType<JobExecucaoResultado>(resultado.Falha);
        Assert.Equal(MensagemEmail, falha.MensagemSegura);
        Assert.Same(cancelada, resultado.ExcecaoOriginal);
        Assert.Empty(execucoes.Cancelamentos);
        var persistida = Assert.Single(execucoes.Falhas);
        Assert.Equal(JobExecucaoResultadoCategoria.Email, persistida.Categoria);
    }

    [Fact]
    public async Task ExecutarAsync_SemMovimentacaoSemEnvio_DeveConcluirSemRegistrarEmail()
    {
        var jobs = new JobsFalso { Job = CriarAgendado(enviarSemMovimentacao: false) };
        var relatorio = new RelatorioFalso { Dados = CriarRelatorio(0) };
        var (servico, execucoes, email) = CriarServico(jobs: jobs, relatorio: relatorio);

        var resultado = await ExecutarAsync(servico);

        Assert.Null(resultado.Falha);
        Assert.Empty(email.Envios);
        var conclusao = Assert.Single(execucoes.Conclusoes);
        Assert.Equal(
            "Sem movimentação no período; e-mail não enviado conforme configuração.",
            conclusao.Resultado);
        Assert.Empty(execucoes.Falhas);
        Assert.Empty(execucoes.Emails);
    }

    private sealed class ExecucoesFalso : IJobExecucaoService
    {
        public ServiceResult<JobExecucaoModel> IniciarResultado { get; init; } =
            ServiceResult<JobExecucaoModel>.Ok(new JobExecucaoModel { IdJobExecucao = 10 });

        public ServiceResult ConcluirResultado { get; init; } = ServiceResult.Ok("Concluído.");

        public ServiceResult FalharResultado { get; init; } = ServiceResult.Ok("Falha registrada.");

        public ServiceResult RegistrarEmailResultado { get; init; } = ServiceResult.Ok("E-mail registrado.");

        public ServiceResult CancelarResultado { get; init; } = ServiceResult.Ok(MensagemCancelamento);

        public Exception? FalharExcecao { get; init; }

        public Exception? CancelarExcecao { get; init; }

        public int Inicios { get; private set; }

        public List<JobExecucaoResultado> Falhas { get; } = new();

        public List<JobExecucaoConclusao> Conclusoes { get; } = new();

        public List<int> Cancelamentos { get; } = new();

        public List<(string Destinatario, string Assunto, JobEmailStatus Status, string Erro)> Emails { get; } = new();

        public Task<ServiceResult<JobExecucaoModel>> IniciarAsync(
            int idJobAgendado,
            DateTime dataReferencia,
            JobAgendadoOrigem origem,
            string jobTrigger)
        {
            Inicios++;
            return Task.FromResult(IniciarResultado);
        }

        public Task<ServiceResult> ConcluirAsync(int idJobExecucao, JobExecucaoConclusao conclusao)
        {
            Conclusoes.Add(conclusao);
            return Task.FromResult(ConcluirResultado);
        }

        public Task<ServiceResult> FalharAsync(int idJobExecucao, JobExecucaoResultado resultado)
        {
            Falhas.Add(resultado);
            return FalharExcecao is not null
                ? Task.FromException<ServiceResult>(FalharExcecao)
                : Task.FromResult(FalharResultado);
        }

        public Task<ServiceResult> CancelarAsync(int idJobExecucao)
        {
            Cancelamentos.Add(idJobExecucao);
            return CancelarExcecao is not null
                ? Task.FromException<ServiceResult>(CancelarExcecao)
                : Task.FromResult(CancelarResultado);
        }

        public Task<ServiceResult> RegistrarEmailAsync(
            int idJobExecucao,
            string destinatario,
            string assunto,
            JobEmailStatus status,
            string erro)
        {
            var erroPersistido = status == JobEmailStatus.Enviado ? null : MensagemEmail;
            Emails.Add((destinatario, assunto, status, erroPersistido ?? string.Empty));
            return Task.FromResult(RegistrarEmailResultado);
        }
    }
}
