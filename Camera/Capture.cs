using System.Threading.Channels;
using FlashCap;
using SkiaSharp;

namespace Taiye.Camera;

public sealed class Capture : IAsyncDisposable
{
    private readonly Func<Action<byte[]>, CancellationToken, Task> _stream;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Lock _gate = new();
    private Task _running = Task.CompletedTask;
    private Task? _disposing;

    public Capture() : this(ct => new CaptureDevices().EnumerateDescriptorsAsync(ct)) { }

    internal Capture(Func<CancellationToken, IAsyncEnumerable<CaptureDeviceDescriptor>> devices)
        : this((emit, ct) => StreamAsync(devices(ct), emit, ct)) { }

    internal Capture(Func<Action<byte[]>, CancellationToken, Task> stream) => _stream = stream;

    public Task RunAsync(Action<byte[]> onJpeg, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(onJpeg);
        lock (_gate)
        {
            if (_disposing != null) return Task.FromException(new ObjectDisposedException(nameof(Capture)));
            if (!_running.IsCompleted) return Task.FromException(new InvalidOperationException("摄像头正在使用中。"));
            return _running = Task.Run(async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
                try
                {
                    linked.Token.ThrowIfCancellationRequested();
                    await _stream(onJpeg, linked.Token);
                }
                catch (OperationCanceledException) when (linked.IsCancellationRequested) { throw; }
                catch (Exception e)
                {
                    var message = e is CameraException ? e.Message : "无法读取摄像头，请检查权限、连接或是否被其他应用占用。";
                    throw new InvalidOperationException(message, e);
                }
            });
        }
    }

    private sealed class CameraException(string message) : Exception(message);

    private static async Task StreamAsync(IAsyncEnumerable<CaptureDeviceDescriptor> devices,
        Action<byte[]> emit, CancellationToken ct)
    {
        bool found = false;
        await foreach (var descriptor in devices.WithCancellation(ct))
        {
            found = true;
            var mode = descriptor.Characteristics
                .Where(m => m.PixelFormat != PixelFormats.Unknown)
                .OrderByDescending(m => m.Width >= 1280)
                .ThenByDescending(m => m.PixelFormat == PixelFormats.JPEG)
                .ThenBy(m => Math.Abs(m.Width - 1920))
                .ThenByDescending(m => m.FramesPerSecond)
                .FirstOrDefault();
            if (mode == null) continue;

            // Only queue the latest frame; never hold a driver buffer while the UI processes it.
            var frames = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(1)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true
            });
            await using var camera = await descriptor.OpenAsync(mode, scope =>
            {
                try { frames.Writer.TryWrite(scope.Buffer.CopyImage()); }
                catch (Exception e) { frames.Writer.TryComplete(e); }
                finally { scope.ReleaseNow(); }
            }, ct);
            await camera.StartAsync(ct);
            try
            {
                while (true)
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    deadline.CancelAfter(TimeSpan.FromSeconds(10));
                    var frame = await frames.Reader.ReadAsync(deadline.Token);
                    ct.ThrowIfCancellationRequested();
                    emit(ToJpeg(frame));
                }
            }
            finally { await camera.StopAsync(CancellationToken.None); }
        }
        throw new CameraException(found ? "摄像头没有可用的视频格式。" : "未检测到摄像头，请连接设备后重试或导入图片。");
    }

    internal static byte[] ToJpeg(byte[] frame)
    {
        if (frame is [0xff, 0xd8, ..]) return frame;
        using var bitmap = SKBitmap.Decode(frame) ?? throw new InvalidDataException();
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90) ?? throw new InvalidDataException();
        return data.ToArray();
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate) return new(_disposing ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        // The caller observes any stream failure via RunAsync.
        await _running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _lifetime.Dispose();
    }
}
