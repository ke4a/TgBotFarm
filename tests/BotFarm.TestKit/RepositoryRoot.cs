using NUnit.Framework;

namespace BotFarm.TestKit;

/// <summary>
/// Locates the repository the tests were built from, for tests that read its tracked files.
/// </summary>
public static class RepositoryRoot
{
    /// <summary>
    /// Returns the nearest folder above the test output that contains <c>BotFarm.sln</c>.
    /// </summary>
    public static string Find()
    {
        for (var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); folder is not null;
             folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BotFarm.sln")))
            {
                return folder.FullName;
            }
        }

        Assert.Fail("No folder above the test output contains BotFarm.sln.");
        return string.Empty;
    }
}
