using Microsoft.Extensions.DependencyInjection;
using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Tests;

public class QuartzConsultaDiTests
{
    [Fact]
    public void InterfaceDeManutencao_DeveExporApenasDiagnosticarEReparar()
    {
        var metodos = typeof(IJobSchedulerManutencao).GetMethods();
        var diagnostico = Assert.Single(
            metodos,
            metodo => metodo.Name == nameof(IJobSchedulerManutencao.DiagnosticarAsync));
        var reparo = Assert.Single(
            metodos,
            metodo => metodo.Name == nameof(IJobSchedulerManutencao.RepararAsync));

        Assert.Equal(2, metodos.Length);
        Assert.Equal(typeof(Task<JobSchedulerDiagnostico>), diagnostico.ReturnType);
        Assert.Equal(typeof(Task<JobSchedulerReparo>), reparo.ReturnType);
        Assert.True(Assert.Single(diagnostico.GetParameters()).HasDefaultValue);
        Assert.True(Assert.Single(reparo.GetParameters()).HasDefaultValue);
        Assert.Contains(typeof(IJobSchedulerManutencao), typeof(QuartzJobSchedulerService).GetInterfaces());
    }

    [Fact]
    public void InterfaceInterna_DeveExporApenasSincronizarERemover()
    {
        var metodos = typeof(IJobSchedulerOperacoesInternas).GetMethods();

        Assert.Equal(
            new[] { "RemoverAsync", "SincronizarAsync" },
            metodos.Select(metodo => metodo.Name).OrderBy(nome => nome).ToArray());
        Assert.Contains(typeof(IJobSchedulerOperacoesInternas), typeof(QuartzJobSchedulerService).GetInterfaces());
    }

    [Fact]
    public void InterfaceDeRecuperacao_DeveExporApenasRecuperarExecucoesInterrompidasAsync()
    {
        var metodo = Assert.Single(typeof(IJobExecucaoRecuperacao).GetMethods());

        Assert.Equal(nameof(IJobExecucaoRecuperacao.RecuperarExecucoesInterrompidasAsync), metodo.Name);
        Assert.Equal(typeof(Task), metodo.ReturnType);
        Assert.Empty(metodo.GetParameters());
        Assert.Contains(typeof(IJobExecucaoRecuperacao), typeof(JobExecucaoService).GetInterfaces());
    }

    [Fact]
    public void InterfaceDeExecucao_DeveExporApenasOperacoesDoJob()
    {
        var metodos = typeof(IJobExecucaoService).GetMethods();

        Assert.Equal(5, metodos.Length);
        Assert.Equal(
            new[] { "CancelarAsync", "ConcluirAsync", "FalharAsync", "IniciarAsync", "RegistrarEmailAsync" },
            metodos.Select(metodo => metodo.Name).OrderBy(nome => nome).ToArray());
        Assert.Contains(typeof(IJobExecucaoService), typeof(JobExecucaoService).GetInterfaces());
    }

    [Fact]
    public void InterfaceDeWorkflow_DeveExporApenasExecutarAsync()
    {
        var metodo = Assert.Single(typeof(IMovimentoPedidosWorkflowService).GetMethods());

        Assert.Equal("ExecutarAsync", metodo.Name);
        Assert.Equal(typeof(Task<MovimentoPedidosWorkflowResultado>), metodo.ReturnType);
        Assert.Equal(5, metodo.GetParameters().Length);
        Assert.True(metodo.GetParameters()[4].HasDefaultValue);
        Assert.Contains(typeof(IMovimentoPedidosWorkflowService), typeof(MovimentoPedidosWorkflowService).GetInterfaces());
    }

    [Fact]
    public void InterfaceDeDispatch_DeveExporApenasDispararAgoraAsync()
    {
        var metodo = Assert.Single(typeof(IJobSchedulerDispatch).GetMethods());

        Assert.Equal("DispararAgoraAsync", metodo.Name);
        Assert.Equal(typeof(Task), metodo.ReturnType);
        Assert.Equal(typeof(int), Assert.Single(metodo.GetParameters()).ParameterType);
        Assert.Contains(typeof(IJobSchedulerDispatch), typeof(QuartzJobSchedulerService).GetInterfaces());
    }

