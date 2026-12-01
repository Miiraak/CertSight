using CertSight.Server;

namespace CertSight.Server.Tests;

public sealed class ProcessSamplerTests
{
    [Fact]
    public void CpuIsNormalizedAcrossProcessors()
    {
        Assert.Equal(25, ProcessSampler.CpuPercent(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4), 4));
    }

    [Theory]
    [InlineData(-1, 5, 2, 0)]
    [InlineData(30, 5, 2, 100)]
    [InlineData(1, 0, 2, 0)]
    public void CpuStaysWithinBounds(double processorSeconds, double elapsedSeconds, int processors, double expected)
    {
        Assert.Equal(expected, ProcessSampler.CpuPercent(
            TimeSpan.FromSeconds(processorSeconds), TimeSpan.FromSeconds(elapsedSeconds), processors));
    }
}
