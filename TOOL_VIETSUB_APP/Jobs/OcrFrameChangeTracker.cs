using OpenCvSharp;

namespace TOOL_VIETSUB_APP.Jobs;

internal enum OcrFrameDecisionKind
{
    Hold,
    Reuse,
    Recognize,
}

internal readonly record struct OcrFrameDecision(
    OcrFrameDecisionKind Kind,
    long TimestampMilliseconds);

internal sealed class OcrFrameChangeTracker(
    int maximumReuseFrames,
    double changeThresholdRatio = 0.0045) : IDisposable
{
    private readonly int _maximumReuseFrames = Math.Max(1, maximumReuseFrames);
    private readonly double _changeThresholdRatio = Math.Clamp(
        changeThresholdRatio,
        0.001,
        0.05);
    private Mat? _previousRawSignature;
    private Mat? _recognizedStableSignature;
    private long _pendingTimestamp;
    private bool _changePending;
    private bool _disposed;
    private int _framesSinceRecognition;

    public OcrFrameDecision Analyze(Mat rawSignature, long timestampMilliseconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_previousRawSignature is null)
        {
            _previousRawSignature = rawSignature.Clone();
            _pendingTimestamp = timestampMilliseconds;
            _changePending = true;
            return new OcrFrameDecision(OcrFrameDecisionKind.Hold, timestampMilliseconds);
        }

        using var stableSignature = BuildTemporallyStableSignature(
            _previousRawSignature,
            rawSignature);
        _previousRawSignature.Dispose();
        _previousRawSignature = rawSignature.Clone();

        if (_recognizedStableSignature is null)
        {
            UpdateRecognizedSignature(stableSignature);
            var firstTimestamp = _pendingTimestamp;
            _changePending = false;
            return new OcrFrameDecision(OcrFrameDecisionKind.Recognize, firstTimestamp);
        }

        var unchanged = OcrJobExecutor.CalculateSignatureDifferenceRatio(
            _recognizedStableSignature,
            stableSignature) <= _changeThresholdRatio;
        if (_framesSinceRecognition >= _maximumReuseFrames)
        {
            UpdateRecognizedSignature(stableSignature);
            _changePending = false;
            return new OcrFrameDecision(OcrFrameDecisionKind.Recognize, timestampMilliseconds);
        }

        if (!_changePending)
        {
            if (unchanged)
            {
                _framesSinceRecognition++;
                return new OcrFrameDecision(OcrFrameDecisionKind.Reuse, timestampMilliseconds);
            }

            _changePending = true;
            _pendingTimestamp = timestampMilliseconds;
            return new OcrFrameDecision(OcrFrameDecisionKind.Hold, timestampMilliseconds);
        }

        if (unchanged)
        {
            _changePending = false;
            _framesSinceRecognition++;
            return new OcrFrameDecision(OcrFrameDecisionKind.Reuse, timestampMilliseconds);
        }

        UpdateRecognizedSignature(stableSignature);
        var effectiveTimestamp = _pendingTimestamp;
        _changePending = false;
        return new OcrFrameDecision(OcrFrameDecisionKind.Recognize, effectiveTimestamp);
    }

    internal static Mat BuildTemporallyStableSignature(Mat previous, Mat current)
    {
        using var kernel = Cv2.GetStructuringElement(
            MorphShapes.Rect,
            new OpenCvSharp.Size(3, 3));
        using var dilatedPrevious = new Mat();
        using var dilatedCurrent = new Mat();
        Cv2.Dilate(previous, dilatedPrevious, kernel);
        Cv2.Dilate(current, dilatedCurrent, kernel);
        using var currentSupportedByPrevious = new Mat();
        using var previousSupportedByCurrent = new Mat();
        Cv2.BitwiseAnd(current, dilatedPrevious, currentSupportedByPrevious);
        Cv2.BitwiseAnd(previous, dilatedCurrent, previousSupportedByCurrent);
        var stable = new Mat();
        Cv2.BitwiseOr(currentSupportedByPrevious, previousSupportedByCurrent, stable);
        return stable;
    }

    private void UpdateRecognizedSignature(Mat signature)
    {
        _recognizedStableSignature?.Dispose();
        _recognizedStableSignature = signature.Clone();
        _framesSinceRecognition = 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _previousRawSignature?.Dispose();
        _recognizedStableSignature?.Dispose();
        _previousRawSignature = null;
        _recognizedStableSignature = null;
    }
}