    [Fact]
    public void Registros_DeConsultas_DevemPreservarLifetimesEIdentidade()
    {
        var jobAgendado = new JobAgendadoService(null!, null!, null!, null!, null!, null!, null!);
        var jobExecucao = new JobExecucaoService(null!, null!);
        var workflow = new MovimentoPedidosWorkflowService(null!, null!, null!, null!, null!);
        var scheduler = new QuartzJobSchedulerService(null!, null!, null!, null!);

        var servicos = new ServiceCollection();
        servicos.AddScoped<JobAgendadoService>(_ => jobAgendado);
        servicos.AddScoped<IJobAgendadoService>(provider => provider.GetRequiredService<JobAgendadoService>());
        servicos.AddScoped<IJobAgendadoConsulta>(provider => provider.GetRequiredService<JobAgendadoService>());
        servicos.AddScoped<JobExecucaoService>(_ => jobExecucao);
        servicos.AddScoped<IJobExecucaoService>(provider => provider.GetRequiredService<JobExecucaoService>());
        servicos.AddScoped<IJobExecucaoConsulta>(provider => provider.GetRequiredService<JobExecucaoService>());
        servicos.AddScoped<IJobExecucaoRecuperacao>(provider => provider.GetRequiredService<JobExecucaoService>());
        servicos.AddScoped<MovimentoPedidosWorkflowService>(_ => workflow);
        servicos.AddScoped<IMovimentoPedidosWorkflowService>(provider => provider.GetRequiredService<MovimentoPedidosWorkflowService>());
        servicos.AddSingleton<QuartzJobSchedulerService>(_ => scheduler);
        servicos.AddSingleton<IJobSchedulerService>(provider => provider.GetRequiredService<QuartzJobSchedulerService>());
        servicos.AddSingleton<IJobSchedulerOperacoesInternas>(provider => provider.GetRequiredService<QuartzJobSchedulerService>());
        servicos.AddSingleton<IJobSchedulerConsulta>(provider => provider.GetRequiredService<QuartzJobSchedulerService>());
        servicos.AddSingleton<IJobSchedulerDispatch>(provider => provider.GetRequiredService<QuartzJobSchedulerService>());
        servicos.AddSingleton<IJobSchedulerManutencao>(provider => provider.GetRequiredService<QuartzJobSchedulerService>());

        AssertLifetime(servicos, typeof(JobAgendadoService), ServiceLifetime.Scoped);
        AssertLifetime(servicos, typeof(IJobAgendadoService), ServiceLifetime.Scoped);
        AssertLifetime(servicos, typeof(IJobAgendadoConsulta), ServiceLifetime.Scoped);
        AssertLifetime(servicos, typeof(JobExecucaoService), ServiceLifetime.Scoped);
        AssertLifetime(servicos, typeof(IJobExecucaoService), ServiceLifetime.Scoped);
        AssertLifetime(servicos, typeof(IJobExecucaoConsulta), ServiceLifetime.Scoped);
        AssertLifetime(servicos, typeof(IJobExecucaoRecuperacao), ServiceLifetime.Scoped);
        AssertLifetime(servicos, typeof(MovimentoPedidosWorkflowService), ServiceLifetime.Scoped);
        AssertLifetime(servicos, typeof(IMovimentoPedidosWorkflowService), ServiceLifetime.Scoped);
        AssertLifetime(servicos, typeof(QuartzJobSchedulerService), ServiceLifetime.Singleton);
        AssertLifetime(servicos, typeof(IJobSchedulerService), ServiceLifetime.Singleton);
        AssertLifetime(servicos, typeof(IJobSchedulerOperacoesInternas), ServiceLifetime.Singleton);
        AssertLifetime(servicos, typeof(IJobSchedulerConsulta), ServiceLifetime.Singleton);
        AssertLifetime(servicos, typeof(IJobSchedulerDispatch), ServiceLifetime.Singleton);
        AssertLifetime(servicos, typeof(IJobSchedulerManutencao), ServiceLifetime.Singleton);

        using var provider = servicos.BuildServiceProvider();
        using var escopo = provider.CreateScope();

        Assert.Same(jobAgendado, escopo.ServiceProvider.GetRequiredService<JobAgendadoService>());
        Assert.Same(jobAgendado, escopo.ServiceProvider.GetRequiredService<IJobAgendadoService>());
        Assert.Same(jobAgendado, escopo.ServiceProvider.GetRequiredService<IJobAgendadoConsulta>());
        Assert.Same(jobExecucao, escopo.ServiceProvider.GetRequiredService<JobExecucaoService>());
        Assert.Same(jobExecucao, escopo.ServiceProvider.GetRequiredService<IJobExecucaoService>());
        Assert.Same(jobExecucao, escopo.ServiceProvider.GetRequiredService<IJobExecucaoConsulta>());
        Assert.Same(jobExecucao, escopo.ServiceProvider.GetRequiredService<IJobExecucaoRecuperacao>());
        Assert.Same(workflow, escopo.ServiceProvider.GetRequiredService<MovimentoPedidosWorkflowService>());
        Assert.Same(workflow, escopo.ServiceProvider.GetRequiredService<IMovimentoPedidosWorkflowService>());
        Assert.Same(scheduler, provider.GetRequiredService<QuartzJobSchedulerService>());
        Assert.Same(scheduler, provider.GetRequiredService<IJobSchedulerService>());
        Assert.Same(scheduler, provider.GetRequiredService<IJobSchedulerOperacoesInternas>());
        Assert.Same(scheduler, provider.GetRequiredService<IJobSchedulerConsulta>());
        Assert.Same(scheduler, provider.GetRequiredService<IJobSchedulerDispatch>());
        Assert.Same(scheduler, provider.GetRequiredService<IJobSchedulerManutencao>());
    }

    private static void AssertLifetime(IServiceCollection servicos, Type tipo, ServiceLifetime lifetime)
    {
        var descriptor = Assert.Single(servicos, item => item.ServiceType == tipo);
        Assert.Equal(lifetime, descriptor.Lifetime);
    }
}
