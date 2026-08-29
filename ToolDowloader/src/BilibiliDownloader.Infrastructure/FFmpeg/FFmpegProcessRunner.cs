using System.Diagnostics;
using System.Text;

namespace BilibiliDownloader.Infrastructure.FFmpeg;

public sealed record FFmpegRunResult(int ExitCode, string StandardOutput, string StandardError);

public interface IFFmpegProcessRunner
{
    Task<FFmpegRunResult> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        IProgress<string>? standardOutputProgress = null);
}

public sealed class FFmpegProcessRunner : IFFmpegProcessRunner
{
    private const int MaximumCapturedCharacters = 1_000_000;

    public async Task<FFmpegRunResult> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        IProgress<string>? standardOutputProgress = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start FFmpeg.");
        }

        var standardOutput = ReadBoundedAsync(process.StandardOutput, cancellationToken, standardOutputProgress);
        var standardError = ReadBoundedAsync(process.StandardError, cancellationToken, null);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return new FFmpegRunResult(
                process.ExitCode,
                await standardOutput.ConfigureAwait(false),
                await standardError.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            TryTerminate(process);
            try
            {
                await Task.WhenAll(standardOutput, standardError).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Observe cancelled reader tasks after terminating FFmpeg.
            }
            throw;
        }
    }

    private static async Task<string> ReadBoundedAsync(
        StreamReader reader,
        CancellationToken cancellationToken,
        IProgress<string>? lineProgress)
    {
        var result = new StringBuilder();
        var line = lineProgress is null ? null : new StringBuilder(256);
        var buffer = new char[4096];
        while (true)
        {
            var read = await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                if (line is { Length: > 0 })
                {
                    lineProgress!.Report(line.ToString());
                }

                return result.ToString();
            }

            var remaining = MaximumCapturedCharacters - result.Length;
            if (remaining > 0)
            {
                result.Append(buffer, 0, Math.Min(remaining, read));
            }

            if (line is null)
            {
                continue;
            }

            for (var index = 0; index < read; index++)
            {
                var character = buffer[index];
                if (character is '\r' or '\n')
                {
                    if (line.Length > 0)
                    {
                        lineProgress!.Report(line.ToString());
                        line.Clear();
                    }

                    continue;
                }

                if (line.Length < 4096)
                {
                    line.Append(character);
                }
            }
        }
    }

    private static void TryTerminate(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5_000);
            }
        }
        catch (InvalidOperationException)
        {
            // Process already exited.
        }
    }
}
