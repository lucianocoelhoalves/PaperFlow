using PaperFlow.Models;
using PaperFlow.Services.Enums;

namespace PaperFlow.Validators;

public sealed class JobAgendadoValidator : ValidatorBase
{
    private const string EmailPattern = @"^[^@\s]+@[^@\s]+\.[^@\s]+$";

    public ValidationErrors Validate(JobAgendadoModel job, bool inclusao)
    {
        var errors = new ValidationErrors();

        Required(job.Nome, nameof(job.Nome), "Informe o nome do job.", errors);
        MaxLength(job.Nome, 128, nameof(job.Nome), "O nome deve ter no máximo 128 caracteres.", errors);

        Required(job.Email, nameof(job.Email), "Informe o e-mail de destino.", errors);
        MaxLength(job.Email, 128, nameof(job.Email), "O e-mail deve ter no máximo 128 caracteres.", errors);
        Matches(job.Email, EmailPattern, nameof(job.Email), "Informe um e-mail válido.", errors);

        if (!Enum.IsDefined(job.Tipo))
        {
            errors.AddError(nameof(job.Tipo), "Tipo de job inválido.");
        }

        if (!Enum.IsDefined(job.Frequencia))
        {
            errors.AddError(nameof(job.Frequencia), "Frequência inválida.");
            return errors;
        }

        if (job.Frequencia is JobAgendadoFrequencia.Diaria or JobAgendadoFrequencia.Semanal)
        {
            if (job.HoraDiaria < TimeSpan.Zero || job.HoraDiaria >= TimeSpan.FromDays(1))
            {
                errors.AddError(nameof(job.HoraDiaria), "Informe um horário válido.");
            }

            if (job.Frequencia == JobAgendadoFrequencia.Semanal)
            {
                var dias = job.DiasSemana;
                if (string.IsNullOrWhiteSpace(dias) ||
                    dias.Length != dias.Distinct().Count() ||
                    dias.Any(caracter => caracter is < '0' or > '6'))
                {
                    errors.AddError(nameof(job.DiasSemana), "Selecione ao menos um dia da semana.");
                }
            }
        }
        else if (job.Frequencia == JobAgendadoFrequencia.Intervalo)
        {
            if (!job.IntervaloMinutos.HasValue || job.IntervaloMinutos.Value < 5 || job.IntervaloMinutos.Value > 1440)
            {
                errors.AddError(nameof(job.IntervaloMinutos), "Informe um intervalo entre 5 e 1440 minutos.");
            }
        }

        return errors;
    }
}
