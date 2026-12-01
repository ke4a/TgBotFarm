using BotFarm.Core.Services;
using BotFarm.TestKit;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class DiskSpaceTests
{
    [Test]
    public void GetAvailableBytes_ForAFolder_ReportsFreeSpace()
    {
        using var directory = new TempDirectoryScope("BotFarmDiskSpaceTests");

        var available = new DiskSpace().GetAvailableBytes(directory.RootPath);

        Assert.That(available, Is.GreaterThan(0));
    }
}
