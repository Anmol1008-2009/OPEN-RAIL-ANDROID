// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// P/Invoke bridge to the native ARM64 Rust texture codec (libor_texdec.so).
// Automatically falls back to the managed C# implementation if the native library
// is unavailable or fails for any reason (zero crash risk).

using System;
using System.Runtime.InteropServices;

namespace Orts.Formats.Msts
{
    public static class NativeTexDec
    {
        const string LibName = "or_texdec";
        static bool _available =
#if ANDROID
            true;
#else
            false;
#endif
        static bool _probed;

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        static extern int or_texdec_version();

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        static extern int or_texdec_dxt_decode(byte[] src, nuint srcLen, byte[] dst, nuint dstLen, int width, int height, int aceFormat);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        static extern int or_texdec_box_downsample(byte[] prev, int prevW, int prevH, byte[] cur, int curW, int curH);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        static extern int or_texdec_encode_etc2_rgb(byte[] rgba, int width, int height, byte[] dst, nuint dstLen);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        static extern int or_texdec_encode_etc2_rgba(byte[] rgba, int width, int height, byte[] dst, nuint dstLen);

        public static bool IsAvailable
        {
            get
            {
                if (!_available) return false;
                if (!_probed)
                {
                    _probed = true;
                    try
                    {
                        _available = or_texdec_version() == 1;
                        Console.WriteLine($"NativeTexDec: Rust libor_texdec.so loaded={_available}");
                    }
                    catch
                    {
                        _available = false;
                        Console.WriteLine("NativeTexDec: libor_texdec.so unavailable, using C# fallback.");
                    }
                }
                return _available;
            }
        }

        public static bool TryDecodeDxt(byte[] src, byte[] dst, int width, int height, int aceFormat)
        {
            if (!IsAvailable || src == null || dst == null) return false;
            try
            {
                return or_texdec_dxt_decode(src, (nuint)src.Length, dst, (nuint)dst.Length, width, height, aceFormat) == 0;
            }
            catch
            {
                _available = false;
                return false;
            }
        }

        public static bool TryBoxDownsample(byte[] prev, int prevW, int prevH, byte[] cur, int curW, int curH)
        {
            if (!IsAvailable || prev == null || cur == null) return false;
            try
            {
                return or_texdec_box_downsample(prev, prevW, prevH, cur, curW, curH) == 0;
            }
            catch
            {
                _available = false;
                return false;
            }
        }

        public static bool TryEncodeEtc2Rgb(byte[] rgba, int width, int height, byte[] dst)
        {
            if (!IsAvailable || rgba == null || dst == null) return false;
            try
            {
                return or_texdec_encode_etc2_rgb(rgba, width, height, dst, (nuint)dst.Length) == 0;
            }
            catch
            {
                _available = false;
                return false;
            }
        }

        public static bool TryEncodeEtc2Rgba(byte[] rgba, int width, int height, byte[] dst)
        {
            if (!IsAvailable || rgba == null || dst == null) return false;
            try
            {
                return or_texdec_encode_etc2_rgba(rgba, width, height, dst, (nuint)dst.Length) == 0;
            }
            catch
            {
                _available = false;
                return false;
            }
        }
    }
}
