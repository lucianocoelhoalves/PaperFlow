namespace PaperFlow.Services;

public interface IJobSchedulerDispatch
{
    Task DispararAgoraAsync(int idJobAgendado);
}
