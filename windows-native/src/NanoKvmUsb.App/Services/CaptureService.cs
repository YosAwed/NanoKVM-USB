using NanoKvmUsb.App.Models;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Storage;

namespace NanoKvmUsb.App.Services;

public sealed class CaptureService : IAsyncDisposable
{
    private MediaCapture? _capture;
    private MediaPlayer? _player;
    private MediaSource? _source;
    private MediaFrameSource? _frameSource;
    private LowLagMediaRecording? _recording;
    private bool _hasAudio;

    public VideoFormatDescriptor? ActiveFormat { get; private set; }
    public bool IsRecording => _recording is not null;
    public event EventHandler<Exception>? Faulted;

    public async Task<IReadOnlyList<VideoFormatDescriptor>> OpenAsync(
        string videoDeviceId,
        MediaPlayerElement preview,
        string? audioDeviceId = null,
        CancellationToken cancellationToken = default)
    {
        await StopAsync();
        cancellationToken.ThrowIfCancellationRequested();

        var capture = new MediaCapture();
        capture.Failed += OnCaptureFailed;
        var initialized = false;
        if (audioDeviceId is not null)
        {
            try
            {
                await capture.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    VideoDeviceId = videoDeviceId,
                    AudioDeviceId = audioDeviceId,
                    StreamingCaptureMode = StreamingCaptureMode.AudioAndVideo,
                    SharingMode = MediaCaptureSharingMode.ExclusiveControl,
                    MemoryPreference = MediaCaptureMemoryPreference.Auto,
                });
                initialized = true;
                _hasAudio = true;
            }
            catch (Exception error)
            {
                // Fall back to video-only capture (e.g. missing microphone consent).
                System.Diagnostics.Debug.WriteLine($"Audio-and-video capture failed, retrying video-only: {error.Message}");
                capture.Failed -= OnCaptureFailed;
                capture.Dispose();
                capture = new MediaCapture();
                capture.Failed += OnCaptureFailed;
            }
        }

        if (!initialized)
        {
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                VideoDeviceId = videoDeviceId,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                SharingMode = MediaCaptureSharingMode.ExclusiveControl,
                MemoryPreference = MediaCaptureMemoryPreference.Auto,
            });
            _hasAudio = false;
        }

        _capture = capture;
        _frameSource = capture.FrameSources.Values.FirstOrDefault(source =>
            source.Info.SourceKind == MediaFrameSourceKind.Color);
        if (_frameSource is null)
        {
            await StopAsync();
            throw new InvalidOperationException("The selected device has no color video stream.");
        }

        var formats = GetFormats(_frameSource);
        _source = MediaSource.CreateFromMediaFrameSource(_frameSource);
        _player = new MediaPlayer
        {
            AutoPlay = true,
            RealTimePlayback = true,
            Source = _source,
        };
        _player.CommandManager.IsEnabled = false;
        preview.SetMediaPlayer(_player);
        _player.Play();
        ActiveFormat = formats.FirstOrDefault(format => IsCurrentFormat(_frameSource, format));
        return formats;
    }

    public async Task SetFormatAsync(VideoFormatDescriptor requested)
    {
        if (_frameSource is null)
        {
            throw new InvalidOperationException("Open a video device before selecting a format.");
        }

        var format = _frameSource.SupportedFormats.FirstOrDefault(candidate =>
            candidate.VideoFormat.Width == requested.Width &&
            candidate.VideoFormat.Height == requested.Height &&
            string.Equals(candidate.Subtype, requested.Subtype, StringComparison.OrdinalIgnoreCase) &&
            Math.Abs(GetFramesPerSecond(candidate) - requested.FramesPerSecond) < 0.01);
        if (format is null)
        {
            throw new InvalidOperationException("The selected video format is no longer available.");
        }

        await _frameSource.SetFormatAsync(format);
        ActiveFormat = requested;
    }

    /// <summary>Rotates the rendered video. Accepts 0, 90, 180 or 270 degrees (clockwise).</summary>
    public void SetRotation(int degrees)
    {
        if (_player is null)
        {
            return;
        }

        _player.PlaybackSession.PlaybackRotation = degrees switch
        {
            90 => MediaRotation.Clockwise90Degrees,
            180 => MediaRotation.Clockwise180Degrees,
            270 => MediaRotation.Clockwise270Degrees,
            _ => MediaRotation.None,
        };
    }

    public async Task StartRecordingAsync(StorageFile file)
    {
        if (_capture is null)
        {
            throw new InvalidOperationException("Open a video device before recording.");
        }

        if (_recording is not null)
        {
            throw new InvalidOperationException("A recording is already in progress.");
        }

        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Auto);
        if (!_hasAudio)
        {
            profile.Audio = null;
        }

        var recording = await _capture.PrepareLowLagRecordToStorageFileAsync(profile, file);
        await recording.StartAsync();
        _recording = recording;
    }

    public async Task StopRecordingAsync()
    {
        if (_recording is null)
        {
            return;
        }

        var recording = _recording;
        _recording = null;
        await recording.StopAsync();
        await recording.FinishAsync();
    }

    public async Task StopAsync()
    {
        try
        {
            await StopRecordingAsync();
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to finalize the recording: {error.Message}");
        }

        _player?.Pause();
        _player?.Dispose();
        _player = null;
        _source?.Dispose();
        _source = null;
        _frameSource = null;

        if (_capture is not null)
        {
            _capture.Failed -= OnCaptureFailed;
            _capture.Dispose();
            _capture = null;
        }

        _hasAudio = false;
        ActiveFormat = null;
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    private static IReadOnlyList<VideoFormatDescriptor> GetFormats(MediaFrameSource source) =>
        source.SupportedFormats
            .Select(format => new VideoFormatDescriptor(
                format.VideoFormat.Width,
                format.VideoFormat.Height,
                GetFramesPerSecond(format),
                format.Subtype))
            .Distinct()
            .OrderByDescending(format => format.Width * format.Height)
            .ThenByDescending(format => format.FramesPerSecond)
            .ToArray();

    private static double GetFramesPerSecond(MediaFrameFormat format) =>
        format.FrameRate.Denominator == 0
            ? 0
            : (double)format.FrameRate.Numerator / format.FrameRate.Denominator;

    private static bool IsCurrentFormat(MediaFrameSource source, VideoFormatDescriptor format)
    {
        var current = source.CurrentFormat;
        return current.VideoFormat.Width == format.Width &&
               current.VideoFormat.Height == format.Height &&
               string.Equals(current.Subtype, format.Subtype, StringComparison.OrdinalIgnoreCase) &&
               Math.Abs(GetFramesPerSecond(current) - format.FramesPerSecond) < 0.01;
    }

    private void OnCaptureFailed(MediaCapture sender, MediaCaptureFailedEventArgs args) =>
        Faulted?.Invoke(this, new InvalidOperationException($"Media capture failed: {args.Code:X8} {args.Message}"));
}
