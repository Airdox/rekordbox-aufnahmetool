# Test WASAPI Render + WASAPI Loopback under Mute on this exact machine
$root = Resolve-Path "$PSScriptRoot\..\..\.."
& (Join-Path $root "dist\DJ-Recording-Studio\app\Import-DjStudioCore.ps1")

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Threading;
using DjStudio.Core.Audio;

public static class WasapiMuteRendererTest
{
    private const uint CLSCTX_ALL = 23;
    private const uint AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        int GetDevice(string pwstrId, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
        int GetBufferSize(out uint pNumBufferFrames);
        int GetStreamLatency(out long phnsLatency);
        int GetCurrentPadding(out uint pNumPaddingFrames);
        int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        int GetMixFormat(out IntPtr ppDeviceFormat);
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        int Start();
        int Stop();
        int Reset();
        int SetEventHandle(IntPtr eventHandle);
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport, Guid("F294AC80-3186-4038-8C2A-DD99A75D0F00"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        int GetBuffer(uint numFramesRequested, out IntPtr ppData);
        int ReleaseBuffer(uint numFramesWritten, uint dwFlags);
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter, uint dwClsCtx, ref Guid riid, out IntPtr ppv);

    public static string Run()
    {
        var results = new System.Text.StringBuilder();
        var endpoints = WasapiCaptureEngine.EnumerateEndpoints();
        AudioDeviceInfo targetEp = null;
        foreach (var ep in endpoints)
        {
            if (ep.Flow == "Render" && ep.Name.IndexOf("Synaptics", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                targetEp = ep;
                break;
            }
        }
        if (targetEp == null)
        {
            foreach (var ep in endpoints)
            {
                if (ep.Flow == "Render" && ep.IsDefault) { targetEp = ep; break; }
            }
        }

        results.AppendLine($"Target Render Device: {targetEp.Name} ({targetEp.Id})");

        // Start capture engine
        var ringBuf = new AudioRingBuffer(50);
        var captureEngine = new WasapiCaptureEngine(ringBuf);
        captureEngine.Start(targetEp.Id, false);
        Thread.Sleep(200);

        // Start render tone thread
        bool renderActive = true;
        var renderThread = new Thread(() =>
        {
            try
            {
                var clsidEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
                var iidEnumerator = typeof(IMMDeviceEnumerator).GUID;
                CoCreateInstance(ref clsidEnumerator, IntPtr.Zero, CLSCTX_ALL, ref iidEnumerator, out IntPtr pEnum);
                var enumerator = (IMMDeviceEnumerator)Marshal.GetObjectForIUnknown(pEnum);
                Marshal.Release(pEnum);

                enumerator.GetDevice(targetEp.Id, out IMMDevice dev);
                var iidClient = typeof(IAudioClient).GUID;
                dev.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out object clientObj);
                var client = (IAudioClient)clientObj;

                client.GetMixFormat(out IntPtr pFormat);
                var evt = new AutoResetEvent(false);
                client.Initialize(0, AUDCLNT_STREAMFLAGS_EVENTCALLBACK, 1000000, 0, pFormat, IntPtr.Zero);
                client.SetEventHandle(evt.SafeWaitHandle.DangerousGetHandle());
                client.GetBufferSize(out uint bufferSize);

                var iidRender = typeof(IAudioRenderClient).GUID;
                client.GetService(ref iidRender, out object renderObj);
                var render = (IAudioRenderClient)renderObj;

                client.Start();

                double phase = 0;
                double freq = 440.0;
                double sampleRate = 48000.0;

                while (renderActive)
                {
                    evt.WaitOne(100);
                    client.GetCurrentPadding(out uint padding);
                    uint framesNeeded = bufferSize - padding;
                    if (framesNeeded > 0)
                    {
                        render.GetBuffer(framesNeeded, out IntPtr pData);
                        // Generate float 32-bit stereo sine wave
                        int countFloats = (int)framesNeeded * 2;
                        float[] samples = new float[countFloats];
                        for (int i = 0; i < framesNeeded; i++)
                        {
                            float val = (float)(Math.Sin(phase) * 0.4);
                            phase += 2.0 * Math.PI * freq / sampleRate;
                            samples[i * 2] = val;
                            samples[i * 2 + 1] = val;
                        }
                        Marshal.Copy(samples, 0, pData, countFloats);
                        render.ReleaseBuffer(framesNeeded, 0);
                    }
                }
                client.Stop();
            }
            catch (Exception ex)
            {
                results.AppendLine($"Render thread error: {ex.Message}");
            }
        });
        renderThread.Start();
        Thread.Sleep(400);

        // Phase 1: Unmuted readings
        results.AppendLine("\n--- Phase 1: Unmuted Loopback Capture ---");
        for (int i = 0; i < 5; i++)
        {
            Thread.Sleep(100);
            results.AppendLine($"Unmuted [i={i}] PeakL={captureEngine.PeakLeftDbfs:F1} dBFS | TruePeakL={captureEngine.TruePeakLeftDbfs:F1} dBFS | Packets={captureEngine.TotalPackets}");
        }

        // Phase 2: Muted readings
        results.AppendLine("\n--- Phase 2: Muting via MuteLoopbackOutput ---");
        using (var mute = WasapiCaptureEngine.MuteLoopbackOutput(targetEp))
        {
            for (int i = 0; i < 5; i++)
            {
                Thread.Sleep(100);
                results.AppendLine($"MUTED   [i={i}] PeakL={captureEngine.PeakLeftDbfs:F1} dBFS | TruePeakL={captureEngine.TruePeakLeftDbfs:F1} dBFS | Packets={captureEngine.TotalPackets}");
            }
        }

        // Phase 3: Unmuted again
        results.AppendLine("\n--- Phase 3: Restored (Unmuted) ---");
        for (int i = 0; i < 5; i++)
        {
            Thread.Sleep(100);
            results.AppendLine($"Restored [i={i}] PeakL={captureEngine.PeakLeftDbfs:F1} dBFS | TruePeakL={captureEngine.TruePeakLeftDbfs:F1} dBFS | Packets={captureEngine.TotalPackets}");
        }

        renderActive = false;
        renderThread.Join(1000);
        captureEngine.Stop();

        return results.ToString();
    }
}
"@ -ReferencedAssemblies @(
    (Join-Path $PSHOME "ref\System.Runtime.dll"),
    (Join-Path $PSHOME "ref\System.Runtime.InteropServices.dll"),
    (Join-Path $PSHOME "ref\System.Threading.dll"),
    (Join-Path $PSHOME "ref\System.Collections.dll"),
    ([DjStudio.Core.Audio.WasapiCaptureEngine].Assembly.Location)
)

$out = [WasapiMuteRendererTest]::Run()
Write-Host $out
