using System.Reflection;
using Microsoft.AspNetCore.Components;
using PaperFlow.Components.Shared;

namespace PaperFlow.Tests;

public class FieldErrorContractTests
{
    [Fact]
    public void Erros_DeveSerParametroDoTipoStringArray()
    {
        var propriedade = typeof(FieldError).GetProperty(
                nameof(FieldError.Erros),
                BindingFlags.Instance | BindingFlags.Public)
            ?? throw new InvalidOperationException("Propriedade Erros não encontrada.");

        Assert.Equal(typeof(string[]), propriedade.PropertyType);
        Assert.NotNull(propriedade.GetCustomAttribute<ParameterAttribute>());
    }

    [Fact]
    public void Erros_SemValorAtribuido_DeveSerNulo()
    {
        var componente = new FieldError();

        Assert.Null(componente.Erros);
    }

    [Fact]
    public void FieldError_DeveSerUmComponenteRazor()
    {
        Assert.True(typeof(ComponentBase).IsAssignableFrom(typeof(FieldError)));
    }
}
