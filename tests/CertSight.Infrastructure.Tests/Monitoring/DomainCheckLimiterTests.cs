using CertSight.Infrastructure.Monitoring;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tests.Monitoring;

public sealed class DomainCheckLimiterTests
{
    [Fact]
    public async Task LimitsConcurrentCallsAndReleasesSlotsAfterFailures()
    {
        using var limiter = new DomainCheckLimiter(Options.Create(new MonitoringOptions { MaxParallelChecks = 1 }));
        var cancellationToken = TestContext.Current.CancellationToken;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = limiter.RunAsync<bool>(async () =>
        {
            started.SetResult();
            await release.Task.WaitAsync(cancellationToken);
            throw new InvalidOperationException("test failure");
        }, cancellationToken);
        await started.Task.WaitAsync(cancellationToken);
        var second = limiter.RunAsync(() =>
        {
            secondStarted.SetResult();
            return Task.FromResult(true);
        }, cancellationToken);
        Assert.False(secondStarted.Task.IsCompleted);

        release.SetResult();
        await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        Assert.True(await second);
        Assert.True(secondStarted.Task.IsCompleted);
    }

    [Fact]
    public async Task CancellingAWaitingCallDoesNotConsumeASlot()
    {
        using var limiter = new DomainCheckLimiter(Options.Create(new MonitoringOptions { MaxParallelChecks = 1 }));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = limiter.RunAsync(async () =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        }, TestContext.Current.CancellationToken);
        await entered.Task.WaitAsync(TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => limiter.RunAsync(() => Task.FromResult(true), cancellation.Token));
        release.SetResult();
        Assert.True(await first);
        Assert.True(await limiter.RunAsync(() => Task.FromResult(true), TestContext.Current.CancellationToken));
    }
}
