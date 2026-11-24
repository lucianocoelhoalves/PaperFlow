using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using PaperFlow.Services.Enums;

namespace PaperFlow.Models;

[Table("JobExecucao")]
public class JobExecucaoModel
{
    public int IdJobExecucao { get; set; }

    public int IdJobAgendado { get; set; }

    [JsonIgnore]
    public JobAgendadoModel JobAgendado { get; set; }

    public DateTime DataReferencia { get; set; }

    public JobAgendadoOrigem Origem { get; set; } = JobAgendadoOrigem.Agendado;

    public DateTime IniciadoEm { get; set; }

    public DateTime? FinalizadoEm { get; set; }

    public int? DuracaoSegundos { get; set; }

    public JobExecucaoStatus Status { get; set; } = JobExecucaoStatus.Aguardando;

    public int QuantidadePedidos { get; set; }

    public int Pacotes { get; set; }

    public double ValorTotal { get; set; }

    public bool EnviouEmail { get; set; }

    public string Resultado { get; set; }

    public string ErroDetalhes { get; set; }

    public string JobTrigger { get; set; }

    public ICollection<JobExecucaoEmailModel> Emails { get; set; } = new List<JobExecucaoEmailModel>();

    [NotMapped]
    public TimeSpan? Duracao => DuracaoSegundos.HasValue ? TimeSpan.FromSeconds(DuracaoSegundos.Value) : null;

    [NotMapped]
    public string StatusDescricao => Status switch
    {
        JobExecucaoStatus.Aguardando => "Aguardando",
        JobExecucaoStatus.Executando => "Executando",
        JobExecucaoStatus.Concluido => "Concluído",
        JobExecucaoStatus.Falhou => "Falhou",
        JobExecucaoStatus.Cancelado => "Cancelado",
        _ => Status.ToString()
    };

    [NotMapped]
    public string OrigemDescricao => Origem == JobAgendadoOrigem.Manual ? "Manual" : "Agendada";
}
