#if ANDROID
using System;
using System.Diagnostics;
using System.Text;

namespace Orts.Viewer3D
{
    /// <summary>
    /// Zero-allocation on-screen telemetry + crash-safe GL capability logging for Android Open Rails.
    /// All formatting reuses a pre-allocated StringBuilder; no strings are allocated per frame.
    /// </summary>
    public static class AndroidTelemetry
    {
        // Ring buffer for rolling 30-frame FPS / FrameTime average.
        private const int FrameHistory = 30;
        private static readonly float[] _fpsHistory = new float[FrameHistory];
        private static readonly float[] _frameTimeHistory = new float[FrameHistory];
        private static int _historyIndex;

        // 2-second worst spike (worst frame time seen in the last 2 seconds).
        private static float _worstFrameTime2s;
        private static long _worstExpiryTicks;

        // Per-pass CPU ticks (Stopwatch) accumulated per frame, then read out at 4 Hz.
        private static long _worldTicks;
        private static long _cabTicks;
        private static long _shadowTicks;
        private static long _hudTicks;
        private static long _updaterTicks;
        private static long _worldPrepTicks;

        // Draw metrics.
        private static int _drawCount;
        private static int _primitiveCount;

        // GL ES capability info, probed once at graphics init.
        private static string _glRenderer = "unknown";
        private static string _glVersion = "unknown";
        private static bool _hasAstc;
        private static bool _hasFbFetch;
        private static bool _hasPartialUpdate;

        // Rolling average FPS accessor (used by the pill for color-coding).
        public static float RollingAvgFps
        {
            get
            {
                float sum = 0f;
                int count = 0;
                for (var i = 0; i < FrameHistory; i++)
                {
                    var v = _fpsHistory[i];
                    if (v > 0f)
                    {
                        sum += v;
                        count++;
                    }
                }
                return count > 0 ? sum / count : 0f;
            }
        }

        public static float RollingAvgFrameTimeMs
        {
            get
            {
                float sum = 0f;
                int count = 0;
                for (var i = 0; i < FrameHistory; i++)
                {
                    var v = _frameTimeHistory[i];
                    if (v > 0f)
                    {
                        sum += v;
                        count++;
                    }
                }
                return count > 0 ? sum / count * 1000f : 0f;
            }
        }

        /// <summary>
        /// Record one rendered frame's cadence (nanoseconds) for FPS / FrameTime stats.
        /// </summary>
        public static void RecordFrame(long renderCadenceNs)
        {
            if (renderCadenceNs <= 0) return;

            var frameTimeS = renderCadenceNs / 1_000_000_000f;
            var fps = 1f / frameTimeS;

            _fpsHistory[_historyIndex] = fps;
            _frameTimeHistory[_historyIndex] = frameTimeS;
            _historyIndex = (_historyIndex + 1) % FrameHistory;

            // Track 2-second worst spike.
            var now = Stopwatch.GetTimestamp();
            if (now >= _worstExpiryTicks)
            {
                _worstFrameTime2s = frameTimeS;
                _worstExpiryTicks = now + (2L * Stopwatch.Frequency);
            }
            else if (frameTimeS > _worstFrameTime2s)
            {
                _worstFrameTime2s = frameTimeS;
            }
        }

        public static void SetDrawMetrics(int drawCount, int primitiveCount)
        {
            _drawCount = drawCount;
            _primitiveCount = primitiveCount;
        }

        public static void SetShadowsTicks(long ticks) => _shadowTicks = ticks;
        public static void SetWorldDrawTicks(long ticks) => _worldTicks = ticks;
        public static void SetCabDrawTicks(long ticks) => _cabTicks = ticks;
        public static void SetWorldPrepTicks(long ticks) => _worldPrepTicks = ticks;
        public static void SetHudPrepTicks(long ticks) => _hudTicks = ticks;
        public static void SetUpdaterTicks(long ticks) => _updaterTicks = ticks;

        public static void SetGlInfo(string renderer, string version, bool hasAstc, bool hasFbFetch, bool hasPartialUpdate)
        {
            _glRenderer = renderer ?? "unknown";
            _glVersion = version ?? "unknown";
            _hasAstc = hasAstc;
            _hasFbFetch = hasFbFetch;
            _hasPartialUpdate = hasPartialUpdate;
        }

        // Format a fixed-point value with one decimal into the StringBuilder, zero allocations.
        private static void AppendFixed1(StringBuilder sb, float v)
        {
            var scaled = (long)Math.Round(v * 10.0);
            var neg = scaled < 0;
            if (neg) scaled = -scaled;
            var whole = scaled / 10;
            var frac = scaled % 10;
            if (neg) sb.Append('-');
            sb.Append(whole);
            sb.Append('.');
            sb.Append(frac);
        }

        /// <summary>
        /// Format the telemetry overlay into a pre-allocated StringBuilder. Zero string allocations.
        /// </summary>
        public static void FormatOverlay(StringBuilder sb, bool expanded)
        {
            sb.Clear();

            sb.Append("FPS ");
            AppendFixed1(sb, RollingAvgFps);
            sb.Append(" FT ");
            AppendFixed1(sb, RollingAvgFrameTimeMs);
            sb.Append("/");
            AppendFixed1(sb, _worstFrameTime2s * 1000f);
            sb.Append("ms DC ");
            sb.Append(_drawCount);
            sb.Append(" PC ");
            sb.Append(_primitiveCount);

            if (!expanded) return;

            sb.Append(" | W ");
            AppendFixed1(sb, TicksToMs(_worldTicks));
            sb.Append(" C ");
            AppendFixed1(sb, TicksToMs(_cabTicks));
            sb.Append(" S ");
            AppendFixed1(sb, TicksToMs(_shadowTicks));
            sb.Append(" H ");
            AppendFixed1(sb, TicksToMs(_hudTicks));
            sb.Append(" U ");
            AppendFixed1(sb, TicksToMs(_updaterTicks));
            sb.Append(" WP ");
            AppendFixed1(sb, TicksToMs(_worldPrepTicks));

            sb.Append(" | GL ");
            sb.Append(_glRenderer);
            sb.Append(" ");
            sb.Append(_glVersion);
            sb.Append(" ASTC:");
            sb.Append(_hasAstc ? 1 : 0);
            sb.Append(" FB:");
            sb.Append(_hasFbFetch ? 1 : 0);
            sb.Append(" PU:");
            sb.Append(_hasPartialUpdate ? 1 : 0);

            var heapMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
            sb.Append(" HEAP ");
            AppendFixed1(sb, (float)heapMb);
            sb.Append(" GC ");
            sb.Append(GC.CollectionCount(0));
            sb.Append('/');
            sb.Append(GC.CollectionCount(1));
            sb.Append('/');
            sb.Append(GC.CollectionCount(2));
        }

        private static float TicksToMs(long ticks)
        {
            return Stopwatch.Frequency > 0 ? (ticks * 1000f / Stopwatch.Frequency) : 0f;
        }
    }
}
#endif
