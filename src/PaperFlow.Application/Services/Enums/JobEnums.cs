namespace PaperFlow.Services.Enums;

public enum JobAgendadoTipo
{
    MovimentoPedidos = 1
}

public enum JobAgendadoFrequencia
{
    Diaria = 1,
    Intervalo = 2,
    Semanal = 3
}

public enum JobAgendadoOrigem
{
    Agendado = 1,
    Manual = 2
}

public enum JobExecucaoStatus
{
    Aguardando = 0,
    Executando = 1,
    Concluido = 2,
    Falhou = 3,
    Cancelado = 4
}

public enum JobEmailStatus
{
    Pendente = 0,
    Enviado = 1,
    Falhou = 2
}
