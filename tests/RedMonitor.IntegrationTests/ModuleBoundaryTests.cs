using RedMonitor.Storage;
using RedMonitor.Windows;
using Xunit;

namespace RedMonitor.IntegrationTests;

public sealed class ModuleBoundaryTests
{
    [Fact]
    public void Modules_AreLoadable_WithExpectedIdentities()
    {
        Assert.Equal("RedMonitor.Windows", WindowsModule.Name);
        Assert.Equal("RedMonitor.Storage", StorageModule.Name);
    }
}
