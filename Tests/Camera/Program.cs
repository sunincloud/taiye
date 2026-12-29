using Taiye.Camera;
using Taiye.Desktop;

static async Task<T> Throws<T>(Task task) where T : Exception
{
    try { await task.WaitAsync(TimeSpan.FromSeconds(5)); }
    catch (T e) { return e; }
    throw new Exception($"Expected {typeof(T).Name}");
}

await using (var empty = new Capture(_ => AsyncEnumerable.Empty<FlashCap.CaptureDeviceDescriptor>()))
{
    var ex = await Throws<InvalidOperationException>(empty.RunAsync(_ => {}, default));
    if (!ex.Message.Contains("未检测到摄像头")) throw ex;
    Console.WriteLine("PASS no device");
}

await using (var broken = new Capture(_ => throw new IOException()))
{
    var ex = await Throws<InvalidOperationException>(broken.RunAsync(_ => {}, default));
    if (!ex.Message.Contains("摄像头") || ex.InnerException is not IOException) throw ex;
    Console.WriteLine("PASS device error");
}

foreach (bool dispose in new[] { false, true })
{
    using var cancel = new CancellationTokenSource();
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    int released = 0;
    await using var camera = new Capture(async (emit, token) =>
    {
        try
        {
            emit([1]);
            emit([2]);
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        }
        finally { released++; }
    });
    var frames = new List<byte>();
    var running = camera.RunAsync(frame => frames.Add(frame.Single()), cancel.Token);
    await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
    if (dispose) await camera.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    else cancel.Cancel();
    await Throws<OperationCanceledException>(running);
    await camera.DisposeAsync();
    if (released != 1 || !frames.SequenceEqual(new byte[] { 1, 2 })) throw new Exception("Frame or release failure");
    await Throws<ObjectDisposedException>(camera.RunAsync(_ => {}, default));
    Console.WriteLine(dispose ? "PASS active disposal" : "PASS cancellation");
}

using var bitmap = new SkiaSharp.SKBitmap(2, 2);
bitmap.Erase(SkiaSharp.SKColors.White);
using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
var jpeg = Capture.ToJpeg(png.ToArray());
using var decoded = SkiaSharp.SKBitmap.Decode(jpeg);
if (jpeg is not [0xff, 0xd8, ..] || decoded?.Width != 2 || Capture.ToJpeg(jpeg) != jpeg)
    throw new Exception("JPEG conversion failed");
Console.WriteLine("PASS JPEG conversion and passthrough");

var intent = new CameraIntent();
intent.Collapsed = true;
intent.Collapsed = false;
if (intent.ShouldRun) throw new Exception("Disabled camera reopened");
intent.Enabled = true;
if (!intent.ShouldRun) throw new Exception("Failed to start");
intent.Collapsed = true;
if (intent.ShouldRun) throw new Exception("Camera not suspended");
intent.Collapsed = false;
if (intent.TryAcquire() == false) throw new Exception("Failed to resume");
intent.Collapsed = true;
intent.Collapsed = false;
if (intent.TryAcquire()) throw new Exception("Concurrent camera sessions");
intent.Release();
if (!intent.TryAcquire()) throw new Exception("Lost rapid resume");
intent.Enabled = false;
intent.Collapsed = true;
intent.Collapsed = false;
intent.Release();
if (intent.TryAcquire()) throw new Exception("Manual stop ignored");
Console.WriteLine("PASS camera collapse, rapid resume and manual stop");

if (!SubmitKeys.ShouldSubmit(false, null) || SubmitKeys.ShouldSubmit(true, null) ||
    SubmitKeys.ShouldSubmit(false, "nihao") || SubmitKeys.ShouldSubmit(false, "候选"))
    throw new Exception("Enter / Shift+Enter / preedit handling failed");
Console.WriteLine("PASS Enter, modified Enter and IME preedit");
