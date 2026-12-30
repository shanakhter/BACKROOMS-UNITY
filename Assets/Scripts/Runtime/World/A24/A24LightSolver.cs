using System;
using UnityEngine;

namespace Backrooms.Runtime.World.A24
{
    /// <summary>
    /// Ultra-fast, zero-seam continuous CPU 2-bounce radiosity lightmap solver (T-109):
    /// - Produces a single 256x256 (0.5m texel) linear RGBA32 texture covering the entire 128x128m world!
    /// - Traces exact integer DDA visibility across solid walls + interior baffles + angled walls.
    /// - Propagates 2-bounce warm yellow-wallpaper diffuse radiosity strictly through open air (zero leaks!).
    /// - Applies solid-masked bilateral smoothing + 1-texel border dilation for silky-smooth cinema shadows
    ///   with ZERO doorway seams, ZERO LIGHTMAP_ON stripping risk, and TRUE #000000 pitch-black dead zones.
    /// </summary>
    public sealed class A24LightSolver
    {
        public const int TexSize = 256; // 0.5m/texel over 128m x 128m
        public const float TexelWorldSize = A24WorldPlan.WorldSize / TexSize;

        private readonly bool[] _blocked = new bool[TexSize * TexSize];
        private readonly bool[] _structSolid = new bool[TexSize * TexSize];
        private readonly float[] _r = new float[TexSize * TexSize];
        private readonly float[] _g = new float[TexSize * TexSize];
        private readonly float[] _b = new float[TexSize * TexSize];
        private readonly float[] _tmpR = new float[TexSize * TexSize];
        private readonly float[] _tmpG = new float[TexSize * TexSize];
        private readonly float[] _tmpB = new float[TexSize * TexSize];
        private readonly Color32[] _pixels = new Color32[TexSize * TexSize];

        public struct SolveStats
        {
            public float avgOpenLuminance;
            public float maxLuminance;
            public int nearBlackOpenTexels;
            public int totalOpenTexels;
            public bool hasNaN;
        }

