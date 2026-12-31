// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// Fast cache-key hashing using ARM64 hardware CRC32C (Armv8.2-A on Dimensity 7300)
// with an identical software Castagnoli fallback on non-Arm64 platforms.

using System;
#if NET5_0_OR_GREATER
using System.Runtime.Intrinsics.Arm;
#endif

namespace ORTS.Common
{
    public static class FastHash
    {
        const uint Poly = 0x82F63B78u;

        static readonly uint[] Table = BuildTable();

        static uint[] BuildTable()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? (c >> 1) ^ Poly : (c >> 1);
                t[i] = c;
            }
            return t;
        }

        public static bool IsHardwareAccelerated
        {
            get
            {
#if NET5_0_OR_GREATER
                return Crc32.Arm64.IsSupported;
#else
                return false;
#endif
            }
        }

        public static uint Crc32C(ReadOnlySpan<byte> data, uint seed = 0xFFFFFFFFu)
        {
            uint crc = seed;
            int i = 0;
#if NET5_0_OR_GREATER
            if (Crc32.Arm64.IsSupported)
            {
                while (i + 8 <= data.Length)
                {
                    ulong chunk = BitConverter.ToUInt64(data.Slice(i, 8));
                    crc = Crc32.Arm64.ComputeCrc32C(crc, chunk);
                    i += 8;
                }
                while (i < data.Length)
                {
                    crc = Crc32.Arm64.ComputeCrc32C(crc, data[i]);
                    i++;
                }
                return ~crc;
            }
#endif
            while (i < data.Length)
            {
                crc = Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
                i++;
            }
            return ~crc;
        }

        /// <summary>
        /// Produces a compact 16-hex-char cache key combining forward & seeded CRC32C (64-bit).
        /// </summary>
        public static string CacheKey64Hex(ReadOnlySpan<byte> data)
        {
            uint lo = Crc32C(data, 0xFFFFFFFFu);
            uint hi = Crc32C(data, 0x12345678u);
            return $"{hi:X8}{lo:X8}";
        }
    }
}
