namespace PaperFlow.Services;

public interface IRelatorioMovimentoService
{
    Task<RelatorioMovimentoData> GerarAsync(DateTime dataReferencia, TimeSpan? periodo = null);
}

public interface IRelatorioMovimentoHtmlRenderer
{
    string Renderizar(RelatorioMovimentoData relatorio);
}
