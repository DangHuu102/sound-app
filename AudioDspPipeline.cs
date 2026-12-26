using System;
using System.Collections.Generic;
using NAudio.Dsp;
using NAudio.Wave;

namespace soundapp
{
    public sealed class EqPreset
    {
        public string Key { get; init; } = "flat";
        public string Name { get; init; } = "Chuẩn (Flat)";
        public string Description { get; init; } = "Âm thanh trung thực nguyên bản";
        public float[] GainsDb { get; init; } = new float[10];
    }

    /// <summary>
    /// Chuỗi xử lý tín hiệu số (DSP) thời gian thực cho Sound Studio 3.0:
    /// 1) 10-band Biquad Peaking Equalizer (32Hz -> 16kHz)
    /// 2) Soft-Clip Peak Limiter bảo vệ méo tiếng khi tăng gain
    /// 3) Điều chỉnh âm lượng độc lập + hệ số làm mờ (Sleep Timer fade-out)
    /// 4) Bộ phân tích phổ FFT 1024 điểm (cửa sổ Hann) xuất 20 dải tần thực + đo mức đỉnh Stereo VU.
    /// </summary>
    public sealed class AudioDspPipeline : ISampleProvider
    {
        public static readonly float[] BandFrequencies =
        {
            32f, 64f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f
        };

        public static readonly string[] BandLabels =
        {
            "32", "64", "125", "250", "500", "1K", "2K", "4K", "8K", "16K"
        };

        public static readonly IReadOnlyList<EqPreset> Presets = new[]
        {
            new EqPreset { Key = "flat",       Name = "Chuẩn (Flat)",    Description = "Âm thanh trung thực nguyên bản",    GainsDb = new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 } },
            new EqPreset { Key = "studio",     Name = "Vocal Studio",    Description = "Giọng hát sáng rõ, tách lớp nhạc cụ", GainsDb = new float[] { -1, 0, 1, 2, 3, 3.5f, 3, 1.5f, 0.5f, 0 } },
            new EqPreset { Key = "bass",       Name = "Bass Sâu",        Description = "Tăng lực sub-bass & mid-bass chắc gọn", GainsDb = new float[] { 5.5f, 5, 3.5f, 1.5f, 0, -0.5f, 0, 1, 1.5f, 1 } },
            new EqPreset { Key = "edm",        Name = "EDM / Gaming",    Description = "Bùng nổ nhịp trống & dải cao sắc nét", GainsDb = new float[] { 4.5f, 4, 2, 0, -1, 0.5f, 2.5f, 3.5f, 4, 3 } },
            new EqPreset { Key = "acoustic",   Name = "Acoustic",        Description = "Ấm áp, tự nhiên cho guitar & piano", GainsDb = new float[] { 1, 1.5f, 2, 1.5f, 1, 1.5f, 2.5f, 3, 2, 1 } },
            new EqPreset { Key = "latenight",  Name = "Đêm Khuya",       Description = "Êm dịu dễ ngủ, giảm chói tai",       GainsDb = new float[] { 2.5f, 2, 1, 0.5f, 0, -0.5f, -1.5f, -2.5f, -3, -3.5f } },
            new EqPreset { Key = "pop",        Name = "Pop Sống Động",   Description = "Cân bằng sôi nổi cho Pop & K-Pop",   GainsDb = new float[] { 1.5f, 2.5f, 1.5f, 0, 1, 2, 2.5f, 2, 1.5f, 1 } },
            new EqPreset { Key = "clarity",    Name = "Sắc Nét (Hi-Fi)", Description = "Mở rộng không gian và chi tiết treble", GainsDb = new float[] { 0.5f, 1, 0.5f, -0.5f, 0, 1, 2.5f, 4, 4.5f, 4 } }
        };

        private const int FftLength = 1024;
        private const int FftLog2 = 10;
        private const int SpectrumBarCount = 20;

        private readonly ISampleProvider _source;
        private readonly int _channels;
        private readonly int _sampleRate;
        private readonly object _eqLock = new();
        private readonly object _fftLock = new();

        private readonly float[] _bandGains = new float[10];
        private readonly BiQuadFilter[,] _filters; // [channel, band]
        private bool _eqEnabled = true;

