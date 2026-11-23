using Radzen.Blazor;

namespace PaperFlow.Components.Shared;

public static class PaginacaoPadrao
{
    public const int TamanhoPagina = 10;
    public const string FormatoResumo = "Página {0} de {1} ({2} registros)";

    public static readonly int[] OpcoesTamanhoPagina = [10, 20, 50];

    public static async Task PrimeiraPagina<TItem>(RadzenDataGrid<TItem> grade) =>
        await grade.FirstPage();
}
