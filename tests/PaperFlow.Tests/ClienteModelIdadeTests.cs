using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Tests;

public class ClienteModelIdadeTests
{
    [Fact]
    public void CalcularIdade_NoAniversario_DeveContarOAnoCompleto()
    {
        var hoje = new DateTime(2026, 1, 1);
        var nascimento = new DateTime(2006, 1, 1);

        Assert.Equal(20, ClienteModel.CalcularIdade(hoje, nascimento));
    }

    [Fact]
    public void CalcularIdade_DiaAntesDoAniversario_DeveManterOAnoAnterior()
    {
        var hoje = new DateTime(2025, 12, 31);
        var nascimento = new DateTime(2006, 1, 1);

        Assert.Equal(19, ClienteModel.CalcularIdade(hoje, nascimento));
    }

    [Fact]
    public void CalcularIdade_DiaAposOAniversario_DeveManterOAnoJaContado()
    {
        var hoje = new DateTime(2026, 1, 2);
        var nascimento = new DateTime(2006, 1, 1);

        Assert.Equal(20, ClienteModel.CalcularIdade(hoje, nascimento));
    }

    [Fact]
    public void CalcularIdade_NaViradaDoAno_DeveConsiderarAsDatasCompletas()
    {
        var hoje = new DateTime(2026, 1, 1);
        var nascimento = new DateTime(2001, 12, 31);

        Assert.Equal(24, ClienteModel.CalcularIdade(hoje, nascimento));
    }

    [Fact]
    public void CalcularIdade_DataDeNascimentoNoFuturo_DeveResultarEmIdadeNegativa()
    {
        var hoje = new DateTime(2026, 12, 1);
        var nascimento = new DateTime(2030, 1, 1);

        Assert.Equal(-4, ClienteModel.CalcularIdade(hoje, nascimento));
    }

    [Fact]
    public void Idade_DeveUsarORelogioCentralizadoPaperFlowTime()
    {
        var nascimento = new DateTime(2000, 1, 1);
        var cliente = new ClienteModel { DataNascimento = nascimento };

        Assert.Equal(
            ClienteModel.CalcularIdade(PaperFlowTime.Now, nascimento),
            cliente.Idade);
    }
}
