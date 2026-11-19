using Microsoft.AspNetCore.Components;
using Radzen;

namespace PaperFlow.Services;

public interface IConfirmService
{
    Task<bool> ConfirmarAsync(string mensagem, string titulo = "Confirmar operação");
    Task<bool> ConfirmarAsync(RenderFragment mensagem, string titulo = "Confirmar operação");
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
