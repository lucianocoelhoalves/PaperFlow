using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;

namespace PaperFlow.Tests;

internal sealed class JobsFalso : IJobAgendadoConsulta
{
    public JobAgendadoModel? Job { get; init; }

    public Exception? Falha { get; init; }

    public Task<JobAgendadoModel> ObterAsync(int id) =>
        Falha is not null
            ? Task.FromException<JobAgendadoModel>(Falha)
            : Task.FromResult(Job!);
}

internal sealed class RelatorioFalso : IRelatorioMovimentoService
{
    public Exception? Falha { get; init; }

    public RelatorioMovimentoData Dados { get; init; } = new()
    {
        ResumoGeral = new RelatorioMovimentoResumo
        {
            Pedidos = 2,
            Pacotes = 4,
            ValorTotal = 21
        }
    };

    public Task<RelatorioMovimentoData> GerarAsync(DateTime dataReferencia, TimeSpan? periodo = null) =>
        Falha is not null
            ? Task.FromException<RelatorioMovimentoData>(Falha)
            : Task.FromResult(Dados);
}

internal sealed class RendererFalso : IRelatorioMovimentoHtmlRenderer
{
    public string Renderizar(RelatorioMovimentoData relatorio) => "<html><body>Relatório</body></html>";
}

internal sealed class EmailFalso : IEmailService
{
    public Exception? Falha { get; init; }

    public ServiceResult Resultado { get; init; } = ServiceResult.Ok("E-mail enviado.");

    public Func<Task>? AntesDeResponder { get; init; }

    public List<(string Destinatario, string Assunto, string Corpo, CancellationToken Token)> Envios { get; } = new();

    public async Task<ServiceResult> EnviarAsync(
        string destinatario,
        string assunto,
        string corpoHtml,
        CancellationToken cancellationToken = default)
    {
        if (Falha is not null)
        {
            return await Task.FromException<ServiceResult>(Falha);
        }

        if (AntesDeResponder is not null)
        {
            await AntesDeResponder();
        }

        Envios.Add((destinatario, assunto, corpoHtml, cancellationToken));
        return Resultado;
    }
}

internal sealed class JobAgendadoServiceFalso : IJobAgendadoService
{
    public JobAgendadoModel? Job { get; init; }

    public int SalvarChamadas { get; private set; }

    public JobAgendadoModel? UltimoSalvo { get; private set; }

    public int AlternarChamadas { get; private set; }

    public int? UltimoIdAlternado { get; private set; }

    public bool? UltimoAtivo { get; private set; }

    public Task<IReadOnlyList<JobAgendadoModel>> ListarAsync() =>
        Task.FromResult<IReadOnlyList<JobAgendadoModel>>(Array.Empty<JobAgendadoModel>());

    public Task<IReadOnlyDictionary<int, string>> ObterEstadosAsync() =>
        Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string>());

    public Task<JobAgendadoModel> ObterAsync(int id) => Task.FromResult(Job!);

    public Task<ServiceResult<JobAgendadoModel>> SalvarAsync(JobAgendadoModel job, bool inclusao)
    {
        SalvarChamadas++;
        UltimoSalvo = job;
        return Task.FromResult(ServiceResult<JobAgendadoModel>.Ok(job));
    }

    public Task<ServiceResult> ExcluirAsync(int id) => Task.FromResult(ServiceResult.Ok());

    public Task<ServiceResult> AlternarAtivoAsync(int id, bool ativo)
    {
        AlternarChamadas++;
        UltimoIdAlternado = id;
        UltimoAtivo = ativo;
        return Task.FromResult(ServiceResult.Ok());
    }

    public Task<JobPainelModel> ObterPainelAsync() => Task.FromResult(new JobPainelModel());
}

internal sealed class JobExecucaoConsultaFalso : IJobExecucaoConsulta
{
    public IReadOnlyList<JobExecucaoModel> Execucoes { get; init; } = Array.Empty<JobExecucaoModel>();

    public int? UltimoId { get; private set; }

    public Task<IReadOnlyList<JobExecucaoModel>> ListarAsync(int jobAgendadoId)
    {
        UltimoId = jobAgendadoId;
        return Task.FromResult(Execucoes);
    }
}

internal sealed class JobSchedulerDispatchFalso : IJobSchedulerDispatch
{
    private readonly Exception? _falha;

    public JobSchedulerDispatchFalso(Exception? falha = null) => _falha = falha;

    public int ChamadasDisparar { get; private set; }

    public int UltimoId { get; private set; }

    public Task DispararAgoraAsync(int idJobAgendado)
    {
        ChamadasDisparar++;
        UltimoId = idJobAgendado;
        return _falha is null ? Task.CompletedTask : Task.FromException(_falha);
    }
}
