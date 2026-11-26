using PaperFlow.Services;

namespace PaperFlow.Tests;

public sealed class TestAppClock : IAppClock
{
    public DateTime Now { get; set; } = DateTime.SpecifyKind(new DateTime(2026, 11, 25, 10, 0, 0), DateTimeKind.Unspecified);
}