        private readonly float[] _fftRing = new float[FftLength];
        private int _fftWritePos = 0;
        private readonly float[] _hannWindow = new float[FftLength];
        private readonly Complex[] _fftBuffer = new Complex[FftLength];
        private readonly float[] _latestSpectrum = new float[SpectrumBarCount];
        private readonly int[] _binEdges = new int[SpectrumBarCount + 1];

        private volatile float _volume = 1.0f;
        private volatile float _fadeMultiplier = 1.0f;
        private volatile float _preAmpLinear = 1.0f;
        private float _smoothedGain = 1.0f;          // Làm mượt biên độ từng mẫu (~5ms) triệt tiêu hoàn toàn tiếng lộp bộp khi kéo Volume / Mute
        private volatile float _stereoWidth = 1.0f;  // 0.0 = Mono, 1.0 = Natural, 1.6 = Wide 3D Stage
        private volatile float _balance = 0.0f;      // -1.0 = Full Left, 0.0 = Center, +1.0 = Full Right
        private volatile float _reverbMix = 0.0f;    // 0.0 = Dry, up to 0.65 = Lush Concert / Slowed+Reverb Hall
        private volatile bool _crossfeedEnabled = false; // Bauer BS2B Headphone Crossfeed giảm mỏi tai
        private volatile bool _loudnessNormEnabled = false;
        private float _rmsSq = 0.04f;                // Khởi tạo tại mức chuẩn -14 dBFS (0.20^2)
        private volatile float _autoGain = 1.0f;
        private volatile float _peakLeft = 0f;
        private volatile float _peakRight = 0f;
        private volatile bool _limiterActive = false;

        // Bauer BS2B Headphone Crossfeed state (~700Hz 1-pole head-shadow lowpass + ~0.25ms micro-delay)
        private float[] _cfDelayL = Array.Empty<float>();
        private float[] _cfDelayR = Array.Empty<float>();
        private int _cfIdx = 0;
        private float _cfLpL = 0f;
        private float _cfLpR = 0f;
        private float _cfLpAlpha = 0.09f;

        // Stereo Schroeder / Freeverb Reverb Engine (4 damped combs + 2 allpass per channel)
        private readonly float[][] _combBufL = new float[4][];
        private readonly float[][] _combBufR = new float[4][];
        private readonly int[] _combIdxL = new int[4];
        private readonly int[] _combIdxR = new int[4];
        private readonly float[] _combFilterL = new float[4];
        private readonly float[] _combFilterR = new float[4];
        private readonly float[][] _allpassBufL = new float[2][];
        private readonly float[][] _allpassBufR = new float[2][];
        private readonly int[] _allpassIdxL = new int[2];
        private readonly int[] _allpassIdxR = new int[2];

        // 35ms Anti-Click Micro-Fade Ramp (chống tiếng lộp bộp DC khi bắt đầu phát / tiếp tục / tua)
        private int _antiClickTotalFrames;
        private volatile int _antiClickPosFrames;

        public WaveFormat WaveFormat => _source.WaveFormat;

        public float Volume
        {
            get => _volume;
            set => _volume = Math.Clamp(value, 0f, 1.5f);
        }

        public float FadeMultiplier
        {
            get => _fadeMultiplier;
            set => _fadeMultiplier = Math.Clamp(value, 0f, 1f);
        }

        public float PreAmpDb
        {
            get => 20f * MathF.Log10(MathF.Max(_preAmpLinear, 1e-4f));
            set => _preAmpLinear = MathF.Pow(10f, Math.Clamp(value, -6f, 6f) / 20f);
        }

        public float StereoWidth
        {
            get => _stereoWidth;
            set => _stereoWidth = Math.Clamp(value, 0f, 1.6f);
        }

        public float Balance
        {
            get => _balance;
            set => _balance = Math.Clamp(value, -1f, 1f);
        }

        public float ReverbMix
        {
            get => _reverbMix;
            set => _reverbMix = Math.Clamp(value, 0f, 0.65f);
        }

        public bool HeadphoneCrossfeedEnabled
        {
            get => _crossfeedEnabled;
            set => _crossfeedEnabled = value;
        }

        public bool EqEnabled
        {
            get => _eqEnabled;
            set => _eqEnabled = value;
        }

        public bool LoudnessNormalizationEnabled
        {
            get => _loudnessNormEnabled;
            set
            {
                _loudnessNormEnabled = value;
                if (!value) _autoGain = 1.0f;
            }
        }

