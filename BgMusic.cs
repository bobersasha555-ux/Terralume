using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace TerraLume
{
    internal sealed class BgMusicTrack
    {
        public string Id;
        public string Title;
        public string Swatch;
        public int Mode;
    }

    internal static class BgMusicCatalog
    {
        public static readonly List<BgMusicTrack> All = BuildAll();

        private static List<BgMusicTrack> BuildAll()
        {
            return new List<BgMusicTrack>
            {
                new BgMusicTrack { Id = "aurora",        Title = "Аврора",          Swatch = "linear-gradient(135deg,#0ea5e9,#8b5cf6)", Mode = 0 },
                new BgMusicTrack { Id = "rain",          Title = "Ночной дождь",    Swatch = "linear-gradient(135deg,#1e3a5f,#60a5fa)", Mode = 1 },
                new BgMusicTrack { Id = "fireplace",     Title = "Камин",           Swatch = "linear-gradient(135deg,#7c2d12,#fb923c)", Mode = 2 },
                new BgMusicTrack { Id = "ocean",         Title = "Океан",           Swatch = "linear-gradient(135deg,#0c4a6e,#22d3ee)", Mode = 3 },
                new BgMusicTrack { Id = "lofi_piano",    Title = "Lo-Fi пианино",   Swatch = "linear-gradient(135deg,#3b0764,#c084fc)", Mode = 4 },
                new BgMusicTrack { Id = "forest",        Title = "Ночной лес",      Swatch = "linear-gradient(135deg,#052e16,#34d399)", Mode = 5 },
                new BgMusicTrack { Id = "snow_wind",     Title = "Зимний ветер",    Swatch = "linear-gradient(135deg,#1e293b,#bae6fd)", Mode = 6 },
                new BgMusicTrack { Id = "space",         Title = "Глубокий космос", Swatch = "linear-gradient(135deg,#09090b,#6366f1)", Mode = 7 },
                new BgMusicTrack { Id = "kalimba",       Title = "Калимба",         Swatch = "linear-gradient(135deg,#78350f,#fcd34d)", Mode = 8 },
                new BgMusicTrack { Id = "thunder",       Title = "Гроза вдали",     Swatch = "linear-gradient(135deg,#0f172a,#475569)", Mode = 9 },
                new BgMusicTrack { Id = "synthwave",     Title = "Синтвейв",        Swatch = "linear-gradient(135deg,#831843,#ec4899)", Mode = 10 },
                new BgMusicTrack { Id = "chimes",        Title = "Перезвон",        Swatch = "linear-gradient(135deg,#115e59,#5eead4)", Mode = 11 },
                new BgMusicTrack { Id = "cafe",          Title = "Уютное кафе",     Swatch = "linear-gradient(135deg,#451a03,#d97706)", Mode = 12 },
                new BgMusicTrack { Id = "zen_bowl",      Title = "Поющая чаша",     Swatch = "linear-gradient(135deg,#4c1d95,#a78bfa)", Mode = 13 },
                new BgMusicTrack { Id = "harp",          Title = "Арфа",            Swatch = "linear-gradient(135deg,#86198f,#f0abfc)", Mode = 14 },
                new BgMusicTrack { Id = "underwater",    Title = "Под водой",       Swatch = "linear-gradient(135deg,#083344,#06b6d4)", Mode = 15 },
                new BgMusicTrack { Id = "vinyl",         Title = "Тёплый винил",    Swatch = "linear-gradient(135deg,#27272a,#a1a1aa)", Mode = 16 },
                new BgMusicTrack { Id = "cyber_pulse",   Title = "Кибер-пульс",     Swatch = "linear-gradient(135deg,#064e3b,#10b981)", Mode = 17 },
                new BgMusicTrack { Id = "sakura",        Title = "Сакура",          Swatch = "linear-gradient(135deg,#831843,#fbcfe8)", Mode = 18 },
                new BgMusicTrack { Id = "autumn_breeze", Title = "Осенний вечер",   Swatch = "linear-gradient(135deg,#7f1d1d,#f59e0b)", Mode = 19 }
            };
        }

        public static bool IsValid(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            for (int i = 0; i < All.Count; i++)
                if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static BgMusicTrack Get(string id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < All.Count; i++)
                    if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase)) return All[i];
            }
            return All[0];
        }

        public static string RenderGridHtml(string currentId, bool enabled)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<div class=\"wp-grid\">");
            for (int i = 0; i < All.Count; i++)
            {
                BgMusicTrack tr = All[i];
                bool act = enabled && string.Equals(currentId, tr.Id, StringComparison.OrdinalIgnoreCase);
                sb.Append("<button type=\"button\" class=\"wp-btn").Append(act ? " active" : "")
                  .Append("\" onclick=\"setOpt('bg_music_track','").Append(tr.Id).Append("')\">")
                  .Append("<span class=\"wp-dot\" style=\"background:").Append(tr.Swatch).Append("\"></span>")
                  .Append("<span>").Append(tr.Title).Append("</span></button>");
            }
            sb.Append("</div>");
            return sb.ToString();
        }
    }

    // Реально-временный стерео синтезатор фоновой музыки через Windows winmm.dll (без внешних файлов и сети!)
    internal static class BgMusicEngine
    {
        private const int SampleRate = 44100;
        private const int Channels = 2;
        private const int BufferFrames = 2048;
        private const int BufferCount = 4;
        private const int WAVE_MAPPER = -1;
        private const int WAVE_FORMAT_PCM = 1;
        private const int WHDR_DONE = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")]
        private static extern int waveOutOpen(out IntPtr phwo, int uDeviceID, ref WAVEFORMATEX pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);
        [DllImport("winmm.dll")]
        private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")]
        private static extern int waveOutClose(IntPtr hwo);

        private static readonly object StateLock = new object();
        private static Thread _thread;
        private static volatile bool _running;
        private static volatile bool _playing;
        private static volatile int _mode;
        private static volatile float _targetVol = 0.40f;

        public static void Apply(bool enabled, string trackId, int volumePercent)
        {
            if (volumePercent < 0) volumePercent = 0;
            if (volumePercent > 100) volumePercent = 100;
            _targetVol = volumePercent / 100.0f;
            BgMusicTrack tr = BgMusicCatalog.Get(trackId);
            _mode = tr.Mode;
            _playing = enabled;
            if (enabled) EnsureThread();
        }

        public static void SetVolume(int volumePercent)
        {
            if (volumePercent < 0) volumePercent = 0;
            if (volumePercent > 100) volumePercent = 100;
            _targetVol = volumePercent / 100.0f;
        }

        public static void Stop()
        {
            _playing = false;
            _running = false;
            Thread t;
            lock (StateLock)
            {
                t = _thread;
                _thread = null;
            }
            if (t != null && t.IsAlive)
            {
                try { t.Join(500); } catch { }
            }
        }

        private static void EnsureThread()
        {
            lock (StateLock)
            {
                if (_running && _thread != null && _thread.IsAlive) return;
                _running = true;
                _thread = new Thread(AudioLoop);
                _thread.IsBackground = true;
                _thread.Priority = ThreadPriority.AboveNormal;
                _thread.Start();
            }
        }

        private static void AudioLoop()
        {
            WAVEFORMATEX fmt = new WAVEFORMATEX();
            fmt.wFormatTag = WAVE_FORMAT_PCM;
            fmt.nChannels = Channels;
            fmt.nSamplesPerSec = SampleRate;
            fmt.wBitsPerSample = 16;
            fmt.nBlockAlign = (ushort)(Channels * 2);
            fmt.nAvgBytesPerSec = (uint)(SampleRate * fmt.nBlockAlign);
            fmt.cbSize = 0;

            IntPtr hWave = IntPtr.Zero;
            int res = waveOutOpen(out hWave, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
            if (res != 0 || hWave == IntPtr.Zero)
            {
                lock (StateLock) { _running = false; _thread = null; }
                return;
            }

            int byteLen = BufferFrames * Channels * 2;
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            IntPtr[] hdrPtrs = new IntPtr[BufferCount];
            IntPtr[] dataPtrs = new IntPtr[BufferCount];
            short[] pcm = new short[BufferFrames * Channels];

            for (int i = 0; i < BufferCount; i++)
            {
                dataPtrs[i] = Marshal.AllocHGlobal(byteLen);
                hdrPtrs[i] = Marshal.AllocHGlobal(hdrSize);
                WAVEHDR h = new WAVEHDR();
                h.lpData = dataPtrs[i];
                h.dwBufferLength = (uint)byteLen;
                h.dwFlags = 0;
                Marshal.StructureToPtr(h, hdrPtrs[i], false);
                waveOutPrepareHeader(hWave, hdrPtrs[i], (uint)hdrSize);
            }

            SynthState st = new SynthState();
            int nextBuf = 0;
            bool[] inFlight = new bool[BufferCount];

            try
            {
                while (_running)
                {
                    if (!_playing && st.CurGain < 0.0008f)
                    {
                        Thread.Sleep(40);
                        continue;
                    }

                    // Если следующий буфер ещё играет — подождём немного
                    if (inFlight[nextBuf])
                    {
                        WAVEHDR wh = (WAVEHDR)Marshal.PtrToStructure(hdrPtrs[nextBuf], typeof(WAVEHDR));
                        if ((wh.dwFlags & WHDR_DONE) == 0)
                        {
                            Thread.Sleep(8);
                            continue;
                        }
                        inFlight[nextBuf] = false;
                    }

                    FillBuffer(pcm, st);
                    Marshal.Copy(pcm, 0, dataPtrs[nextBuf], pcm.Length);
                    WAVEHDR hdr = (WAVEHDR)Marshal.PtrToStructure(hdrPtrs[nextBuf], typeof(WAVEHDR));
                    hdr.dwFlags &= ~(uint)WHDR_DONE;
                    Marshal.StructureToPtr(hdr, hdrPtrs[nextBuf], false);
                    waveOutWrite(hWave, hdrPtrs[nextBuf], (uint)hdrSize);
                    inFlight[nextBuf] = true;
                    nextBuf = (nextBuf + 1) % BufferCount;
                }
            }
            catch { }
            finally
            {
                try { waveOutReset(hWave); } catch { }
                for (int i = 0; i < BufferCount; i++)
                {
                    try { waveOutUnprepareHeader(hWave, hdrPtrs[i], (uint)hdrSize); } catch { }
                    if (hdrPtrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(hdrPtrs[i]);
                    if (dataPtrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(dataPtrs[i]);
                }
                try { waveOutClose(hWave); } catch { }
                lock (StateLock) { _running = false; _thread = null; }
            }
        }

        private sealed class SynthState
        {
            public long Sample;
            public float CurGain;
            public int LastMode = -1;
            public uint Rng = 2463534242u;
            // Noise & filters
            public float PinkL, PinkR, BrownL, BrownR;
            public float LpL, LpR;
            // Simple stereo feedback delay line (warm space/reverb feel)
            public readonly float[] DelayL = new float[14999]; // ~340ms
            public readonly float[] DelayR = new float[20719]; // ~470ms
            public int DIdxL, DIdxR;
            // Note/chord voice pool
            public double PluckTimer;
            public int PluckStep;
            public readonly float[] VoiceFreq = new float[4];
            public readonly double[] VoicePhase = new double[4];
            public readonly float[] VoiceEnv = new float[4];
            public int VoiceNext;
            public float CrackEnv;
            public float ThunderEnv;
            public double ThunderTimer = 7.0;
            public double DropTimer = 0.6;
            public float DropFreq = 820f;
            public double DropPhase;
            public float DropEnv;
            public readonly double[] PadPhL = new double[5];
            public readonly double[] PadPhR = new double[5];

            public float NextNoise()
            {
                uint x = Rng;
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                Rng = x;
                return (float)(x & 0xFFFF) / 32768.0f - 1.0f;
            }
        }

        // Аккордовые прогрессии и пентатоники (Гц)
        private static readonly float[][] ChordsAurora = {
            new float[] { 130.81f, 196.00f, 246.94f, 293.66f, 329.63f },
            new float[] { 110.00f, 164.81f, 196.00f, 246.94f, 261.63f },
            new float[] { 174.61f, 220.00f, 261.63f, 329.63f, 392.00f },
            new float[] { 196.00f, 246.94f, 293.66f, 349.23f, 392.00f }
        };
        private static readonly float[][] ChordsMinor = {
            new float[] { 110.00f, 164.81f, 220.00f, 261.63f, 329.63f },
            new float[] { 146.83f, 174.61f, 220.00f, 261.63f, 329.63f },
            new float[] { 130.81f, 196.00f, 246.94f, 293.66f, 329.63f },
            new float[] { 123.47f, 164.81f, 196.00f, 246.94f, 293.66f }
        };
        private static readonly float[] PentaWarm = { 261.63f, 293.66f, 329.63f, 392.00f, 440.00f, 523.25f, 587.33f, 659.25f };
        private static readonly float[] PentaSakura = { 293.66f, 329.63f, 349.23f, 440.00f, 466.16f, 587.33f, 659.25f, 698.46f };
        private static readonly float[] PentaChimes = { 523.25f, 587.33f, 659.25f, 783.99f, 880.00f, 1046.50f };
        private static readonly float[] SynthBass = { 55.00f, 65.41f, 49.00f, 43.65f };

        private static void TriggerVoice(SynthState st, float freq, float amp)
        {
            int vi = st.VoiceNext;
            st.VoiceNext = (st.VoiceNext + 1) & 3;
            st.VoiceFreq[vi] = freq;
            st.VoiceEnv[vi] = amp;
        }

        private static void FillBuffer(short[] pcm, SynthState st)
        {
            const double twoPi = Math.PI * 2.0;
            const double invSr = 1.0 / SampleRate;
            int mode = _mode;
            if (mode != st.LastMode)
            {
                st.LastMode = mode;
                st.PluckTimer = 0.05;
                st.PluckStep = 0;
            }
            float target = _playing ? _targetVol : 0.0f;

            for (int i = 0; i < BufferFrames; i++)
            {
                double t = st.Sample * invSr;
                st.Sample++;
                st.CurGain += (target - st.CurGain) * 0.00045f;

                float nL = st.NextNoise();
                float nR = st.NextNoise();
                st.PinkL = 0.96f * st.PinkL + 0.04f * nL;
                st.PinkR = 0.96f * st.PinkR + 0.04f * nR;
                st.BrownL = (st.BrownL + 0.015f * nL) * 0.996f;
                st.BrownR = (st.BrownR + 0.015f * nR) * 0.996f;

                float outL = 0f, outR = 0f;
                float cutoff = 0.14f;
                float fb = 0.34f;

                if (mode == 0 || mode == 7 || mode == 15 || mode == 19)
                {
                    // Пады: Аврора (0), Космос (7), Под водой (15), Осенний вечер (19)
                    float[][] cs = (mode == 19 || mode == 7) ? ChordsMinor : ChordsAurora;
                    float segLen = mode == 7 ? 10.0f : (mode == 15 ? 8.0f : 6.0f);
                    float[] ch = cs[((int)(t / segLen)) % cs.Length];
                    float sl = 0f, sr = 0f;
                    for (int j = 0; j < 5; j++)
                    {
                        float f = mode == 7 ? ch[j] * 0.5f : (mode == 15 ? ch[j] * 0.72f : ch[j]);
                        double det = mode == 7 ? 0.0042 : 0.0024;
                        st.PadPhL[j] += twoPi * f * (1.0 - det) * invSr;
                        st.PadPhR[j] += twoPi * f * (1.0 + det) * invSr;
                        float w = 0.22f / (1f + 0.16f * j);
                        sl += (float)(Math.Sin(st.PadPhL[j]) + 0.12 * Math.Sin(st.PadPhL[j] * 2.0)) * w;
                        sr += (float)(Math.Sin(st.PadPhR[j]) + 0.12 * Math.Sin(st.PadPhR[j] * 2.0)) * w;
                    }
                    float breath = 0.75f + 0.25f * (float)Math.Sin(t * 0.28);
                    outL = sl * breath;
                    outR = sr * breath;
                    if (mode == 15) { outL += st.BrownL * 0.8f; outR += st.BrownR * 0.8f; cutoff = 0.055f; fb = 0.48f; }
                    else if (mode == 19) { outL += st.PinkL * 0.25f; outR += st.PinkR * 0.25f; cutoff = 0.10f; fb = 0.40f; }
                    else if (mode == 7) { cutoff = 0.08f; fb = 0.52f; }
                }
                else if (mode == 1 || mode == 9)
                {
                    // Ночной дождь (1) и Гроза вдали (9)
                    float rainMod = 0.88f + 0.12f * (float)Math.Sin(t * 0.21);
                    outL = st.PinkL * 1.15f * rainMod + nL * 0.032f;
                    outR = st.PinkR * 1.15f * rainMod + nR * 0.032f;
                    st.DropTimer -= invSr;
                    if (st.DropTimer <= 0)
                    {
                        st.DropTimer = 0.25 + (Math.Abs(nL) * 0.9);
                        st.DropFreq = 580f + Math.Abs(nR) * 820f;
                        st.DropEnv = 0.09f;
                    }
                    if (st.DropEnv > 0.0005f)
                    {
                        st.DropPhase += twoPi * st.DropFreq * invSr;
                        float d = (float)Math.Sin(st.DropPhase) * st.DropEnv;
                        outL += d * 0.7f; outR += d * 0.9f;
                        st.DropEnv *= 0.9965f;
                    }
                    if (mode == 9)
                    {
                        st.ThunderTimer -= invSr;
                        if (st.ThunderTimer <= 0) { st.ThunderTimer = 8.0 + Math.Abs(nL) * 9.0; st.ThunderEnv = 0.95f; }
                        if (st.ThunderEnv > 0.001f)
                        {
                            float rum = (st.BrownL + st.BrownR) * st.ThunderEnv * 1.9f;
                            outL += rum; outR += rum;
                            st.ThunderEnv *= 0.99993f;
                        }
                    }
                    cutoff = 0.16f; fb = 0.22f;
                }
                else if (mode == 2 || mode == 16)
                {
                    // Камин (2) и Тёплый винил (16)
                    float baseG = (mode == 2) ? 1.8f : 0.45f;
                    outL = st.BrownL * baseG;
                    outR = st.BrownR * baseG;
                    float prob = (mode == 2) ? 0.0008f : 0.0016f;
                    if (Math.Abs(nL) > (1.0f - prob)) st.CrackEnv = 0.35f + 0.35f * Math.Abs(nR);
                    if (st.CrackEnv > 0.001f)
                    {
                        float cr = nL * st.CrackEnv;
                        outL += cr * 0.8f; outR += cr * 1.0f;
                        st.CrackEnv *= 0.985f;
                    }
                    if (mode == 16)
                    {
                        float hum = (float)Math.Sin(twoPi * 60.0 * t) * 0.015f;
                        float ch = ChordsMinor[((int)(t / 7.0)) % ChordsMinor.Length][0];
                        outL += hum + (float)Math.Sin(twoPi * ch * t) * 0.08f;
                        outR += hum + (float)Math.Sin(twoPi * ch * 1.5 * t) * 0.07f;
                    }
                    cutoff = mode == 2 ? 0.13f : 0.20f; fb = 0.16f;
                }
                else if (mode == 3)
                {
                    // Океан: медленные стерео-волны
                    float wave = 0.18f + 0.82f * (float)Math.Pow(0.5 + 0.5 * Math.Sin(t * 0.58), 2.2);
                    float waveR = 0.18f + 0.82f * (float)Math.Pow(0.5 + 0.5 * Math.Sin(t * 0.58 + 0.45), 2.2);
                    outL = (st.PinkL * 1.45f + st.BrownL * 0.9f) * wave;
                    outR = (st.PinkR * 1.45f + st.BrownR * 0.9f) * waveR;
                    cutoff = 0.08f + 0.16f * wave; fb = 0.28f;
                }
                else if (mode == 4 || mode == 12)
                {
                    // Lo-Fi пианино (4) и Уютное кафе (12)
                    float[] ch = ChordsMinor[((int)(t / 4.2)) % ChordsMinor.Length];
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        st.PluckTimer = (mode == 4) ? 2.1 : 1.7;
                        float f = ch[(st.PluckStep++) % ch.Length] * ((st.PluckStep % 3 == 0) ? 2.0f : 1.0f);
                        TriggerVoice(st, f, 0.24f);
                    }
                    for (int j = 0; j < 4; j++)
                    {
                        st.PadPhL[j] += twoPi * ch[j] * invSr;
                        float pad = (float)Math.Sin(st.PadPhL[j]) * 0.075f;
                        outL += pad; outR += pad;
                    }
                    // Лёгкий шум винила / кафе
                    outL += st.PinkL * (mode == 12 ? 0.45f : 0.18f);
                    outR += st.PinkR * (mode == 12 ? 0.45f : 0.18f);
                    cutoff = mode == 12 ? 0.11f : 0.15f; fb = 0.36f;
                }
                else if (mode == 5)
                {
                    // Ночной лес: мягкий ветер + сверчки
                    float w = 0.55f + 0.45f * (float)Math.Sin(t * 0.32);
                    outL = st.PinkL * 0.65f * w;
                    outR = st.PinkR * 0.65f * w;
                    float chirpGate = ((t * 1.4) % 1.0 < 0.28) ? (float)Math.Sin(((t * 1.4) % 1.0) / 0.28 * Math.PI) : 0f;
                    float crPulse = 0.5f + 0.5f * (float)Math.Sin(t * 42.0);
                    float cr = (float)Math.Sin(twoPi * 4120.0 * t) * chirpGate * crPulse * 0.028f;
                    outL += cr * 0.85f; outR += cr * 0.4f;
                    cutoff = 0.24f; fb = 0.25f;
                }
                else if (mode == 6)
                {
                    // Зимний ветер
                    float gust = 0.35f + 0.65f * (float)Math.Pow(0.5 + 0.5 * Math.Sin(t * 0.38), 1.6);
                    float howl = (float)Math.Sin(twoPi * (220.0 + 95.0 * Math.Sin(t * 0.31)) * t) * 0.025f * gust;
                    outL = st.PinkL * 1.35f * gust + howl;
                    outR = st.PinkR * 1.35f * gust + howl * 0.85f;
                    cutoff = 0.06f + 0.14f * gust; fb = 0.42f;
                }
                else if (mode == 8 || mode == 11 || mode == 14 || mode == 18)
                {
                    // Мелодичные щипковые/перезвоны: Калимба (8), Перезвон (11), Арфа (14), Сакура (18)
                    float[] scale = mode == 18 ? PentaSakura : (mode == 11 ? PentaChimes : PentaWarm);
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        st.PluckTimer = mode == 11 ? (0.9 + Math.Abs(nL) * 1.4) : (mode == 14 ? 0.38 : 0.62);
                        int ni = Math.Abs((int)(st.Sample * 7 + (int)(nR * 100))) % scale.Length;
                        TriggerVoice(st, scale[ni], mode == 11 ? 0.14f : 0.22f);
                    }
                    // Нежная подложка
                    float[] ch = mode == 18 ? ChordsMinor[0] : ChordsAurora[((int)(t / 7.0)) % 4];
                    st.PadPhL[0] += twoPi * ch[0] * invSr;
                    st.PadPhR[0] += twoPi * ch[2] * invSr;
                    outL = (float)Math.Sin(st.PadPhL[0]) * 0.07f;
                    outR = (float)Math.Sin(st.PadPhR[0]) * 0.06f;
                    cutoff = 0.22f; fb = 0.46f;
                }
                else if (mode == 10 || mode == 17)
                {
                    // Синтвейв (10) и Кибер-пульс (17)
                    float bar = (float)((t * (mode == 10 ? 1.85 : 2.0)) % 1.0);
                    float pulse = (float)Math.Exp(-bar * 4.5);
                    float bf = SynthBass[((int)(t / 3.0)) % SynthBass.Length];
                    st.PadPhL[0] += twoPi * bf * invSr;
                    st.PadPhR[0] += twoPi * bf * 2.0 * invSr;
                    float bass = (float)(Math.Sin(st.PadPhL[0]) + 0.35 * Math.Sin(st.PadPhR[0])) * (0.24f + 0.16f * pulse);
                    outL = bass; outR = bass;
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        st.PluckTimer = mode == 10 ? 0.27 : 0.36;
                        float af = PentaWarm[(st.PluckStep++) % PentaWarm.Length] * (mode == 17 ? 0.5f : 1.0f);
                        TriggerVoice(st, af, 0.12f);
                    }
                    cutoff = mode == 10 ? 0.18f : 0.12f; fb = 0.38f;
                }
                else if (mode == 13)
                {
                    // Поющая чаша 432 Гц
                    float f0 = 144.0f;
                    float swell = 0.65f + 0.35f * (float)Math.Sin(t * 0.42);
                    st.PadPhL[0] += twoPi * f0 * invSr;
                    st.PadPhL[1] += twoPi * (f0 * 2.71) * invSr;
                    st.PadPhL[2] += twoPi * (f0 * 4.02) * invSr;
                    float s = (float)(Math.Sin(st.PadPhL[0]) * 0.42 + Math.Sin(st.PadPhL[1]) * 0.14 + Math.Sin(st.PadPhL[2]) * 0.06) * swell;
                    outL = s * 0.92f;
                    outR = s * 1.00f;
                    cutoff = 0.18f; fb = 0.48f;
                }

                // Голоса щипковых/пианино/колокольчиков
                float vMix = 0f;
                for (int v = 0; v < 4; v++)
                {
                    if (st.VoiceEnv[v] > 0.0005f)
                    {
                        st.VoicePhase[v] += twoPi * st.VoiceFreq[v] * invSr;
                        vMix += (float)(Math.Sin(st.VoicePhase[v]) + 0.18 * Math.Sin(st.VoicePhase[v] * 2.0) * st.VoiceEnv[v]) * st.VoiceEnv[v];
                        st.VoiceEnv[v] *= (mode == 11 || mode == 18) ? 0.99990f : 0.99978f;
                    }
                }
                outL += vMix * 0.92f;
                outR += vMix * 1.00f;

                // Стерео-эхо (мягкий объём комнаты)
                float dL = st.DelayL[st.DIdxL];
                float dR = st.DelayR[st.DIdxR];
                st.DelayL[st.DIdxL] = outL + dR * fb;
                st.DelayR[st.DIdxR] = outR + dL * fb;
                st.DIdxL++; if (st.DIdxL >= st.DelayL.Length) st.DIdxL = 0;
                st.DIdxR++; if (st.DIdxR >= st.DelayR.Length) st.DIdxR = 0;
                outL = outL * 0.72f + dL * 0.34f;
                outR = outR * 0.72f + dR * 0.34f;

                // Тёплый lowpass + мягкий tanh-лимитер
                st.LpL += (outL - st.LpL) * cutoff;
                st.LpR += (outR - st.LpR) * cutoff;
                float finL = (float)Math.Tanh(st.LpL * st.CurGain * 1.45f) * 0.92f;
                float finR = (float)Math.Tanh(st.LpR * st.CurGain * 1.45f) * 0.92f;
                pcm[i * 2] = (short)(finL * 32767.0f);
                pcm[i * 2 + 1] = (short)(finR * 32767.0f);
            }
        }
    }
}
