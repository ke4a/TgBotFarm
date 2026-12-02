using BotFarm.Core.Models;

namespace BotFarm.Core.UnitTests.Services;

[TestFixture]
public class BackupOperationFailureTextsTests
{
    private static IEnumerable<BackupOperationFailure> AllFailures() => Enum.GetValues<BackupOperationFailure>();

    [TestCaseSource(nameof(AllFailures))]
    public void ToEnglishText_ForEveryFailure_ReturnsASentence(BackupOperationFailure failure)
    {
        Assert.That(failure.ToEnglishText(), Does.EndWith("."));
    }

    [Test]
    public void ToEnglishText_ForNotConfigured_SaysBackupCopiesAreNotSetUp()
    {
        Assert.That(
            BackupOperationFailure.NotConfigured.ToEnglishText(),
            Is.EqualTo("Backup copies to the SFTP server are not set up."));
    }
}