        public SolveStats SolveIntoArray(A24WorldPlan plan, out Color32[] outPixels)
        {
            Array.Clear(_blocked, 0, _blocked.Length);
            Array.Clear(_structSolid, 0, _structSolid.Length);
            Array.Clear(_r, 0, _r.Length);
            Array.Clear(_g, 0, _g.Length);
            Array.Clear(_b, 0, _b.Length);

            // 1) Rasterize structural solid cells (1 cell = 4x4 texels at 0.5m/texel)
            for (int gz = 0; gz < A24WorldPlan.GridSize; gz++)
            {
                for (int gx = 0; gx < A24WorldPlan.GridSize; gx++)
                {
                    if (plan.cellOpen[A24WorldPlan.Idx(gx, gz)]) continue;
                    int tx0 = gx * 4, tz0 = gz * 4;
                    for (int dz = 0; dz < 4; dz++)
                        for (int dx = 0; dx < 4; dx++)
                        {
                            int ti = (tz0 + dz) * TexSize + (tx0 + dx);
                            _blocked[ti] = true;
                            _structSolid[ti] = true;
                        }
                }
            }

            // 2) Rasterize interior baffles, angled glitch walls, and pillars for realistic crisp shadows!
            for (int i = 0; i < plan.interiorBaffles.Count; i++)
                RasterizeOrientedBox(plan.interiorBaffles[i].center, plan.interiorBaffles[i].length, plan.interiorBaffles[i].thickness, plan.interiorBaffles[i].yawDeg);
            for (int i = 0; i < plan.pillars.Count; i++)
                RasterizeOrientedBox(plan.pillars[i].center, plan.pillars[i].sizeX, plan.pillars[i].sizeZ, plan.pillars[i].yawDeg);

            // 3) Direct raymarched illumination from every active 1.20x1.20m ceiling panel
            for (int i = 0; i < plan.lights.Count; i++)
            {
                A24LightSpec lt = plan.lights[i];
                if (!lt.isLit) continue;
                // Exit lone light is handled separately by dynamic GPU uniform so Wave 5 can isolate it seamlessly!
                if (lt.isExitLoneLight) continue;

                float lx = lt.position.x;
                float lz = lt.position.z;
                WorldToTex(lx, lz, out int ltx, out int ltz);
                int radTex = Mathf.CeilToInt(lt.range / TexelWorldSize);
                int x0 = Mathf.Max(0, ltx - radTex);
                int x1 = Mathf.Min(TexSize - 1, ltx + radTex);
                int z0 = Mathf.Max(0, ltz - radTex);
                int z1 = Mathf.Min(TexSize - 1, ltz + radTex);
                float rangeSq = lt.range * lt.range;

                for (int tz = z0; tz <= z1; tz++)
                {
                    float wz = TexToWorld(tz);
                    float dz = wz - lz;
                    for (int tx = x0; tx <= x1; tx++)
                    {
                        int ti = tz * TexSize + tx;
                        if (_structSolid[ti]) continue;

                        float wx = TexToWorld(tx);
                        float dx = wx - lx;
                        float dSq = dx * dx + dz * dz;
                        if (dSq > rangeSq) continue;

                        float dist = Mathf.Sqrt(dSq);
                        if (!HasLineOfSight(ltx, ltz, tx, tz)) continue;

                        // Smooth inverse-square fluorescent drop-off matching Liminality's real mood
                        float edge = Mathf.Clamp01(1.0f - dist / lt.range);
                        float atten = (edge * edge) * (1.28f / (1.0f + dSq * 0.088f));
                        float power = lt.intensity * atten;
                        _r[ti] += lt.color.r * power;
                        _g[ti] += lt.color.g * power;
                        _b[ti] += lt.color.b * power;
                    }
                }
            }

            // 4) Two passes of warm yellow-wallpaper diffuse radiosity bounce (strictly open-to-open!)
            const float bounceR = 0.78f;
            const float bounceG = 0.69f;
            const float bounceB = 0.36f;
            for (int b = 0; b < 2; b++)
            {
                Array.Copy(_r, _tmpR, _r.Length);
                Array.Copy(_g, _tmpG, _g.Length);
                Array.Copy(_b, _tmpB, _b.Length);

                float strength = (b == 0) ? 0.56f : 0.36f;
                for (int tz = 1; tz < TexSize - 1; tz++)
                {
                    int row = tz * TexSize;
                    for (int tx = 1; tx < TexSize - 1; tx++)
                    {
                        int ti = row + tx;
                        if (_structSolid[ti]) continue;

                        float sr = 0f, sg = 0f, sb = 0f, wSum = 0f;
                        AccumulateOpen(ti - 1, 1.0f, ref sr, ref sg, ref sb, ref wSum);
                        AccumulateOpen(ti + 1, 1.0f, ref sr, ref sg, ref sb, ref wSum);
                        AccumulateOpen(ti - TexSize, 1.0f, ref sr, ref sg, ref sb, ref wSum);
                        AccumulateOpen(ti + TexSize, 1.0f, ref sr, ref sg, ref sb, ref wSum);
                        AccumulateOpen(ti - TexSize - 1, 0.707f, ref sr, ref sg, ref sb, ref wSum);
                        AccumulateOpen(ti - TexSize + 1, 0.707f, ref sr, ref sg, ref sb, ref wSum);
                        AccumulateOpen(ti + TexSize - 1, 0.707f, ref sr, ref sg, ref sb, ref wSum);
                        AccumulateOpen(ti + TexSize + 1, 0.707f, ref sr, ref sg, ref sb, ref wSum);

                        if (wSum > 0.001f)
                        {
                            float inv = strength / wSum;
                            _r[ti] = Mathf.Max(_tmpR[ti], _tmpR[ti] * (1.0f - strength * 0.16f) + sr * inv * bounceR);
                            _g[ti] = Mathf.Max(_tmpG[ti], _tmpG[ti] * (1.0f - strength * 0.16f) + sg * inv * bounceG);
                            _b[ti] = Mathf.Max(_tmpB[ti], _tmpB[ti] * (1.0f - strength * 0.16f) + sb * inv * bounceB);
                        }
                    }
                }
            }

            // 5) 2 passes of solid-masked smoothing (buttery penumbra, ZERO bleed through walls!)
            for (int p = 0; p < 2; p++)
            {
                Array.Copy(_r, _tmpR, _r.Length);
                Array.Copy(_g, _tmpG, _g.Length);
                Array.Copy(_b, _tmpB, _b.Length);
                for (int tz = 1; tz < TexSize - 1; tz++)
                {
                    int row = tz * TexSize;
                    for (int tx = 1; tx < TexSize - 1; tx++)
                    {
                        int ti = row + tx;
                        if (_structSolid[ti]) continue;

                        float sr = _tmpR[ti] * 2.5f;
                        float sg = _tmpG[ti] * 2.5f;
                        float sb = _tmpB[ti] * 2.5f;
                        float wSum = 2.5f;

                        AccumulateOpen(ti - 1, 1.0f, ref sr, ref sg, ref sb, ref wSum);
                        AccumulateOpen(ti + 1, 1.0f, ref sr, ref sg, ref sb, ref wSum);
                        AccumulateOpen(ti - TexSize, 1.0f, ref sr, ref sg, ref sb, ref wSum);
                        AccumulateOpen(ti + TexSize, 1.0f, ref sr, ref sg, ref sb, ref wSum);

                        float inv = 1.0f / wSum;
                        _r[ti] = sr * inv;
                        _g[ti] = sg * inv;
                        _b[ti] = sb * inv;
                    }
                }
            }

            // 6) Pack linear RGBA32 (* 0.5f headroom up to 2.0 linear radiance) + 1-texel solid-wall dilation
            SolveStats stats = new SolveStats();
            double sumLum = 0.0;

            for (int tz = 0; tz < TexSize; tz++)
            {
                int row = tz * TexSize;
                for (int tx = 0; tx < TexSize; tx++)
                {
                    int ti = row + tx;
                    float rv = _r[ti], gv = _g[ti], bv = _b[ti];
                    if (float.IsNaN(rv) || float.IsNaN(gv) || float.IsNaN(bv) || float.IsInfinity(rv) || float.IsInfinity(gv) || float.IsInfinity(bv))
                    {
                        stats.hasNaN = true;
                        rv = gv = bv = 0f;
                    }

                    if (_structSolid[ti])
                    {
                        // Dilate nearest open neighbor so bilinear sampling at corners never hits black 0 borders
                        float sr = 0f, sg = 0f, sb = 0f, wSum = 0f;
                        if (tx > 0 && !_structSolid[ti - 1]) { sr += _r[ti - 1]; sg += _g[ti - 1]; sb += _b[ti - 1]; wSum += 1f; }
                        if (tx < TexSize - 1 && !_structSolid[ti + 1]) { sr += _r[ti + 1]; sg += _g[ti + 1]; sb += _b[ti + 1]; wSum += 1f; }
                        if (tz > 0 && !_structSolid[ti - TexSize]) { sr += _r[ti - TexSize]; sg += _g[ti - TexSize]; sb += _b[ti - TexSize]; wSum += 1f; }
                        if (tz < TexSize - 1 && !_structSolid[ti + TexSize]) { sr += _r[ti + TexSize]; sg += _g[ti + TexSize]; sb += _b[ti + TexSize]; wSum += 1f; }
                        if (wSum > 0f) { rv = sr / wSum; gv = sg / wSum; bv = sb / wSum; }
                    }
                    else
                    {
                        float lum = rv * 0.2126f + gv * 0.7152f + bv * 0.0722f;
                        stats.totalOpenTexels++;
                        sumLum += lum;
                        if (lum > stats.maxLuminance) stats.maxLuminance = lum;
                        if (lum < 0.03f) stats.nearBlackOpenTexels++;
                    }

                    byte br = (byte)Mathf.Clamp(Mathf.RoundToInt(rv * 0.5f * 255f), 0, 255);
                    byte bg = (byte)Mathf.Clamp(Mathf.RoundToInt(gv * 0.5f * 255f), 0, 255);
                    byte bb = (byte)Mathf.Clamp(Mathf.RoundToInt(bv * 0.5f * 255f), 0, 255);
                    _pixels[ti] = new Color32(br, bg, bb, 255);
                }
            }

            if (stats.totalOpenTexels > 0)
                stats.avgOpenLuminance = (float)(sumLum / stats.totalOpenTexels);

            outPixels = _pixels;
            return stats;
        }

