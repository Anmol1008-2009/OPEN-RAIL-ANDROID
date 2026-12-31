// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// P/Invoke bridge to native ARM64 NEON libor_astc.so (ARM astc-encoder wrapper).
// Gracefully falls back to ETC2/C# if unavailable.

using System;
using System.Runtime.InteropServices;

namespace Orts.Formats.Msts
{
    public static class NativeAstc
    {
        const string LibName = "or_astc";
        static bool _available =
#if ANDROID
            true;
#else
            false;
#endif
        static bool _probed;

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        static extern int or_astc_version();

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        static extern int or_astc_encode_rgba(
            byte[] rgba,
            int width,
            int height,
            int blockX,
            int blockY,
            byte[] dst,
            nuint dstLen);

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
                        _available = or_astc_version() == 1;
                        Console.WriteLine($"NativeAstc: libor_astc.so loaded={_available}");
                    }
                    catch
                    {
                        _available = false;
                        Console.WriteLine("NativeAstc: libor_astc.so unavailable; falling back to ETC2.");
                    }
                }
                return _available;
            }
        }

        public static int GetEncodedSize(int width, int height, int blockSize)
        {
            int bx = (width + blockSize - 1) / blockSize;
            int by = (height + blockSize - 1) / blockSize;
            return bx * by * 16;
        }

        public static bool TryEncodeRgba(byte[] rgba, int width, int height, int blockSize, out byte[] astcBlocks)
        {
            astcBlocks = null;
            if (!IsAvailable || rgba == null || width <= 0 || height <= 0)
                return false;
            if (blockSize != 4 && blockSize != 6)
                return false;

            int outLen = GetEncodedSize(width, height, blockSize);
            var dst = new byte[outLen];
            try
            {
                int rc = or_astc_encode_rgba(rgba, width, height, blockSize, blockSize, dst, (nuint)dst.Length);
                if (rc == 0)
                {
                    astcBlocks = dst;
                    return true;
                }
                Console.WriteLine($"NativeAstc: encode failed rc={rc} ({width}x{height} {blockSize}x{blockSize})");
                return false;
            }
            catch (Exception ex)
            {
                _available = false;
                Console.WriteLine($"NativeAstc: disabled after exception: {ex.Message}");
                return false;
            }
        }
    }
}
