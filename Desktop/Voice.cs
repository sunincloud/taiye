using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Taiye.Desktop;

internal static class SpeechFormatter
{
    internal static string ToSpokenText(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        // Remove structured widget & code blocks before reading aloud.
        var s = Regex.Replace(markdown, @"```[\s\S]*?```", " ");
        s = Regex.Replace(s, @"\\frac\{([^{}]+)\}\{([^{}]+)\}", "$2 分之 $1");
        s = Regex.Replace(s, @"\\sqrt\{([^{}]+)\}", "根号 $1");
        s = s.Replace("^2", "的平方").Replace("^3", "的立方")
            .Replace(@"\lim", "极限").Replace(@"\int", "积分").Replace(@"\sum", "求和")
            .Replace(@"\to", "趋近于").Replace(@"\infty", "无穷大").Replace(@"\pi", "派")
            .Replace(@"\le", "小于等于").Replace(@"\ge", "大于等于").Replace(@"\ne", "不等于")
            .Replace(@"\times", "乘以").Replace(@"\cdot", "乘").Replace(@"\div", "除以")
            .Replace(@"\pm", "正负").Replace(@"\approx", "约等于")
            .Replace("$$", " ").Replace("$", " ")
            .Replace("**", "").Replace("###", "").Replace("##", "").Replace("#", "")
            .Replace("`", "").Replace("{", "").Replace("}", "").Replace("\\", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 2400 ? s[..2400] : s;
    }

    internal static List<string> SplitSentences(string spoken)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(spoken)) return list;
        var parts = Regex.Split(spoken, @"(?<=[。！？!?\.\n])\s*");
        var current = new StringBuilder();
        foreach (var raw in parts)
        {
            var seg = raw.Trim();
            if (seg.Length == 0) continue;
            if (current.Length > 0 && current.Length + seg.Length > 140)
            {
                list.Add(current.ToString());
                current.Clear();
            }
            if (current.Length > 0) current.Append(' ');
            current.Append(seg);
        }
        if (current.Length > 0) list.Add(current.ToString());
        return list;
    }
}

// Hybrid Text-to-Speech player: supports optional OpenAI /audio/speech WAV playback with zero-config local OS TTS fallback.
internal sealed class VoicePlayer : IDisposable
{
    private Process? activeProcess;
    private GCHandle? pinnedWav;
    private CancellationTokenSource? cts;
    public bool IsSpeaking { get; private set; }
    public event Action? StateChanged;

    public async Task SpeakAsync(string markdown, Func<string, CancellationToken, Task<byte[]>>? cloudTts = null)
    {
        Stop();
        var spoken = SpeechFormatter.ToSpokenText(markdown);
        if (spoken.Length == 0) return;

        var localCts = new CancellationTokenSource();
        cts = localCts;
        IsSpeaking = true;
        StateChanged?.Invoke();
        try
        {
            if (cloudTts != null)
            {
                var sentences = SpeechFormatter.SplitSentences(spoken);
                bool anyCloudPlayed = false;
                // Streaming sentence-by-sentence cloud TTS with next-sentence lookahead so audio begins immediately.
                Task<byte[]>? nextFetch = sentences.Count > 0 ? TryCloudFetchAsync(cloudTts, sentences[0], localCts.Token) : null;
                for (int i = 0; i < sentences.Count && !localCts.IsCancellationRequested; i++)
                {
                    var wav = nextFetch != null ? await nextFetch : [];
                    nextFetch = i + 1 < sentences.Count ? TryCloudFetchAsync(cloudTts, sentences[i + 1], localCts.Token) : null;
                    if (wav.Length > 44 && !localCts.IsCancellationRequested)
                    {
                        anyCloudPlayed = true;
                        await PlayWavAsync(wav, localCts.Token);
                    }
                    else if (!anyCloudPlayed)
                    {
                        // Cloud TTS unavailable on first sentence: fall back cleanly to local OS TTS.
                        break;
                    }
                }
                if (anyCloudPlayed) return;
            }
            await SpeakLocalAsync(spoken, localCts.Token);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (cts == localCts)
            {
                IsSpeaking = false;
                cts = null;
                localCts.Dispose();
                StateChanged?.Invoke();
            }
        }
    }

