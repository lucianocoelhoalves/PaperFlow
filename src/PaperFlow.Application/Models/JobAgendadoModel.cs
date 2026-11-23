using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using PaperFlow.Services.Enums;

namespace PaperFlow.Models;

[Table("JobAgendado")]
public class JobAgendadoModel
{
    public int IdJobAgendado { get; set; }

    [Required(ErrorMessage = "Informe o nome do job.")]
    [MaxLength(128, ErrorMessage = "O nome deve ter no máximo 128 caracteres.")]
    public string Nome { get; set; }

    public JobAgendadoTipo Tipo { get; set; } = JobAgendadoTipo.MovimentoPedidos;

    [Required(ErrorMessage = "Informe o e-mail de destino.")]
    [MaxLength(128, ErrorMessage = "O e-mail deve ter no máximo 128 caracteres.")]
    public string Email { get; set; }

    public JobAgendadoFrequencia Frequencia { get; set; } = JobAgendadoFrequencia.Diaria;

    public TimeSpan HoraDiaria { get; set; } = new(8, 0, 0);

    public int? IntervaloMinutos { get; set; }

    public bool Ativo { get; set; } = true;

    public bool EnviarSemMovimentacao { get; set; } = true;

    public DateTime? DataCriacao { get; set; }

    public DateTime? DataAtualizacao { get; set; }

    [JsonIgnore]
    public ICollection<JobExecucaoModel> Execucoes { get; set; } = new List<JobExecucaoModel>();

    [NotMapped]
    public DateTime? ProximaExecucao { get; set; }

    [NotMapped]
    public DateTime? UltimaExecucao { get; set; }

    [NotMapped]
    public string Estado { get; set; }

    [NotMapped]
    public string DescricaoTipo => Tipo switch
    {
        JobAgendadoTipo.MovimentoPedidos => "Movimentação de pedidos",
        _ => Tipo.ToString()
    };

    [NotMapped]
    public string DescricaoFrequencia => Frequencia == JobAgendadoFrequencia.Diaria
        ? $"Diária às {HoraDiaria.Hours:00}:{HoraDiaria.Minutes:00}"
        : $"A cada {IntervaloMinutos ?? 0} minuto(s)";

    [NotMapped]
    public bool PodeExcluir { get; set; } = true;
}
