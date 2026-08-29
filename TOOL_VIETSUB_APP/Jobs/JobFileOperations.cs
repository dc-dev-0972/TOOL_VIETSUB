using TOOL_VIETSUB_APP.Core;

namespace TOOL_VIETSUB_APP.Jobs;

internal static class JobFileOperations
{
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(200),
        TimeSpan.FromMilliseconds(400),
    ];

    public static async Task MoveWithRetryAsync(
        string sourcePath,
        string destinationPath,
        bool overwrite,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(sourcePath, destinationPath, overwrite);
                return;
            }
            catch (Exception exception) when (
                IsTransientFileAccess(exception)
                && attempt < RetryDelays.Length)
            {
                await Task.Delay(RetryDelays[attempt], cancellationToken);
            }
        }
    }

    public static async Task<bool> TryDeleteAsync(
        string path,
        AppPaths paths,
        Guid projectId,
        Guid jobId,
        string operation)
    {
        Exception? lastException = null;
        for (var attempt = 0; attempt <= RetryDelays.Length; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return true;
            }
            catch (Exception exception) when (IsTransientFileAccess(exception))
            {
                lastException = exception;
                if (attempt < RetryDelays.Length)
                {
                    await Task.Delay(RetryDelays[attempt], CancellationToken.None);
                }
            }
        }

        await JobDiagnostics.TryAppendAsync(
            paths,
            projectId,
            jobId,
            operation,
            lastException ?? new IOException("Không thể xóa file tạm."),
            path);
        return false;
    }

    public static bool IsTransientFileAccess(Exception exception) =>
        exception is IOException or UnauthorizedAccessException;
}