        public SolveStats SolveIntoTexture(A24WorldPlan plan, ref Texture2D tex)
        {
            if (tex == null || tex.width != TexSize || tex.height != TexSize)
            {
                tex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, false, true)
                {
                    name = "A24_ContinuousLightmap_256",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    anisoLevel = 0
                };
            }
            SolveStats stats = SolveIntoArray(plan, out Color32[] px);
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return stats;
        }

        private void AccumulateOpen(int ti, float w, ref float sr, ref float sg, ref float sb, ref float wSum)
        {
            if (_blocked[ti]) return;
            sr += _tmpR[ti] * w;
            sg += _tmpG[ti] * w;
            sb += _tmpB[ti] * w;
            wSum += w;
        }

        private void RasterizeOrientedBox(Vector2 center, float sizeX, float sizeZ, float yawDeg)
        {
            float rad = yawDeg * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad);
            float sin = Mathf.Sin(rad);
            // Small conservative pad ensures thin 0.28-0.42m baffles/angled walls always block rays cleanly!
            float hx = sizeX * 0.5f + 0.16f;
            float hz = sizeZ * 0.5f + 0.16f;
            float bound = Mathf.Sqrt(hx * hx + hz * hz) + 0.35f;

            WorldToTex(center.x - bound, center.y - bound, out int x0, out int z0);
            WorldToTex(center.x + bound, center.y + bound, out int x1, out int z1);