    private static async Task<byte[]> TryCloudFetchAsync(Func<string, CancellationToken, Task<byte[]>> cloudTts, string sentence, CancellationToken ct)
    {
        try { return await cloudTts(sentence, ct); }
        catch { return []; }
    }

    public void Stop()
    {
        var old = cts;
        cts = null;
        if (old != null)
        {
            try { old.Cancel(); } catch { }
            old.Dispose();
        }
        StopAudioHandles();
        if (IsSpeaking)
        {
            IsSpeaking = false;
            StateChanged?.Invoke();
        }
    }

    private void StopAudioHandles()
    {
        if (activeProcess is { } proc)
        {
            activeProcess = null;
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
            try { proc.Dispose(); } catch { }
        }
        if (OperatingSystem.IsWindows())
        {
            try { PlaySound(IntPtr.Zero, IntPtr.Zero, 0); } catch { }
        }
        if (pinnedWav is { IsAllocated: true } h)
        {
            pinnedWav = null;
            h.Free();
        }
    }

    private async Task SpeakLocalAsync(string text, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
            var script = "$t=[System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" + encoded + "'));" +
                         "Add-Type -AssemblyName System.Speech;" +
                         "$s=New-Object System.Speech.Synthesis.SpeechSynthesizer;" +
                         "$v=$s.GetInstalledVoices()|Where-Object{$_.VoiceInfo.Culture.Name -like 'zh*'}|Select-Object -First 1;" +
                         "if($v){$s.SelectVoice($v.VoiceInfo.Name)};" +
                         "$s.Rate=1;$s.Speak($t);";
            await RunProcessAsync("powershell.exe", ["-NoProfile", "-WindowStyle", "Hidden", "-Command", script], ct);
        }
        else
        {
            try { await RunProcessAsync("espeak-ng", ["-v", "zh", text], ct); }
            catch { await RunProcessAsync("spd-say", ["-w", text], ct); }
        }
    }

    private async Task PlayWavAsync(byte[] wav, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            await Task.Run(() =>
            {
                var handle = GCHandle.Alloc(wav, GCHandleType.Pinned);
                pinnedWav = handle;
                using var reg = ct.Register(() => { try { PlaySound(IntPtr.Zero, IntPtr.Zero, 0); } catch { } });
                PlaySound(handle.AddrOfPinnedObject(), IntPtr.Zero, SndMemory | SndSync | SndNoDefault);
            }, ct);
        }
        else
        {
            var tmp = Path.Combine(Path.GetTempPath(), $"taiye-tts-{Guid.NewGuid():N}.wav");
            try
            {
                await File.WriteAllBytesAsync(tmp, wav, ct);
                await RunProcessAsync("aplay", ["-q", tmp], ct);
            }
            finally { try { File.Delete(tmp); } catch { } }
        }
    }

    private async Task RunProcessAsync(string file, string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Cannot start speech process");
        activeProcess = proc;
        using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
        await proc.WaitForExitAsync(ct);
        if (activeProcess == proc) activeProcess = null;
        proc.Dispose();
    }

    public static async Task<string> RecognizeLocalWavAsync(byte[] wav, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return "";
        var tmp = Path.Combine(Path.GetTempPath(), $"taiye-stt-{Guid.NewGuid():N}.wav");
        try
        {
            await File.WriteAllBytesAsync(tmp, wav, ct);
            var script = "Add-Type -AssemblyName System.Speech;" +
                         "$r=New-Object System.Speech.Recognition.SpeechRecognitionEngine;" +
                         "$r.LoadGrammar((New-Object System.Speech.Recognition.DictationGrammar));" +
                         $"$r.SetInputToWaveFile('{tmp.Replace("'", "''")}');" +
                         "$out=''; while(($res=$r.Recognize()) -ne $null){ $out += $res.Text + ' ' };" +
                         "Write-Output $out.Trim();";
            var psi = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add(script);
            using var proc = Process.Start(psi);
            if (proc == null) return "";
            var text = await proc.StandardOutput.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            return text.Trim();
        }
        catch { return ""; }
        finally { try { File.Delete(tmp); } catch { } }
    }

    public void Dispose() => Stop();

    private const uint SndSync = 0x0000;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);
}

