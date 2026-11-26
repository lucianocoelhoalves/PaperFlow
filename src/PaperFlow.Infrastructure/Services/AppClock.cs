using PaperFlow.Services;

namespace PaperFlow.Services;

public sealed class AppClock : IAppClock
{
    public DateTime Now => PaperFlowTime.Now;
}
