using Windows.Devices.Enumeration;
using Windows.Media.Audio;
using Windows.Media.Capture;
using Windows.Media.Render;

namespace NanoKvmUsb.App.Services;

/// <summary>
/// Plays the NanoKVM-USB UAC capture stream (HDMI audio) on the default
/// render device using a low-latency <see cref="AudioGraph"/>. This replaces
/// the browser behaviour where the audio track of getUserMedia is attached to
/// the video element.
/// </summary>
public sealed class AudioPlaybackService : IAsyncDisposable
{
    private AudioGraph? _graph;
    private AudioDeviceInputNode? _inputNode;
    private AudioDeviceOutputNode? _outputNode;
    private bool _muted;

    public bool IsRunning => _graph is not null;

    public bool IsMuted
    {
        get => _muted;
        set
        {
            _muted = value;
            if (_inputNode is not null)
            {
                _inputNode.OutgoingGain = value ? 0 : 1;
            }
        }
    }

    public async Task StartAsync(string audioCaptureDeviceId)
    {
        await StopAsync();

        var settings = new AudioGraphSettings(AudioRenderCategory.Media)
        {
            QuantumSizeSelectionMode = QuantumSizeSelectionMode.LowestLatency,
        };
        var graphResult = await AudioGraph.CreateAsync(settings);
        if (graphResult.Status != AudioGraphCreationStatus.Success)
        {
            throw new InvalidOperationException($"Failed to create the audio graph ({graphResult.Status}).");
        }

        var graph = graphResult.Graph;
        try
        {
            var outputResult = await graph.CreateDeviceOutputNodeAsync();
            if (outputResult.Status != AudioDeviceNodeCreationStatus.Success)
            {
                throw new InvalidOperationException($"Failed to open the audio output ({outputResult.Status}).");
            }

            var inputDevice = await DeviceInformation.CreateFromIdAsync(audioCaptureDeviceId);
            var inputResult = await graph.CreateDeviceInputNodeAsync(MediaCategory.Media, graph.EncodingProperties, inputDevice);
            if (inputResult.Status != AudioDeviceNodeCreationStatus.Success)
            {
                throw new InvalidOperationException($"Failed to open the audio capture device ({inputResult.Status}).");
            }

            _outputNode = outputResult.DeviceOutputNode;
            _inputNode = inputResult.DeviceInputNode;
            _inputNode.AddOutgoingConnection(_outputNode);
            _inputNode.OutgoingGain = _muted ? 0 : 1;
            _graph = graph;
            graph.Start();
        }
        catch
        {
            graph.Dispose();
            _graph = null;
            _inputNode = null;
            _outputNode = null;
            throw;
        }
    }

    public Task StopAsync()
    {
        if (_graph is not null)
        {
            _graph.Stop();
            _graph.Dispose();
            _graph = null;
            _inputNode = null;
            _outputNode = null;
        }

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
