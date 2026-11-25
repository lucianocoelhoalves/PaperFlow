using System.Reflection;
using Microsoft.AspNetCore.Components;
using PaperFlow.Components.Dialogs;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class DialogosValidacaoApplicationTests
{
    [Fact]
    public async Task Criar_SemCliente_DeveUsarErroDaApplication()
    {
        var notificacoes = new NotificacoesFalso();
        var dialogo = new PedidoFormDialog();
        DefinirMembro(dialogo, "ValidadorPedido", new PedidoValidator());
        DefinirMembro(dialogo, "Notificacoes", notificacoes);

        var novoPedido = ObterMembro(dialogo, "NovoPedido")!;
        DefinirMembro(novoPedido, "ClienteId", 0);
        DefinirMembro(novoPedido, "DataPrevisaoEntrega", new DateTime(2026, 12, 10));
        var itens = (List<ItemPedidoModel>)ObterMembro(novoPedido, "Itens")!;
        itens.Add(new ItemPedidoModel { IdProduto = 1, Quantidade = 1, ValorUnitario = 10.00 });

        await InvokeAsync(dialogo, "Criar", novoPedido);

        var erros = ObterErros(dialogo, "_errosCriacao");
        Assert.Equal(
            new[] { "Selecione o cliente para criar o pedido." },
            erros["ClienteId"]);
        Assert.Contains("Informe os campos obrigatórios para criar o pedido.", notificacoes.Avisos);
    }

    [Fact]
    public async Task Criar_SemItens_DeveExporErroAgregadoDaApplication()
    {
        var dialogo = new PedidoFormDialog();
        DefinirMembro(dialogo, "ValidadorPedido", new PedidoValidator());
        DefinirMembro(dialogo, "Notificacoes", new NotificacoesFalso());

        var novoPedido = ObterMembro(dialogo, "NovoPedido")!;
        DefinirMembro(novoPedido, "ClienteId", 1);
        DefinirMembro(novoPedido, "DataPrevisaoEntrega", new DateTime(2026, 12, 10));

        await InvokeAsync(dialogo, "Criar", novoPedido);

        var erros = ObterErros(dialogo, "_errosCriacao");
        Assert.Equal(
            new[] { "Adicione pelo menos um item ao pedido." },
            erros["Itens"]);
    }

    [Fact]
    public async Task SalvarPrevisaoEntrega_SemData_DeveUsarErroDaApplication()
    {
        var notificacoes = new NotificacoesFalso();
        var dialogo = new PedidoFormDialog();
        DefinirMembro(dialogo, "ValidadorPedido", new PedidoValidator());
        DefinirMembro(dialogo, "Notificacoes", notificacoes);
        DefinirMembro(dialogo, "DataPrevisaoEntregaEdicao", null);

        await InvokeAsync(dialogo, "SalvarPrevisaoEntrega");

        var mensagem = "Informe uma data de previsão de entrega válida.";
        var erros = ObterErros(dialogo, "_errosPrevisao");
        Assert.Equal(new[] { mensagem }, erros["DataPrevisaoEntrega"]);
        Assert.Contains(mensagem, notificacoes.Avisos);
    }

    [Fact]
    public async Task Salvar_ItemDuplicado_DeveUsarMensagemCanonicaDaApplication()
    {
        var dialogo = new ItemPedidoFormDialog();
        DefinirMembro(dialogo, "ValidadorItem", new ItemPedidoValidator());
        DefinirMembro(dialogo, "Notificacoes", new NotificacoesFalso());
        DefinirMembro(dialogo, "ProdutosJaAdicionados", new[] { 2, 3 });
        DefinirMembro(dialogo, "AoAdicionar", EventCallback.Factory.Create<ItemPedidoModel>(this, _ => { }));

        var item = new ItemPedidoModel
        {
            IdProduto = 2,
            Quantidade = 1,
            ValorUnitario = 10.00
        };

        await InvokeAsync(dialogo, "Salvar", item);

        var erros = ObterErros(dialogo, "_erros");
        Assert.Equal(
            new[] { "Não é possível adicionar o mesmo produto mais de uma vez ao pedido." },
            erros[nameof(ItemPedidoModel.IdProduto)]);
    }

    [Fact]
    public async Task Salvar_EntregaSemData_DeveUsarErroDaApplication()
    {
        var dialogo = new EntregaFormDialog();
        DefinirMembro(dialogo, "ValidadorPedido", new PedidoValidator());
        var formulario = ObterMembro(dialogo, "Formulario")!;
        DefinirMembro(formulario, "DataEntrega", null);

        await InvokeAsync(dialogo, "Salvar", formulario);

        var erros = ObterErros(dialogo, "_erros");
        Assert.Equal(new[] { "Informe uma data de entrega válida." }, erros["DataEntrega"]);
    }

    [Fact]
    public async Task Salvar_ReaberturaSemMotivo_DeveUsarErroDaApplication()
    {
        var dialogo = new ReabrirPedidoDialog();
        DefinirMembro(dialogo, "ValidadorPedido", new PedidoValidator());
        var formulario = ObterMembro(dialogo, "Formulario")!;
        DefinirMembro(formulario, "Motivo", " ");

        await InvokeAsync(dialogo, "Salvar", formulario);

        var erros = ObterErros(dialogo, "_erros");
        Assert.Equal(new[] { "Informe o motivo da reabertura." }, erros["Motivo"]);
    }

    [Fact]
    public async Task Salvar_JobComEmailInvalido_DeveUsarErroDaApplication()
    {
        var notificacoes = new NotificacoesFalso();
        var dialogo = new JobFormDialog();
        DefinirMembro(dialogo, "ValidadorJob", new JobAgendadoValidator());
        DefinirMembro(dialogo, "Notificacoes", notificacoes);

        var modelo = ObterMembro(dialogo, "Modelo")!;
        DefinirMembro(modelo, "Nome", "Job de teste");
        DefinirMembro(modelo, "Email", "email-invalido");
        DefinirMembro(modelo, "Tipo", JobAgendadoTipo.MovimentoPedidos);
        DefinirMembro(modelo, "Frequencia", JobAgendadoFrequencia.Diaria);

        await InvokeAsync(dialogo, "Salvar", modelo);

        var erros = ObterErros(dialogo, "_erros");
        Assert.Contains("Informe um e-mail válido.", erros["Email"]);
        Assert.Contains("Revise os campos destacados.", notificacoes.Erros);
    }

    private static void DefinirMembro(object destino, string nome, object? valor)
    {
        var tipo = destino.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        var propriedade = tipo.GetProperty(nome, flags);
        if (propriedade is not null)
        {
            propriedade.SetValue(destino, valor);
            return;
        }

        var campo = tipo.GetField(nome, flags)
            ?? throw new InvalidOperationException($"{nome} não encontrado.");
        campo.SetValue(destino, valor);
    }

    private static object? ObterMembro(object origem, string nome)
    {
        var tipo = origem.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        var propriedade = tipo.GetProperty(nome, flags);
        if (propriedade is not null)
        {
            return propriedade.GetValue(origem);
        }

        var campo = tipo.GetField(nome, flags)
            ?? throw new InvalidOperationException($"{nome} não encontrado.");
        return campo.GetValue(origem);
    }

    private static IDictionary<string, string[]> ObterErros(object origem, string nome) =>
        (IDictionary<string, string[]>)ObterMembro(origem, nome)!;

    private static async Task InvokeAsync(object alvo, string nome, params object[] argumentos)
    {
        var metodo = alvo.GetType().GetMethod(
            nome,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{nome} não encontrado.");

        await (metodo.Invoke(alvo, argumentos) as Task
            ?? throw new InvalidOperationException($"{nome} não retornou Task."));
    }

    private sealed class NotificacoesFalso : IAppNotificationService
    {
        public List<string> Avisos { get; } = new();
        public List<string> Erros { get; } = new();

        public void Success(string detail, string summary = "Sucesso")
        {
        }

        public void Error(string detail, string summary = "Erro") => Erros.Add(detail);

        public void Warning(string detail, string summary = "Atenção") => Avisos.Add(detail);

        public void Info(string detail, string summary = "Informação")
        {
        }

        public void Resultado(ServiceResult resultado, string summarySucesso = "Sucesso")
        {
        }
    }
}
