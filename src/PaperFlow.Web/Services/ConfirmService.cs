using Microsoft.AspNetCore.Components;
using Radzen;

namespace PaperFlow.Services;

public interface IConfirmService
{
    Task<bool> ConfirmarAsync(string mensagem, string titulo = "Confirmar operação");
    Task<bool> ConfirmarAsync(RenderFragment mensagem, string titulo = "Confirmar operação");
    Task<bool> ConfirmarComDestaqueAsync(string prefixo, string nomeItem, string sufixo, string titulo = "Confirmar operação");
}

public sealed class ConfirmService : IConfirmService
{
    private readonly DialogService _dialogService;

    public ConfirmService(DialogService dialogService)
    {
        _dialogService = dialogService;
    }

    public Task<bool> ConfirmarAsync(string mensagem, string titulo = "Confirmar operação") =>
        ConfirmarAsync(builder => builder.AddContent(0, mensagem), titulo);

    public Task<bool> ConfirmarComDestaqueAsync(string prefixo, string nomeItem, string sufixo, string titulo = "Confirmar operação") =>
        ConfirmarAsync(builder =>
        {
            builder.AddContent(0, prefixo);
            builder.OpenElement(1, "strong");
            builder.AddContent(2, nomeItem);
            builder.CloseElement();
            builder.AddContent(3, sufixo);
        }, titulo);

    public async Task<bool> ConfirmarAsync(RenderFragment mensagem, string titulo = "Confirmar operação")
    {
        var confirmado = await _dialogService.Confirm(
            mensagem,
            titulo,
            new ConfirmOptions
            {
                OkButtonText = "Confirmar",
                CancelButtonText = "Cancelar",
                ShowClose = false,
                CloseDialogOnOverlayClick = false,
                CloseDialogOnEsc = false
            });

        return confirmado == true;
    }
}