        public float CurrentAutoGainDb => _loudnessNormEnabled
            ? 20f * MathF.Log10(MathF.Max(_autoGain, 1e-4f))
            : 0f;

        public bool LimiterEngaged => _limiterActive;

        public void TriggerAntiClickFadeIn()
        {
            _antiClickPosFrames = 0;
        }

        public AudioDspPipeline(
            ISampleProvider source,
            float[]? initialGainsDb = null,
            bool eqEnabled = true,
            float initialVolume = 1.0f,
            float preAmpDb = 0f,
            float stereoWidth = 1.0f,
            float balance = 0f,
            bool loudnessNormalization = false,
            float reverbMix = 0f,
            bool headphoneCrossfeed = false)
        {
            _source = source;
            _channels = Math.Max(1, source.WaveFormat.Channels);
            _sampleRate = Math.Max(8000, source.WaveFormat.SampleRate);
            _eqEnabled = eqEnabled;
            _volume = Math.Clamp(initialVolume, 0f, 1.5f);
            PreAmpDb = preAmpDb;
            _smoothedGain = _volume * _fadeMultiplier * _preAmpLinear;
            StereoWidth = stereoWidth;
            Balance = balance;
            ReverbMix = reverbMix;
            _crossfeedEnabled = headphoneCrossfeed;
            _loudnessNormEnabled = loudnessNormalization;
            _antiClickTotalFrames = Math.Max(128, (int)(_sampleRate * 0.035f)); // 35ms smooth ramp
            _antiClickPosFrames = 0;

            _filters = new BiQuadFilter[_channels, 10];
            if (initialGainsDb != null && initialGainsDb.Length == 10)
                Array.Copy(initialGainsDb, _bandGains, 10);

            InitCrossfeedBuffers();
            InitReverbBuffers();
            RebuildAllFilters();
            BuildHannWindowAndBins();
        }

        private void InitCrossfeedBuffers()
        {
            int delaySamples = Math.Clamp((int)MathF.Round(_sampleRate * 0.00026f), 4, 64); // ~0.26ms interaural delay
            _cfDelayL = new float[delaySamples];
            _cfDelayR = new float[delaySamples];
            // 1-pole low-pass cutoff ~700Hz mô phỏng hiệu ứng tán xạ vòng đầu người nghe (head shadow)
            float rc = 1f / (2f * MathF.PI * 700f);
            float dt = 1f / _sampleRate;
            _cfLpAlpha = dt / (rc + dt);
        }

        private void InitReverbBuffers()
        {
            float scale = _sampleRate / 44100f;
            int[] baseComb = { 1557, 1617, 1491, 1422 };
            int[] baseAp = { 225, 556 };
            int stereoSpread = Math.Max(11, (int)(23 * scale));

            for (int c = 0; c < 4; c++)
            {
                int lenL = Math.Max(64, (int)(baseComb[c] * scale));
                _combBufL[c] = new float[lenL];
                _combBufR[c] = new float[lenL + stereoSpread];
            }
            for (int a = 0; a < 2; a++)
            {
                int lenL = Math.Max(32, (int)(baseAp[a] * scale));
                _allpassBufL[a] = new float[lenL];
                _allpassBufR[a] = new float[lenL + stereoSpread];
            }
        }

        private void ProcessStereoReverb(ref float l, ref float r, float mix)
        {
            const float feedback = 0.78f;
            const float damp1 = 0.24f;
            const float damp2 = 1f - damp1;

            float inL = l * 0.22f;
            float inR = r * 0.22f;
            float outL = 0f;
            float outR = 0f;

            for (int c = 0; c < 4; c++)
            {
                var bufL = _combBufL[c];
                int idxL = _combIdxL[c];
                float delayedL = bufL[idxL];
                float filtL = delayedL * damp2 + _combFilterL[c] * damp1;
                if (MathF.Abs(filtL) < 1e-18f) filtL = 0f;
                _combFilterL[c] = filtL;
                bufL[idxL] = inL + filtL * feedback;
                _combIdxL[c] = (idxL + 1) % bufL.Length;
                outL += delayedL;

                var bufR = _combBufR[c];
                int idxR = _combIdxR[c];
                float delayedR = bufR[idxR];
                float filtR = delayedR * damp2 + _combFilterR[c] * damp1;
                if (MathF.Abs(filtR) < 1e-18f) filtR = 0f;
                _combFilterR[c] = filtR;
                bufR[idxR] = inR + filtR * feedback;
                _combIdxR[c] = (idxR + 1) % bufR.Length;
                outR += delayedR;
            }

            for (int a = 0; a < 2; a++)
            {
                var apL = _allpassBufL[a];
                int idxL = _allpassIdxL[a];
                float bufOutL = apL[idxL];
                apL[idxL] = outL + bufOutL * 0.5f;
                outL = bufOutL - outL;
                _allpassIdxL[a] = (idxL + 1) % apL.Length;

                var apR = _allpassBufR[a];
                int idxR = _allpassIdxR[a];
                float bufOutR = apR[idxR];
                apR[idxR] = outR + bufOutR * 0.5f;
                outR = bufOutR - outR;
                _allpassIdxR[a] = (idxR + 1) % apR.Length;
            }

            float dry = 1f - mix * 0.35f;
            float wet = mix * 1.15f;
            l = l * dry + outL * wet;
            r = r * dry + outR * wet;
        }

