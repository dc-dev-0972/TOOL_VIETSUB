using System.Diagnostics;
using TOOL_VIETSUB_APP.Media;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class FfmpegProgressRunnerTests
{
    [Fact]
    public async Task ProgressCallbackFailure_TerminatesEncoderAndPreservesOriginalException()
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-Command");
        startInfo.ArgumentList.Add("Start-Sleep -Seconds 30");
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Cannot start test process.");
        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                FfmpegProgressRunner.ReportProgressAndTerminateOnFailureAsync(
                        process,
                        _ => ValueTask.FromException(
                            new InvalidOperationException("progress persistence failed")),
                        50)
                    .AsTask());

            Assert.Equal("progress persistence failed", exception.Message);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(process.HasExited);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }
}
