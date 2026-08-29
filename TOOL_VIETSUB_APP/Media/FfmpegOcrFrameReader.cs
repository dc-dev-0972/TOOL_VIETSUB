using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using TOOL_VIETSUB_APP.Jobs;

namespace TOOL_VIETSUB_APP.Media;

public sealed class FfmpegOcrFrameReader
{
    private const int BufferedFrameCount = 12;
    private const int MaximumEncodedFrameBytes = 16 * 1024 * 1024;

    public async IAsyncEnumerable<byte[]> ReadAsync(
        string ffmpegPath,
        string sourcePath,
        string videoFilter,
        double startSeconds,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ffmpegPath) || !File.Exists(ffmpegPath))
        {
            throw new LocalJobException(
                "FFMPEG_NOT_FOUND",
                "Không tìm thấy FFmpeg. Hãy kiểm tra lại cấu hình công cụ media.",
                retryable: false);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in BuildArguments(sourcePath, videoFilter, startSeconds))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new LocalJobException("FFMPEG_START_FAILED", "Không thể khởi động FFmpeg.");
            }

            try
            {
                process.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
            {
                // Priority is only a responsiveness hint.
            }
        }
        catch (Win32Exception)
        {
            throw new LocalJobException(
                "FFMPEG_START_FAILED",
                "Windows không thể khởi động FFmpeg. Hãy kiểm tra quyền truy cập và cấu hình công cụ media.");
        }

        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(BufferedFrameCount)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
        var errorTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var producerTask = ProduceFramesAsync(
            process,
            channel.Writer,
            errorTask,
            linkedCancellation.Token);

        try
        {
            await foreach (var frame in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return frame;
            }

            await producerTask;
        }
        finally
        {
            linkedCancellation.Cancel();
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None);
                }
                catch (InvalidOperationException)
                {
                    // The process exited between the state check and termination.
                }
            }

            try
            {
                await producerTask;
            }
            catch (OperationCanceledException) when (linkedCancellation.IsCancellationRequested)
            {
                // Cleanup stopped the producer. Preserve the exception (if any)
                // that caused the consumer to leave the iterator.
            }
        }
    }

    public async IAsyncEnumerable<byte[]> ReadRawAsync(
        string ffmpegPath,
        string sourcePath,
        string videoFilter,
        int frameWidth,
        int frameHeight,
        double startSeconds,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ValidateFfmpeg(ffmpegPath);
        if (frameWidth is < 2 or > 4096 || frameHeight is < 2 or > 4096)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameWidth),
                "Kích thước frame OCR raw không hợp lệ.");
        }

        var frameBytes = checked(frameWidth * frameHeight * 3);
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in BuildRawArguments(sourcePath, videoFilter, startSeconds))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = StartProcess(startInfo);
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(BufferedFrameCount)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
        var errorTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var producerTask = ProduceRawFramesAsync(
            process,
            channel.Writer,
            errorTask,
            frameBytes,
            linkedCancellation.Token);

        try
        {
            await foreach (var frame in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return frame;
            }

            await producerTask;
        }
        finally
        {
            linkedCancellation.Cancel();
            await StopProcessAsync(process);
            try
            {
                await producerTask;
            }
            catch (OperationCanceledException) when (linkedCancellation.IsCancellationRequested)
            {
                // Cleanup stopped the producer after the consumer left the stream.
            }
        }
    }

    private static void ValidateFfmpeg(string ffmpegPath)
    {
        if (string.IsNullOrWhiteSpace(ffmpegPath) || !File.Exists(ffmpegPath))
        {
            throw new LocalJobException(
                "FFMPEG_NOT_FOUND",
                "Không tìm thấy FFmpeg. Hãy kiểm tra lại cấu hình công cụ media.",
                retryable: false);
        }
    }

    private static Process StartProcess(ProcessStartInfo startInfo)
    {
        var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                process.Dispose();
                throw new LocalJobException("FFMPEG_START_FAILED", "Không thể khởi động FFmpeg.");
            }

            try
            {
                process.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
            {
                // Priority is only a responsiveness hint.
            }

            return process;
        }
        catch (Win32Exception)
        {
            process.Dispose();
            throw new LocalJobException(
                "FFMPEG_START_FAILED",
                "Windows không thể khởi động FFmpeg. Hãy kiểm tra quyền truy cập và cấu hình công cụ media.");
        }
    }

    private static async Task StopProcessAsync(Process process)
    {
        if (process.HasExited)
        {
            return;
        }

        try
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            // The process exited between the state check and termination.
        }
    }

    internal static IReadOnlyList<string> BuildArguments(
        string sourcePath,
        string videoFilter,
        double startSeconds)
    {
        var arguments = new List<string>
        {
            "-hide_banner",
            "-v", "error",
        };
        if (startSeconds > 0)
        {
            arguments.Add("-ss");
            arguments.Add(startSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        }

        arguments.AddRange(
        [
            "-i", sourcePath,
            "-map", "0:v:0",
            "-an",
            "-sn",
            "-dn",
            "-vf", videoFilter,
            "-c:v", "mjpeg",
            "-q:v", "4",
            "-f", "image2pipe",
            "pipe:1",
        ]);
        return arguments;
    }

    internal static IReadOnlyList<string> BuildRawArguments(
        string sourcePath,
        string videoFilter,
        double startSeconds)
    {
        var arguments = new List<string>
        {
            "-hide_banner",
            "-v", "error",
        };
        if (startSeconds > 0)
        {
            arguments.Add("-ss");
            arguments.Add(startSeconds.ToString(
                "0.###",
                System.Globalization.CultureInfo.InvariantCulture));
        }

        arguments.AddRange(
        [
            "-i", sourcePath,
            "-map", "0:v:0",
            "-an",
            "-sn",
            "-dn",
            "-vf", videoFilter,
            "-pix_fmt", "bgr24",
            "-f", "rawvideo",
            "pipe:1",
        ]);
        return arguments;
    }

    private static async Task ProduceFramesAsync(
        Process process,
        ChannelWriter<byte[]> writer,
        Task<string> errorTask,
        CancellationToken cancellationToken)
    {
        Exception? failure = null;
        try
        {
            var parser = new JpegFrameParser(MaximumEncodedFrameBytes);
            var buffer = new byte[128 * 1024];
            while (true)
            {
                var read = await process.StandardOutput.BaseStream.ReadAsync(buffer, cancellationToken);
                if (read == 0)
                {
                    break;
                }

                foreach (var frame in parser.Append(buffer.AsSpan(0, read)))
                {
                    await writer.WriteAsync(frame, cancellationToken);
                }
            }

            await process.WaitForExitAsync(cancellationToken);
            var standardError = await errorTask;
            if (process.ExitCode != 0)
            {
                throw new LocalJobException(
                    "FFMPEG_PROCESS_FAILED",
                    "FFmpeg không thể trích luồng frame OCR: " + GetLastErrorLine(standardError));
            }
        }
        catch (Exception exception)
        {
            failure = exception;
            throw;
        }
        finally
        {
            writer.TryComplete(failure);
        }
    }

    private static async Task ProduceRawFramesAsync(
        Process process,
        ChannelWriter<byte[]> writer,
        Task<string> errorTask,
        int frameBytes,
        CancellationToken cancellationToken)
    {
        Exception? failure = null;
        try
        {
            while (true)
            {
                var frame = new byte[frameBytes];
                var offset = 0;
                while (offset < frame.Length)
                {
                    var read = await process.StandardOutput.BaseStream.ReadAsync(
                        frame.AsMemory(offset),
                        cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    offset += read;
                }

                if (offset == 0)
                {
                    break;
                }
                if (offset != frame.Length)
                {
                    throw new LocalJobException(
                        "OCR_FRAME_INVALID",
                        "FFmpeg trả về frame OCR raw không đầy đủ.");
                }

                await writer.WriteAsync(frame, cancellationToken);
            }

            await process.WaitForExitAsync(cancellationToken);
            var standardError = await errorTask;
            if (process.ExitCode != 0)
            {
                throw new LocalJobException(
                    "FFMPEG_PROCESS_FAILED",
                    "FFmpeg không thể trích luồng frame OCR raw: " + GetLastErrorLine(standardError));
            }
        }
        catch (Exception exception)
        {
            failure = exception;
            throw;
        }
        finally
        {
            writer.TryComplete(failure);
        }
    }

    private static string GetLastErrorLine(string error)
    {
        var line = (error ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault();
        return string.IsNullOrWhiteSpace(line)
            ? "không có thông tin lỗi từ tiến trình."
            : line[..Math.Min(line.Length, 500)];
    }
}

internal sealed class JpegFrameParser(int maximumFrameBytes)
{
    private readonly MemoryStream _frame = new();
    private bool _insideFrame;
    private byte _previous;

    public IReadOnlyList<byte[]> Append(ReadOnlySpan<byte> bytes)
    {
        var completed = new List<byte[]>();
        foreach (var current in bytes)
        {
            if (!_insideFrame)
            {
                if (_previous == 0xFF && current == 0xD8)
                {
                    _insideFrame = true;
                    _frame.SetLength(0);
                    _frame.WriteByte(0xFF);
                    _frame.WriteByte(0xD8);
                }

                _previous = current;
                continue;
            }

            _frame.WriteByte(current);
            if (_frame.Length > maximumFrameBytes)
            {
                throw new LocalJobException(
                    "OCR_FRAME_TOO_LARGE",
                    "Một frame OCR vượt quá giới hạn bộ nhớ cho phép.",
                    retryable: false);
            }

            if (_previous == 0xFF && current == 0xD9)
            {
                completed.Add(_frame.ToArray());
                _frame.SetLength(0);
                _insideFrame = false;
            }

            _previous = current;
        }

        return completed;
    }
}
