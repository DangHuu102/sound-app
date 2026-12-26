using System;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace soundapp
{
    /// <summary>
    /// Tổng hợp âm thử Stereo Trái → Phải êm dịu (440Hz L -> 554.37Hz R với đường bao cosine chống click)
    /// phát trực tiếp qua thiết bị WASAPI đang chọn để kiểm tra tai nghe/loa ngay trong Phòng âm thanh.
    /// </summary>
    public static class StereoTestService
    {
        private sealed class StereoChimeProvider : ISampleProvider
        {
            private const int SampleRate = 44100;
            private const int SegmentFrames = SampleRate / 2; // 0.5s mỗi bên
            private const int GapFrames = SampleRate / 8;     // 0.125s nghỉ giữa L và R
            private const int TotalFrames = SegmentFrames * 2 + GapFrames;

            private int _frame = 0;

            public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);

            public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

            public int Read(Span<float> buffer)
            {
                int framesRequested = buffer.Length / 2;
                int written = 0;

                for (int i = 0; i < framesRequested && _frame < TotalFrames; i++, _frame++)
                {
                    float l = 0f, r = 0f;
                    if (_frame < SegmentFrames)
                    {
                        float t = _frame / (float)SampleRate;
                        float env = MathF.Sin(MathF.PI * _frame / SegmentFrames);
                        l = 0.28f * env * (MathF.Sin(2f * MathF.PI * 440f * t) * 0.78f + MathF.Sin(2f * MathF.PI * 880f * t) * 0.22f);
                    }
                    else if (_frame >= SegmentFrames + GapFrames)
                    {
                        int rf = _frame - (SegmentFrames + GapFrames);
                        float t = rf / (float)SampleRate;
                        float env = MathF.Sin(MathF.PI * rf / SegmentFrames);
                        r = 0.28f * env * (MathF.Sin(2f * MathF.PI * 554.37f * t) * 0.78f + MathF.Sin(2f * MathF.PI * 1108.73f * t) * 0.22f);
                    }

                    buffer[i * 2] = l;
                    buffer[i * 2 + 1] = r;
                    written++;
                }

                return written * 2;
            }
        }

        public static async Task PlayLeftRightTestAsync(AudioDeviceService? audioService, CancellationToken ct = default)
        {
            await Task.Run(async () =>
            {
                IWavePlayer? player = null;
                MMDevice? dev = null;
                try
                {
                    var chime = new StereoChimeProvider();
                    dev = audioService?.ResolvePlaybackDevice();
                    if (dev != null)
                    {
                        var wasapi = new WasapiPlayerBuilder()
                            .WithDevice(dev)
                            .WithSharedMode()
                            .WithLatency(80)
                            .WithEventSync()
                            .Build();
                        wasapi.Init(chime);
                        player = wasapi;
                    }
                    else
                    {
                        var wo = new WaveOut();
                        wo.Init(chime);
                        player = wo;
                    }

                    player.Play();
                    await Task.Delay(1300, ct);
                    player.Stop();
                }
                catch { }
                finally
                {
                    try { player?.Dispose(); } catch { }
                    try { dev?.Dispose(); } catch { }
                }
            }, ct);
        }
    }
}