        private void BuildHannWindowAndBins()
        {
            for (int i = 0; i < FftLength; i++)
                _hannWindow[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (FftLength - 1)));

            // Chia 20 cột theo thang logarit từ ~45Hz đến ~15kHz
            int maxBin = FftLength / 2 - 1;
            float minFreq = 45f;
            float maxFreq = Math.Min(15500f, _sampleRate * 0.46f);
            float ratio = MathF.Pow(maxFreq / minFreq, 1f / SpectrumBarCount);

            for (int b = 0; b <= SpectrumBarCount; b++)
            {
                float freq = minFreq * MathF.Pow(ratio, b);
                int bin = (int)MathF.Round(freq * FftLength / _sampleRate);
                _binEdges[b] = Math.Clamp(bin, 1, maxBin);
                if (b > 0 && _binEdges[b] <= _binEdges[b - 1])
                    _binEdges[b] = Math.Min(maxBin, _binEdges[b - 1] + 1);
            }
        }

        public void SetBandGain(int bandIndex, float gainDb)
        {
            if (bandIndex < 0 || bandIndex >= 10) return;
            float clamped = Math.Clamp(gainDb, -12f, 12f);
            lock (_eqLock)
            {
                _bandGains[bandIndex] = clamped;
                float freq = Math.Min(BandFrequencies[bandIndex], _sampleRate * 0.45f);
                for (int ch = 0; ch < _channels; ch++)
                    _filters[ch, bandIndex] = BiQuadFilter.PeakingEQ(_sampleRate, freq, 1.15f, clamped);
            }
        }

        public void SetAllBandGains(float[] gainsDb)
        {
            if (gainsDb == null || gainsDb.Length != 10) return;
            lock (_eqLock)
            {
                for (int i = 0; i < 10; i++)
                    _bandGains[i] = Math.Clamp(gainsDb[i], -12f, 12f);
                RebuildAllFiltersLocked();
            }
        }

        private void RebuildAllFilters()
        {
            lock (_eqLock) RebuildAllFiltersLocked();
        }

        private void RebuildAllFiltersLocked()
        {
            for (int b = 0; b < 10; b++)
            {
                float freq = Math.Min(BandFrequencies[b], _sampleRate * 0.45f);
                float gain = _bandGains[b];
                for (int ch = 0; ch < _channels; ch++)
                    _filters[ch, b] = BiQuadFilter.PeakingEQ(_sampleRate, freq, 1.15f, gain);
            }
        }

        public int Read(float[] buffer, int offset, int count)
        {
            return Read(buffer.AsSpan(offset, count));
        }

        public int Read(Span<float> buffer)
        {
            int samplesRead = _source.Read(buffer);
            if (samplesRead <= 0)
            {
                _peakLeft = 0f;
                _peakRight = 0f;
                return samplesRead;
            }

            float targetGain = _volume * _fadeMultiplier * _preAmpLinear;
            float smoothedGain = _smoothedGain;
            const float gainSmoothCoeff = 0.0045f; // ~5ms exponential glide ở 44.1kHz -> không bao giờ tạo tiếng zipper noise!
            float width = _stereoWidth;
            float bal = _balance;
            float leftBalGain = bal > 0f ? 1f - bal : 1f;
            float rightBalGain = bal < 0f ? 1f + bal : 1f;
            bool needSpatial = _channels == 2 && (MathF.Abs(width - 1f) > 0.01f || MathF.Abs(bal) > 0.01f);

            bool applyEq = _eqEnabled;
            bool hasNonZeroEq = false;

            if (applyEq)
            {
                for (int b = 0; b < 10; b++)
                {
                    if (MathF.Abs(_bandGains[b]) > 0.05f)
                    {
                        hasNonZeroEq = true;
                        break;
                    }
                }
            }

            // 1. Áp dụng 10-Band Biquad EQ (nếu bật)
            if (applyEq && hasNonZeroEq)
            {
                lock (_eqLock)
                {
                    for (int n = 0; n < samplesRead; n++)
                    {
                        int ch = n % _channels;
                        float s = buffer[n];
                        for (int b = 0; b < 10; b++)
                        {
                            if (MathF.Abs(_bandGains[b]) > 0.05f)
                                s = _filters[ch, b].Transform(s);
                        }
                        buffer[n] = s;
                    }
                }
            }

            // 2. M/S Stereo Width + L/R Balance + RMS Loudness Leveler + Volume + 35ms Anti-Click Ramp + Soft-Clip Peak Limiter
            float maxL = 0f;
            float maxR = 0f;
            bool clipped = false;
            int rampPos = _antiClickPosFrames;
            int rampTotal = _antiClickTotalFrames;
            int frameStep = _channels;
            bool useNorm = _loudnessNormEnabled;
            bool useCrossfeed = _crossfeedEnabled && _channels == 2 && _cfDelayL.Length > 0;
            float revMix = _reverbMix;
            bool useReverb = revMix > 0.005f;
            float rmsSq = _rmsSq;
            float autoGain = useNorm ? _autoGain : 1f;
            const float TargetRms = 0.20f; // ~ -14 dBFS chuẩn streaming

            lock (_fftLock)
            {
                for (int i = 0; i + frameStep - 1 < samplesRead; i += frameStep)
                {
                    float ramp = rampPos < rampTotal ? (rampPos++ / (float)rampTotal) : 1f;
                    smoothedGain += (targetGain - smoothedGain) * gainSmoothCoeff;

                    if (_channels == 2)
                    {
                        float l = buffer[i];
                        float r = buffer[i + 1];

                        if (useNorm)
                        {
                            float energy = 0.5f * (l * l + r * r);
                            rmsSq = rmsSq * 0.9994f + energy * 0.0006f;
                            float rms = MathF.Sqrt(rmsSq);
                            if (rms > 0.004f) // Silence gate -48 dBFS tránh kéo ồn nền đoạn im lặng
                            {
                                float target = Math.Clamp(TargetRms / rms, 0.35f, 2.8f);
                                float coeff = target < autoGain ? 0.00085f : 0.00018f;
                                autoGain += (target - autoGain) * coeff;
                            }
                        }

                        if (useReverb)
                        {
                            ProcessStereoReverb(ref l, ref r, revMix);
                        }

                        if (useCrossfeed)
                        {
                            float dL = _cfDelayL[_cfIdx];
                            float dR = _cfDelayR[_cfIdx];
                            _cfDelayL[_cfIdx] = l;
                            _cfDelayR[_cfIdx] = r;
                            _cfIdx = (_cfIdx + 1) % _cfDelayL.Length;

                            _cfLpL += _cfLpAlpha * (dL - _cfLpL);
                            _cfLpR += _cfLpAlpha * (dR - _cfLpR);
                            if (MathF.Abs(_cfLpL) < 1e-18f) _cfLpL = 0f;
                            if (MathF.Abs(_cfLpR) < 1e-18f) _cfLpR = 0f;

                            const float feed = 0.24f;
                            l = l * 0.88f + _cfLpR * feed;
                            r = r * 0.88f + _cfLpL * feed;
                        }

                        if (needSpatial)
                        {
                            float mid = 0.5f * (l + r);
                            float side = 0.5f * (l - r) * width;
                            l = (mid + side) * leftBalGain;
                            r = (mid - side) * rightBalGain;
                        }

                        float totalGain = smoothedGain * autoGain * ramp;
                        l *= totalGain;
                        r *= totalGain;

                        if (MathF.Abs(l) > 0.92f) { l = 0.92f * MathF.Tanh(l / 0.92f); clipped = true; }
                        if (MathF.Abs(r) > 0.92f) { r = 0.92f * MathF.Tanh(r / 0.92f); clipped = true; }

                        buffer[i] = l;
                        buffer[i + 1] = r;

                        float absL = MathF.Abs(l);
                        float absR = MathF.Abs(r);
                        if (absL > maxL) maxL = absL;
                        if (absR > maxR) maxR = absR;

                        _fftRing[_fftWritePos] = 0.5f * (l + r);
                        _fftWritePos = (_fftWritePos + 1) & (FftLength - 1);
                    }
                    else
                    {
                        float energyAcc = 0f;
                        for (int ch = 0; ch < _channels; ch++)
                            energyAcc += buffer[i + ch] * buffer[i + ch];

                        if (useNorm)
                        {
                            float energy = energyAcc / _channels;
                            rmsSq = rmsSq * 0.9994f + energy * 0.0006f;
                            float rms = MathF.Sqrt(rmsSq);
                            if (rms > 0.004f)
                            {
                                float target = Math.Clamp(TargetRms / rms, 0.35f, 2.8f);
                                float coeff = target < autoGain ? 0.00085f : 0.00018f;
                                autoGain += (target - autoGain) * coeff;
                            }
                        }

                        float totalGain = smoothedGain * autoGain * ramp;
                        float monoAcc = 0f;
                        for (int ch = 0; ch < _channels; ch++)
                        {
                            float s = buffer[i + ch] * totalGain;
                            if (MathF.Abs(s) > 0.92f) { s = 0.92f * MathF.Tanh(s / 0.92f); clipped = true; }
                            buffer[i + ch] = s;
                            monoAcc += s;
                        }
                        float mono = monoAcc / _channels;
                        float absM = MathF.Abs(mono);
                        if (absM > maxL) maxL = absM;
                        if (absM > maxR) maxR = absM;

                        _fftRing[_fftWritePos] = mono;
                        _fftWritePos = (_fftWritePos + 1) & (FftLength - 1);
                    }
                }
            }

            _rmsSq = rmsSq;
            _autoGain = autoGain;
            _smoothedGain = smoothedGain;
            _antiClickPosFrames = rampPos;
            _limiterActive = clipped;
            _peakLeft = Math.Clamp(maxL, 0f, 1f);
            _peakRight = Math.Clamp(maxR, 0f, 1f);

            return samplesRead;
        }

        /// <summary>
        /// Tính nhanh phổ FFT 20 dải tần (0.0 -> 1.0) & mức VU hiện tại cho UI render mượt ở 30fps.
        /// </summary>
        public void CaptureSpectrumAndLevels(float[] targetBars, out float leftLevel, out float rightLevel)
        {
            leftLevel = _peakLeft;
            rightLevel = _peakRight;

            lock (_fftLock)
            {
                int readIdx = _fftWritePos;
                for (int i = 0; i < FftLength; i++)
                {
                    float sample = _fftRing[(readIdx + i) & (FftLength - 1)] * _hannWindow[i];
                    _fftBuffer[i].X = sample;
                    _fftBuffer[i].Y = 0f;
                }
            }

            FastFourierTransform.FFT(true, FftLog2, _fftBuffer);

            int bars = Math.Min(targetBars.Length, SpectrumBarCount);
            for (int b = 0; b < bars; b++)
            {
                int startBin = _binEdges[b];
                int endBin = Math.Max(startBin + 1, _binEdges[b + 1]);
                float sumMag = 0f;
                int count = 0;

                for (int k = startBin; k < endBin && k < FftLength / 2; k++)
                {
                    float re = _fftBuffer[k].X;
                    float im = _fftBuffer[k].Y;
                    sumMag += MathF.Sqrt(re * re + im * im);
                    count++;
                }

                float avgMag = count > 0 ? sumMag / count : 0f;
                // Quy đổi sang dB với đường cong thân thiện mắt nhìn & bù nhẹ dải cao
                float tilt = 1f + (b / (float)SpectrumBarCount) * 1.45f;
                float db = 20f * MathF.Log10(avgMag * tilt + 1e-6f);
                float normalized = Math.Clamp((db + 58f) / 48f, 0f, 1f);

                // Attack nhanh, decay mượt
                float prev = _latestSpectrum[b];
                float smoothed = normalized > prev
                    ? prev * 0.28f + normalized * 0.72f
                    : prev * 0.78f + normalized * 0.22f;

                _latestSpectrum[b] = smoothed;
                targetBars[b] = smoothed;
            }
        }
    }
}
