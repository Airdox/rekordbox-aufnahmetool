using System;
using System.IO;
using System.Media;
using System.Threading;
using DjStudio.Core.Audio;

namespace DjStudio.Tests
{
    public static class LoopbackMuteVerification
    {
        public static void RunTest()
        {
            Console.WriteLine("=== WASAPI Loopback Mute Behavior Verification ===");
            var endpoints = WasapiCaptureEngine.EnumerateEndpoints();
            AudioDeviceInfo defaultRender = null;
            foreach (var ep in endpoints)
            {
                if (ep.Flow == "Render" && ep.IsDefault)
                {
                    defaultRender = ep;
                    break;
                }
            }

            if (defaultRender == null)
            {
                Console.WriteLine("No default render endpoint found!");
                return;
            }

            Console.WriteLine($"Default Render Endpoint: {defaultRender.Name} ({defaultRender.Id})");

            var ringBuffer = new AudioRingBuffer(100);
            var engine = new WasapiCaptureEngine(ringBuffer);

            engine.Start(defaultRender.Id, false);
            Thread.Sleep(300);

            Console.WriteLine("Engine started. Generating 1000 Hz test tone via MemoryStream WAV...");
            // Generate a 1-second 1000Hz stereo 16-bit PCM WAV in memory
            byte[] wavBytes = CreateSineWaveWav(1000, 3.0f, 44100, 0.5f);

            // Step 1: Play while unmuted
            Console.WriteLine("\n[Phase 1] Playing test audio while UNMUTED...");
            using (var ms = new MemoryStream(wavBytes))
            using (var player = new SoundPlayer(ms))
            {
                player.Play();
                for (int i = 0; i < 15; i++)
                {
                    Thread.Sleep(100);
                    Console.WriteLine($"  Unmuted - Peak L: {engine.PeakLeftDbfs:F1} dBFS | TruePeak L: {engine.TruePeakLeftDbfs:F1} dBFS | Discontinuities: {engine.TotalDiscontinuities}");
                }
            }

            Thread.Sleep(500);

            // Step 2: Mute endpoint via WasapiCaptureEngine.MuteLoopbackOutput
            Console.WriteLine("\n[Phase 2] Muting endpoint via WasapiCaptureEngine.MuteLoopbackOutput...");
            IDisposable muteLease = null;
            try
            {
                muteLease = WasapiCaptureEngine.MuteLoopbackOutput(defaultRender);
                Console.WriteLine("  Endpoint is now MUTED via IAudioEndpointVolume.SetMute(true).");

                using (var ms = new MemoryStream(wavBytes))
                using (var player = new SoundPlayer(ms))
                {
                    player.Play();
                    for (int i = 0; i < 15; i++)
                    {
                        Thread.Sleep(100);
                        Console.WriteLine($"  MUTED   - Peak L: {engine.PeakLeftDbfs:F1} dBFS | TruePeak L: {engine.TruePeakLeftDbfs:F1} dBFS | Discontinuities: {engine.TotalDiscontinuities}");
                    }
                }
            }
            finally
            {
                if (muteLease != null)
                {
                    muteLease.Dispose();
                    Console.WriteLine("  Mute lease disposed (unmuted).");
                }
            }

            engine.Stop();
            Console.WriteLine("\nVerification complete.");
        }

        private static byte[] CreateSineWaveWav(int frequency, float durationSeconds, int sampleRate, float amplitude)
        {
            int numSamples = (int)(durationSeconds * sampleRate);
            int numChannels = 2;
            int bitsPerSample = 16;
            int byteRate = sampleRate * numChannels * (bitsPerSample / 8);
            short blockAlign = (short)(numChannels * (bitsPerSample / 8));
            int subChunk2Size = numSamples * blockAlign;
            int chunkSize = 36 + subChunk2Size;

            using (var ms = new MemoryStream())
            using (var writer = new BinaryWriter(ms))
            {
                // RIFF header
                writer.Write(new char[] { 'R', 'I', 'F', 'F' });
                writer.Write(chunkSize);
                writer.Write(new char[] { 'W', 'A', 'V', 'E' });

                // fmt chunk
                writer.Write(new char[] { 'f', 'm', 't', ' ' });
                writer.Write(16); // subchunk1 size
                writer.Write((short)1); // PCM
                writer.Write((short)numChannels);
                writer.Write(sampleRate);
                writer.Write(byteRate);
                writer.Write(blockAlign);
                writer.Write((short)bitsPerSample);

                // data chunk
                writer.Write(new char[] { 'd', 'a', 't', 'a' });
                writer.Write(subChunk2Size);

                double theta = 2.0 * Math.PI * frequency / sampleRate;
                for (int i = 0; i < numSamples; i++)
                {
                    short sampleVal = (short)(Math.Sin(theta * i) * amplitude * 32767);
                    writer.Write(sampleVal); // Left
                    writer.Write(sampleVal); // Right
                }

                writer.Flush();
                return ms.ToArray();
            }
        }
    }
}
