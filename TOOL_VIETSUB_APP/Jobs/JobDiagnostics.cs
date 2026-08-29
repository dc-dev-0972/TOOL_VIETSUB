using System.Text.Json;
using TOOL_VIETSUB_APP.Core;

namespace TOOL_VIETSUB_APP.Jobs;

internal static class JobDiagnostics
{
    public static async Task TryAppendAsync(
        AppPaths paths,
        Guid projectId,
        Guid jobId,
        string operation,
        Exception exception,
        string? affectedPath = null)
    {
        try
        {
            var diagnosticPath = paths.GetProjectPath(
                projectId,
                "logs",
                $"job-{jobId:N}.diagnostics.jsonl");
            var line = JsonSerializer.Serialize(new
            {
                timestampUtc = DateTime.UtcNow,
                severity = "ERROR",
                operation,
                exceptionType = exception.GetType().FullName,
                exception.Message,
                exception.StackTrace,
                affectedPath,
            });
            await File.AppendAllTextAsync(
                diagnosticPath,
                line + Environment.NewLine,
                CancellationToken.None);
        }
        catch
        {
            // Diagnostics must never replace the original job failure.
        }
    }
}
