using TOOL_VIETSUB_APP.Core;
using TOOL_VIETSUB_APP.Jobs;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class FullExportJobExecutorTests
{
    [Fact]
    public async Task ExecuteAsync_OnExportRetry_DoesNotRebuildCompletedVoiceTimeline()
    {
        var timeline = new RecordingExecutor("SYNC_VOICE");
        var export = new RecordingExecutor("EXPORT_VIDEO");
        var job = new LocalJob
        {
            Steps =
            [
                new LocalJobStep
                {
                    Code = "SYNC_VOICE",
                    Status = LocalJobStatus.Completed,
                    ProgressPercent = 100,
                },
                new LocalJobStep { Code = "EXPORT_VIDEO" },
            ],
        };
        var updates = new List<JobProgressUpdate>();

        await new FullExportJobExecutor(timeline, export).ExecuteAsync(
            job,
            update =>
            {
                updates.Add(update);
                return ValueTask.CompletedTask;
            },
            CancellationToken.None);

        Assert.Equal(0, timeline.CallCount);
        Assert.Equal(1, export.CallCount);
        Assert.Equal(100, Assert.Single(updates).StepProgressPercent);
        Assert.Equal(100, Assert.Single(updates).JobProgressPercent);
    }

    private sealed class RecordingExecutor(string stepCode) : ILocalJobExecutor
    {
        public int CallCount { get; private set; }

        public async Task ExecuteAsync(
            LocalJob job,
            Func<JobProgressUpdate, ValueTask> reportProgress,
            CancellationToken cancellationToken)
        {
            CallCount++;
            await reportProgress(new JobProgressUpdate(stepCode, 100, 100));
        }
    }
}
