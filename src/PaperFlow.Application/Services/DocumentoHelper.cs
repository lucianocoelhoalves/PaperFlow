namespace PaperFlow.Services;

public static class DocumentoHelper
{
    public static string SomenteDigitos(string valor) =>
        new string((valor ?? string.Empty).Where(char.IsDigit).ToArray());

    public static string AplicarMascara(string valor)
    {
        var digitos = SomenteDigitos(valor);

        return digitos.Length switch
        {
            11 => digitos.Insert(3, ".").Insert(7, ".").Insert(11, "-"),
            14 => digitos.Insert(2, ".").Insert(6, ".").Insert(10, "/").Insert(15, "-"),
            _ => digitos
        };
    }

    public static string NormalizarParaGravacao(string valor)
    {
        var digitos = SomenteDigitos(valor);
        return digitos.Length == 11 ? AplicarMascara(digitos) : digitos;
    }
}
