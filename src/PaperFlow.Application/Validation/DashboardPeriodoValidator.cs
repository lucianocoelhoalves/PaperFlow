using PaperFlow.Services.Enums;

namespace PaperFlow.Validators;

public sealed class DashboardPeriodoValidator
{
    public const string CampoDataInicial = "dataInicial";
    public const string CampoDataFinal = "dataFinal";
    public const string MensagemDatasObrigatorias = "Informe a data inicial e a data final do período personalizado.";
    public const string MensagemIntervaloInvertido = "A data inicial não pode ser maior que a data final.";

    public ValidationErrors Validate(
        DashboardPeriodo periodo,
        DateTime? dataInicial = null,
        DateTime? dataFinal = null)
    {
        var erros = new ValidationErrors();
        if (periodo != DashboardPeriodo.Personalizado)
        {
            return erros;
        }

        if (!dataInicial.HasValue)
        {
            erros.AddError(CampoDataInicial, MensagemDatasObrigatorias);
        }

        if (!dataFinal.HasValue)
        {
            erros.AddError(CampoDataFinal, MensagemDatasObrigatorias);
        }

        if (dataInicial.HasValue && dataFinal.HasValue && dataInicial.Value.Date > dataFinal.Value.Date)
        {
            erros.AddError(CampoDataInicial, MensagemIntervaloInvertido);
        }

        return erros;
    }

    public static string ObterPrimeiraMensagem(ValidationErrors erros) =>
        erros.SelectMany(entrada => entrada.Value).FirstOrDefault();
}
