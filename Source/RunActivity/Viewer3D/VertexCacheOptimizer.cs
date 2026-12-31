// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// Fast FIFO post-transform vertex-cache index optimizer (Mali-G615 Valhall tuned,
// cache size 32) running on the background LoaderProcess thread.
// Reorders whole triangles only — exact winding order and vertex indices preserved
// (strictly zero visual change).

using System;

namespace Orts.Viewer3D
{
    public static class VertexCacheOptimizer
    {
        const int CacheSize = 32;

        /// <summary>
        /// Reorders triangle indices in-place to maximize post-transform vertex cache hits.
        /// Skips tiny or invalid lists safely.
        /// </summary>
        public static void OptimizeTriangleList(short[] indices)
        {
            if (indices == null || indices.Length < 12 || (indices.Length % 3) != 0)
                return;

            int triCount = indices.Length / 3;
            if (triCount > 65000)
                return;

            // Find vertex range safely.
            int minV = int.MaxValue;
            int maxV = int.MinValue;
            for (int i = 0; i < indices.Length; i++)
            {
                int v = indices[i];
                if (v < 0) return;
                if (v < minV) minV = v;
                if (v > maxV) maxV = v;
            }
            int vertCount = maxV - minV + 1;
            if (vertCount <= CacheSize || vertCount > 65536)
                return;

            // Build vertex -> triangle adjacency lists (CSR format, zero per-vertex List allocations).
            var counts = new int[vertCount];
            for (int i = 0; i < indices.Length; i++)
                counts[indices[i] - minV]++;

            var offsets = new int[vertCount + 1];
            for (int i = 0; i < vertCount; i++)
                offsets[i + 1] = offsets[i] + counts[i];

            var cursor = new int[vertCount];
            Array.Copy(offsets, cursor, vertCount);

            var adj = new int[indices.Length];
            for (int t = 0; t < triCount; t++)
            {
                int b = t * 3;
                adj[cursor[indices[b] - minV]++] = t;
                adj[cursor[indices[b + 1] - minV]++] = t;
                adj[cursor[indices[b + 2] - minV]++] = t;
            }

            var emitted = new bool[triCount];
            var outIdx = new short[indices.Length];
            int outPos = 0;

            var cache = new int[CacheSize];
            for (int i = 0; i < CacheSize; i++) cache[i] = -1;
            int cacheHead = 0;

            int nextScanTri = 0;

            // Emit triangles greedily choosing the unemitted adjacent triangle with the most cached vertices.
            while (outPos < indices.Length)
            {
                int bestTri = -1;
                int bestHits = -1;

                // Scan triangles adjacent to vertices currently in the FIFO cache.
                for (int ci = 0; ci < CacheSize; ci++)
                {
                    int cv = cache[ci];
                    if (cv < 0) continue;
                    int start = offsets[cv];
                    int end = offsets[cv + 1];
                    for (int ai = start; ai < end; ai++)
                    {
                        int t = adj[ai];
                        if (emitted[t]) continue;
                        int tb = t * 3;
                        int hits = 0;
                        int v0 = indices[tb] - minV;
                        int v1 = indices[tb + 1] - minV;
                        int v2 = indices[tb + 2] - minV;
                        for (int k = 0; k < CacheSize; k++)
                        {
                            int ck = cache[k];
                            if (ck == v0 || ck == v1 || ck == v2) hits++;
                        }
                        if (hits > bestHits)
                        {
                            bestHits = hits;
                            bestTri = t;
                            if (hits == 3) goto Emit;
                        }
                    }
                }

                // Fallback: next unemitted triangle in original order.
                while (nextScanTri < triCount && emitted[nextScanTri])
                    nextScanTri++;
                if (nextScanTri >= triCount)
                    break;
                bestTri = nextScanTri++;

            Emit:
                emitted[bestTri] = true;
                int eb = bestTri * 3;
                short s0 = indices[eb];
                short s1 = indices[eb + 1];
                short s2 = indices[eb + 2];
                outIdx[outPos++] = s0;
                outIdx[outPos++] = s1;
                outIdx[outPos++] = s2;

                // Push vertices into FIFO cache if not already present.
                PushCache(cache, ref cacheHead, s0 - minV);
                PushCache(cache, ref cacheHead, s1 - minV);
                PushCache(cache, ref cacheHead, s2 - minV);
            }

            if (outPos == indices.Length)
                Array.Copy(outIdx, indices, indices.Length);
        }

        static void PushCache(int[] cache, ref int head, int v)
        {
            for (int i = 0; i < CacheSize; i++)
            {
                if (cache[i] == v) return;
            }
            cache[head] = v;
            head = (head + 1) % CacheSize;
        }
    }
}
