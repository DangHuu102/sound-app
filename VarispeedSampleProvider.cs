using System;
using NAudio.Wave;

namespace soundapp
{
    /// <summary>
    /// Bộ biến đổi tốc độ & cao độ thời gian thực (Varispeed / Tape Tempo DSP) không phụ thuộc thư viện ngoài.
    /// - Khi Speed = 1.0x: truyền thẳng 100% nguyên bản (0% chi phí CPU).
    /// - Khi Speed != 1.0x (0.75x Slowed -> 1.50x Nightcore): nội suy tuyến tính mượt không rách tiếng.
    /// </summary>
    public sealed class VarispeedSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private readonly int _channels;
        private readonly object _lock = new();

        private float[] _srcBuf;
        private int _srcFramesAvailable = 0;
        private double _fracFramePos = 0.0;
        private bool _sourceEnded = false;
        private volatile float _speed = 1.0f;

        public WaveFormat WaveFormat => _source.WaveFormat;

        public float Speed
        {
            get => _speed;
            set => _speed = Math.Clamp(value, 0.5f, 2.0f);
        }

        public VarispeedSampleProvider(ISampleProvider source, float initialSpeed = 1.0f)
        {
            _source = source;
            _channels = Math.Max(1, source.WaveFormat.Channels);
            _speed = Math.Clamp(initialSpeed, 0.5f, 2.0f);
            _srcBuf = new float[8192 * _channels];
        }

        public void ResetBuffer()
        {
            lock (_lock)
            {
                _srcFramesAvailable = 0;
                _fracFramePos = 0.0;
                _sourceEnded = false;
            }
        }

        public int Read(float[] buffer, int offset, int count)
        {
            return Read(buffer.AsSpan(offset, count));
        }

        public int Read(Span<float> buffer)
        {
            float speed = _speed;

            // Passthrough bit-clean khi ở tốc độ chuẩn 1.0x
            if (MathF.Abs(speed - 1.0f) < 0.002f)
            {
                lock (_lock)
                {
                    if (_srcFramesAvailable > 0)
                    {
                        _srcFramesAvailable = 0;
                        _fracFramePos = 0.0;
                    }
                    return _source.Read(buffer);
                }
            }

            lock (_lock)
            {
                int outFramesRequested = buffer.Length / _channels;
                int outFramesWritten = 0;

                for (int f = 0; f < outFramesRequested; f++)
                {
                    int i0 = (int)_fracFramePos;

                    // Cần ít nhất i0 + 2 khung hình để nội suy tuyến tính không bị rách biên
                    if (i0 + 2 > _srcFramesAvailable && !_sourceEnded)
                    {
                        RefillBufferLocked(i0);
                        i0 = (int)_fracFramePos;
                    }

                    if (i0 >= _srcFramesAvailable)
                        break;

                    int i1 = Math.Min(i0 + 1, _srcFramesAvailable - 1);
                    float frac = (float)(_fracFramePos - i0);
                    int base0 = i0 * _channels;
                    int base1 = i1 * _channels;
                    int outBase = f * _channels;

                    for (int ch = 0; ch < _channels; ch++)
                    {
                        float s0 = _srcBuf[base0 + ch];
                        float s1 = _srcBuf[base1 + ch];
                        buffer[outBase + ch] = s0 + (s1 - s0) * frac;
                    }

                    _fracFramePos += speed;
                    outFramesWritten++;
                }

                return outFramesWritten * _channels;
            }
        }

        private void RefillBufferLocked(int consumedFrames)
        {
            int keepStart = Math.Clamp(consumedFrames, 0, _srcFramesAvailable);
            int remainingFrames = _srcFramesAvailable - keepStart;

            if (remainingFrames > 0 && keepStart > 0)
            {
                Array.Copy(_srcBuf, keepStart * _channels, _srcBuf, 0, remainingFrames * _channels);
            }

            _srcFramesAvailable = remainingFrames;
            _fracFramePos -= keepStart;
            if (_fracFramePos < 0) _fracFramePos = 0;

            int capacityFrames = _srcBuf.Length / _channels;
            int freeFrames = capacityFrames - _srcFramesAvailable;
            if (freeFrames < 256)
            {
                Array.Resize(ref _srcBuf, (capacityFrames + 4096) * _channels);
                capacityFrames = _srcBuf.Length / _channels;
                freeFrames = capacityFrames - _srcFramesAvailable;
            }

            int toReadSamples = Math.Min(freeFrames, 4096) * _channels;
            int readSamples = _source.Read(_srcBuf.AsSpan(_srcFramesAvailable * _channels, toReadSamples));
            if (readSamples <= 0)
            {
                _sourceEnded = true;
            }
            else
            {
                _srcFramesAvailable += readSamples / _channels;
            }
        }
    }
}