// Native Windows WinMM 16 kHz / 16-bit mono WAV microphone recorder (zero external native DLL dependencies).
internal sealed class VoiceRecorder : IDisposable
{
    private const int SampleRate = 16000;
    private const short Channels = 1;
    private const short BitsPerSample = 16;
    private const int BufferCount = 4;
    private const int BufferBytes = 3200; // 100ms chunks
    private const int WimData = 0x3C0;
    private const uint CallbackFunction = 0x00030000;

    private readonly object sync = new();
    private readonly MemoryStream pcm = new();
    private IntPtr handle;
    private WaveInProc? callback;
    private GCHandle[]? dataHandles;
    private GCHandle[]? headerHandles;
    private WaveHdr[]? headers;
    private volatile bool recording;
    private bool sawSpeech;
    private int silentFrames;
    private bool vadFired;

    public bool IsRecording => recording;
    public bool AutoStopOnSilence { get; set; } = true;
    public event Action? SilenceDetected;

    public void Start()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("当前系统暂不支持内置麦克风直录，请使用文字或拍照输入。");
        lock (sync)
        {
            if (recording) return;
            pcm.SetLength(0);
            sawSpeech = false;
            silentFrames = 0;
            vadFired = false;
            var format = new WaveFormatEx
            {
                wFormatTag = 1,
                nChannels = Channels,
                nSamplesPerSec = SampleRate,
                wBitsPerSample = BitsPerSample,
                nBlockAlign = (short)(Channels * BitsPerSample / 8),
                nAvgBytesPerSec = SampleRate * Channels * BitsPerSample / 8,
                cbSize = 0
            };
            callback = OnWaveIn;
            int res = waveInOpen(out handle, -1, ref format, callback, IntPtr.Zero, CallbackFunction);
            if (res != 0) throw new InvalidOperationException("未检测到可用的麦克风设备。");

            headers = new WaveHdr[BufferCount];
            dataHandles = new GCHandle[BufferCount];
            headerHandles = new GCHandle[BufferCount];
            int hdrSize = Marshal.SizeOf<WaveHdr>();
            for (int i = 0; i < BufferCount; i++)
            {
                var buf = new byte[BufferBytes];
                dataHandles[i] = GCHandle.Alloc(buf, GCHandleType.Pinned);
                headers[i] = new WaveHdr { lpData = dataHandles[i].AddrOfPinnedObject(), dwBufferLength = BufferBytes };
                headerHandles[i] = GCHandle.Alloc(headers[i], GCHandleType.Pinned);
                waveInPrepareHeader(handle, headerHandles[i].AddrOfPinnedObject(), hdrSize);
                waveInAddBuffer(handle, headerHandles[i].AddrOfPinnedObject(), hdrSize);
            }
            recording = true;
            if (waveInStart(handle) != 0)
            {
                StopAndGetWav();
                throw new InvalidOperationException("无法启动麦克风录音。");
            }
        }
    }

    private void OnWaveIn(IntPtr hwi, int uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2)
    {
        if (uMsg != WimData || !recording) return;
        try
        {
            var hdr = Marshal.PtrToStructure<WaveHdr>(dwParam1);
            if (hdr.dwBytesRecorded > 0 && hdr.lpData != IntPtr.Zero)
            {
                var tmp = new byte[hdr.dwBytesRecorded];
                Marshal.Copy(hdr.lpData, tmp, 0, tmp.Length);
                lock (sync)
                {
                    if (recording && pcm.Length < 10 * 1024 * 1024) pcm.Write(tmp, 0, tmp.Length);
                }
                if (AutoStopOnSilence && !vadFired && tmp.Length >= 2)
                {
                    // Simple RMS voice activity detection (100ms chunks): auto-stop after ~1.5s of silence following speech.
                    double sumSq = 0;
                    int samples = tmp.Length / 2;
                    for (int i = 0; i + 1 < tmp.Length; i += 2)
                    {
                        short s = (short)(tmp[i] | (tmp[i + 1] << 8));
                        sumSq += (double)s * s;
                    }
                    double rms = Math.Sqrt(sumSq / Math.Max(1, samples));
                    if (rms > 650) { sawSpeech = true; silentFrames = 0; }
                    else if (sawSpeech && ++silentFrames >= 15)
                    {
                        vadFired = true;
                        Task.Run(() => SilenceDetected?.Invoke());
                    }
                }
            }
            if (recording && handle != IntPtr.Zero)
                waveInAddBuffer(handle, dwParam1, Marshal.SizeOf<WaveHdr>());
        }
        catch { }
    }

    public byte[] StopAndGetWav()
    {
        byte[] raw;
        lock (sync)
        {
            recording = false;
            if (handle != IntPtr.Zero)
            {
                try { waveInStop(handle); } catch { }
                try { waveInReset(handle); } catch { }
                int hdrSize = Marshal.SizeOf<WaveHdr>();
                if (headerHandles != null)
                {
                    foreach (var hh in headerHandles)
                    {
                        if (!hh.IsAllocated) continue;
                        try { waveInUnprepareHeader(handle, hh.AddrOfPinnedObject(), hdrSize); } catch { }
                        hh.Free();
                    }
                }
                if (dataHandles != null)
                {
                    foreach (var dh in dataHandles)
                        if (dh.IsAllocated) dh.Free();
                }
                try { waveInClose(handle); } catch { }
                handle = IntPtr.Zero;
                headers = null;
                headerHandles = null;
                dataHandles = null;
            }
            raw = pcm.ToArray();
            pcm.SetLength(0);
        }
        return BuildWav(raw);
    }

    private static byte[] BuildWav(byte[] pcmData)
    {
        using var ms = new MemoryStream(44 + pcmData.Length);
        using var bw = new BinaryWriter(ms);
        bw.Write("RIFF"u8);
        bw.Write(36 + pcmData.Length);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1);
        bw.Write(Channels);
        bw.Write(SampleRate);
        bw.Write(SampleRate * Channels * BitsPerSample / 8);
        bw.Write((short)(Channels * BitsPerSample / 8));
        bw.Write(BitsPerSample);
        bw.Write("data"u8);
        bw.Write(pcmData.Length);
        bw.Write(pcmData);
        return ms.ToArray();
    }

    public void Dispose()
    {
        if (recording || handle != IntPtr.Zero) StopAndGetWav();
        pcm.Dispose();
    }

    private delegate void WaveInProc(IntPtr hwi, int uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public short wFormatTag, nChannels;
        public int nSamplesPerSec, nAvgBytesPerSec;
        public short nBlockAlign, wBitsPerSample, cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr
    {
        public IntPtr lpData;
        public int dwBufferLength, dwBytesRecorded;
        public IntPtr dwUser;
        public int dwFlags, dwLoops;
        public IntPtr lpNext, reserved;
    }

    [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr phwi, int uDeviceID, ref WaveFormatEx pwfx, WaveInProc dwCallback, IntPtr dwInstance, uint fdwOpen);
    [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr hwi, IntPtr pwh, int cbwh);
    [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr pwh, int cbwh);
    [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr hwi, IntPtr pwh, int cbwh);
    [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern int waveInStop(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr hwi);
}
