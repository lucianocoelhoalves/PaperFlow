using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using PaperFlow.Services.Enums;

namespace PaperFlow.Models;

[Table("JobExecucaoEmail")]
public class JobExecucaoEmailModel
{
    public int IdJobExecucaoEmail { get; set; }

    public int IdJobExecucao { get; set; }

    [JsonIgnore]
    public JobExecucaoModel Execucao { get; set; }

    public string Destinatario { get; set; }

    public string Assunto { get; set; }

    public JobEmailStatus Status { get; set; } = JobEmailStatus.Pendente;

    public DateTime? EnviadoEm { get; set; }

    public string Erro { get; set; }
}