            for (int tz = z0; tz <= z1; tz++)
            {
                float wz = TexToWorld(tz) - center.y;
                for (int tx = x0; tx <= x1; tx++)
                {
                    float wx = TexToWorld(tx) - center.x;
                    float lx = wx * cos + wz * sin;
                    float lz = -wx * sin + wz * cos;
                    if (Mathf.Abs(lx) <= hx && Mathf.Abs(lz) <= hz)
                        _blocked[tz * TexSize + tx] = true;
                }
            }
        }

        private bool HasLineOfSight(int x0, int z0, int x1, int z1)
        {
            int dx = Mathf.Abs(x1 - x0);
            int dz = Mathf.Abs(z1 - z0);
            int sx = x0 < x1 ? 1 : -1;
            int sz = z0 < z1 ? 1 : -1;
            int err = dx - dz;
            int cx = x0, cz = z0;

            while (true)
            {
                if (cx == x1 && cz == z1) return true;
                // Skip checking start texel and end texel itself so wall faces adjacent to open air stay lit!
                if ((cx != x0 || cz != z0) && _blocked[cz * TexSize + cx])
                    return false;

                int e2 = err * 2;
                if (e2 > -dz) { err -= dz; cx += sx; }
                if (e2 < dx) { err += dx; cz += sz; }
            }
        }

        private static void WorldToTex(float wx, float wz, out int tx, out int tz)
        {
            tx = Mathf.Clamp(Mathf.FloorToInt((wx + A24WorldPlan.HalfWorld) / TexelWorldSize), 0, TexSize - 1);
            tz = Mathf.Clamp(Mathf.FloorToInt((wz + A24WorldPlan.HalfWorld) / TexelWorldSize), 0, TexSize - 1);
        }

        private static float TexToWorld(int ti)
        {
            return (ti + 0.5f) * TexelWorldSize - A24WorldPlan.HalfWorld;
        }
    }
}
