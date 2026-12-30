using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Fetchly.Tests;

[TestClass]
public sealed class PipelineTests
{
    /// <summary>
    /// Version 1.2.0 of Waitr did not publish at first: all tests passed, but the test process was stopped before it
    /// had written its coverage, which then counted as 0%.
    /// </summary>
    [TestMethod]
    public void ThePipelineGivesCoverageTimeToBeWritten()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
        {
            return;
        }

        var milliseconds = Environment.GetEnvironmentVariable("VSTEST_TESTHOST_SHUTDOWN_TIMEOUT");
        Assert.IsTrue(int.TryParse(milliseconds, out var time) && time >= 5000,
            $"Set VSTEST_TESTHOST_SHUTDOWN_TIMEOUT to at least 5000 in the workflow. It is '{milliseconds}'.");
    }
}
