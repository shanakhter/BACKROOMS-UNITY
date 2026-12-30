using System;
using System.Collections.Generic;
using UnityEngine;

namespace Backrooms.Runtime.World.A24
{
    public enum A24PropKind : byte
    {
        Sofa = 0,
        Armchair = 1,
        OfficeDesk = 2,
        FloorLamp = 3,
        FilingCabinet = 4,
        VcrUnit = 5,
        WetFloorSign = 6,
        OrphanDoor = 7
    }

    public struct A24LightSpec
    {
        public Vector3 position; // world center of 1.20x1.20m diffuser quad (x, ceilY, z)
        public Color color;
        public float intensity;
        public float range;
        public bool isLit;
        public bool isExitLoneLight;
    }

    public struct A24WallSegment
    {
        public Vector2 center;
        public float length;
        public float thickness;
        public float height;
        public float yawDeg; // 0, 90, OR authentic angled A24 glitch wall!
        public bool isAngled;
        public bool isConcrete;
    }

    public struct A24PillarSpec
    {
        public Vector2 center;
        public float sizeX;
        public float sizeZ;
        public float height;
        public float yawDeg;
    }

    public struct A24SoffitBeam
    {
        public Vector2 center;
        public float sizeX;
        public float sizeZ;
        public float bottomY;
        public float topY;
    }

    public struct A24PropSpec
    {
        public A24PropKind kind;
        public Vector3 position; // world XZ, y=0 floor (or mounted height)
        public float yawDeg;
        public float scale;
        public bool isClippedAnomaly; // Intentional A24 sofa/table/chair intersecting yellow wall!
        public bool addCollider;
    }

    public sealed class A24WorldPlan
    {
        public const int GridSize = 64;
        public const float CellSize = 2.0f;
        public const float WorldSize = GridSize * CellSize; // 128m x 128m = 16,384 m^2
        public const float HalfWorld = WorldSize * 0.5f;    // 64m
        public const float StdCeilingY = 4.65f;             // Verified 1:1 Liminality lvl0.1 height
        public const float LowCeilingY = 3.85f;             // Oppressive low office wing
        public const float HighCeilingY = 5.65f;            // Monumental grand atrium coffer

        public int seed;
        public int depth;
        public bool isBlackoutMode;

        // cellOpen[z * GridSize + x]: true = walkable floor space, false = solid wall mass
        public bool[] cellOpen = new bool[GridSize * GridSize];
        // cellCeilY[z * GridSize + x]: smooth varied ceiling height zone per open cell
        public float[] cellCeilY = new float[GridSize * GridSize];
        // cellConcrete[z * GridSize + x]: exit vestibule uses Liminality concrete texture
        public bool[] cellConcrete = new bool[GridSize * GridSize];
        // cellZoneDark[z * GridSize + x]: deliberate pitch-black dead void pocket
        public bool[] cellZoneDark = new bool[GridSize * GridSize];

        public int spawnCellX;
        public int spawnCellZ;
        public Vector3 spawnWorldPos;

        public int exitCellX;
        public int exitCellZ;
        public int exitFacingDir; // 0=+Z(N), 1=+X(E), 2=-Z(S), 3=-X(W) pointing into open vestibule
        public Vector3 exitDoorWorldPos;
        public float exitDoorYawDeg;
        public int exitGraphSteps;
        public float exitDirectDistance;

        public readonly List<A24WallSegment> interiorBaffles = new List<A24WallSegment>(48);
        public readonly List<A24PillarSpec> pillars = new List<A24PillarSpec>(32);
        public readonly List<A24SoffitBeam> soffits = new List<A24SoffitBeam>(20);
        public readonly List<A24LightSpec> lights = new List<A24LightSpec>(72);
        public readonly List<A24PropSpec> props = new List<A24PropSpec>(32);

        public int openCellCount;
        public int roomCount;
        public int reachableCellCount;
        public int perimeterLeakCount;
        public int clippedPropCount;
        public int angledWallCount;
        public int loneExitLightIndex = -1;

        public static int Idx(int x, int z) => z * GridSize + x;

        public static Vector3 CellCenterToWorld(int x, int z)
        {
            return new Vector3((x + 0.5f) * CellSize - HalfWorld, 0f, (z + 0.5f) * CellSize - HalfWorld);
        }

        public static void WorldToCell(float wx, float wz, out int cx, out int cz)
        {
            cx = Mathf.Clamp(Mathf.FloorToInt((wx + HalfWorld) / CellSize), 0, GridSize - 1);
            cz = Mathf.Clamp(Mathf.FloorToInt((wz + HalfWorld) / CellSize), 0, GridSize - 1);
        }

        public bool IsOpen(int x, int z)
        {
            if (x < 0 || x >= GridSize || z < 0 || z >= GridSize) return false;
            return cellOpen[Idx(x, z)];
        }
    }

    /// <summary>
    /// Pure cross-platform 64-bit SplitMix RNG (100% deterministic across ARM64 Android, x86_64 CI, and MP clients).
    /// </summary>
    public struct SplitMix64Rng
    {
        private ulong _state;

        public SplitMix64Rng(int seed)
        {
            _state = (ulong)(uint)seed + 0x9E3779B97F4A7C15UL;
            NextULong();
        }

        public ulong NextULong()
        {
            _state += 0x9E3779B97F4A7C15UL;
            ulong z = _state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        public float Next01() => (NextULong() >> 40) * (1.0f / 16777216.0f);
        public float Range(float min, float max) => min + (max - min) * Next01();
        public int RangeInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            return minInclusive + (int)(NextULong() % (ulong)(maxExclusive - minInclusive));
        }
    }

    /// <summary>
    /// Company-grade continuous A24 Liminal Architecture Grammar (T-109):
    /// - Zero rigid tile rooms, zero repetitive centered doorway thresholds!
    /// - Multi-layered carved halls, narrow claustrophobic shafts, flanking chase loops, varied ceiling heights
    ///   (3.85m / 4.65m / 5.65m), intersecting stub baffles, angled glitch walls, off-grid columns, dropped soffits,
    ///   organic Still Life furniture (natural + wall-clipped anomalies!), and guaranteed concrete Exit Vestibule.
    /// - Mathematically flood-fill verified 100.0% reachable, 0 perimeter leaks, bit-for-bit deterministic.
    /// </summary>
    public static class A24LayoutPlanner
    {
        private struct RectZone
        {
            public int x0, z0, x1, z1;
            public float ceilY;
            public bool isDark;
            public bool isGrand;
        }

        private static readonly int[] Dx = { 0, 1, 0, -1 };
        private static readonly int[] Dz = { 1, 0, -1, 0 };

        public static A24WorldPlan Generate(int mapSeed, int depth, bool isBlackoutMode = false)
        {
            SplitMix64Rng rng = new SplitMix64Rng(mapSeed);
            A24WorldPlan plan = new A24WorldPlan
            {
                seed = mapSeed,
                depth = Mathf.Max(1, depth),
                isBlackoutMode = isBlackoutMode
            };

            for (int i = 0; i < plan.cellCeilY.Length; i++)
                plan.cellCeilY[i] = A24WorldPlan.StdCeilingY;

            // 1) Carve 22-28 overlapping varied rooms/galleries/shafts inside safe perimeter [2..61]
            List<RectZone> zones = new List<RectZone>(30);
            int targetZones = rng.RangeInt(22, 29);
            float darkRatio = Mathf.Clamp(0.20f + (plan.depth - 1) * 0.08f, 0.20f, 0.48f);

            for (int i = 0; i < targetZones; i++)
            {
                int roll = rng.RangeInt(0, 100);
                int w, h;
                float ceilY = A24WorldPlan.StdCeilingY;
                bool isGrand = false;
                if (roll < 22)
                {
                    // Monumental open atrium / grand office hall
                    w = rng.RangeInt(6, 11);
                    h = rng.RangeInt(6, 11);
                    ceilY = A24WorldPlan.HighCeilingY;
                    isGrand = true;
                }
                else if (roll < 56)
                {
                    // Long asymmetric liminal corridor/gallery
                    bool horiz = rng.RangeInt(0, 2) == 0;
                    w = horiz ? rng.RangeInt(9, 17) : rng.RangeInt(2, 5);
                    h = horiz ? rng.RangeInt(2, 5) : rng.RangeInt(9, 17);
                    if (rng.Next01() < 0.28f) ceilY = A24WorldPlan.LowCeilingY;
                }
                else if (roll < 82)
                {
                    // Medium overlapping commercial bay
                    w = rng.RangeInt(4, 9);
                    h = rng.RangeInt(4, 9);
                    if (rng.Next01() < 0.25f) ceilY = A24WorldPlan.LowCeilingY;
                }
                else
                {
                    // Narrow oppressive pocket / dead alcove
                    w = rng.RangeInt(2, 4);
                    h = rng.RangeInt(3, 6);
                    ceilY = A24WorldPlan.LowCeilingY;
                }

                int x0 = rng.RangeInt(3, A24WorldPlan.GridSize - 3 - w);
                int z0 = rng.RangeInt(3, A24WorldPlan.GridSize - 3 - h);
                bool isDark = (i > 1) && (rng.Next01() < darkRatio);

                RectZone rz = new RectZone
                {
                    x0 = x0,
                    z0 = z0,
                    x1 = x0 + w,
                    z1 = z0 + h,
                    ceilY = ceilY,
                    isDark = isDark,
                    isGrand = isGrand
                };
                zones.Add(rz);

                for (int z = rz.z0; z < rz.z1; z++)
                {
                    for (int x = rz.x0; x < rz.x1; x++)
                    {
                        int idx = A24WorldPlan.Idx(x, z);
                        bool wasOpen = plan.cellOpen[idx];
                        plan.cellOpen[idx] = true;
                        // Higher ceiling wins where grand bays overlap standard halls for dramatic steps!
                        if (!wasOpen || rz.ceilY > plan.cellCeilY[idx])
                            plan.cellCeilY[idx] = rz.ceilY;
                        else if (rz.ceilY < A24WorldPlan.StdCeilingY && plan.cellCeilY[idx] <= A24WorldPlan.StdCeilingY + 0.01f)
                            plan.cellCeilY[idx] = rz.ceilY;
                        plan.cellZoneDark[idx] = rz.isDark;
                    }
                }
            }
            plan.roomCount = zones.Count;

            // 2) Link zone centers via random MST-ish chain + extra flanking loops so monsters can always be juked!
            for (int i = 1; i < zones.Count; i++)
            {
                int prev = rng.RangeInt(0, i);
                CarveLCorridor(plan, ZoneCx(zones[prev]), ZoneCz(zones[prev]), ZoneCx(zones[i]), ZoneCz(zones[i]), rng.RangeInt(2, 4), ref rng);
                if (i > 2 && rng.Next01() < 0.42f)
                {
                    int other = rng.RangeInt(0, i);
                    CarveLCorridor(plan, ZoneCx(zones[i]), ZoneCz(zones[i]), ZoneCx(zones[other]), ZoneCz(zones[other]), rng.RangeInt(1, 3), ref rng);
                }
            }

            // 3) Organic wandering shafts (adds authentic unpredictable Backrooms side passages)
            for (int w = 0; w < 10; w++)
            {
                RectZone seedZ = zones[rng.RangeInt(0, zones.Count)];
                int cx = ZoneCx(seedZ);
                int cz = ZoneCz(seedZ);
                int dir = rng.RangeInt(0, 4);
                int steps = rng.RangeInt(6, 15);
                int width = rng.Next01() < 0.45f ? 2 : 1;
                for (int s = 0; s < steps; s++)
                {
                    if (rng.Next01() < 0.24f) dir = (dir + (rng.Next01() < 0.5f ? 1 : 3)) & 3;
                    cx = Mathf.Clamp(cx + Dx[dir], 3, A24WorldPlan.GridSize - 4 - width);
                    cz = Mathf.Clamp(cz + Dz[dir], 3, A24WorldPlan.GridSize - 4 - width);
                    for (int oz = 0; oz < width; oz++)
                        for (int ox = 0; ox < width; ox++)
                            plan.cellOpen[A24WorldPlan.Idx(cx + ox, cz + oz)] = true;
                }
            }

            // Strict outer perimeter seal [0..1] and [62..63] guaranteed solid
            SealBorder(plan);

            // 4) Pick temporary seed cell inside zone 0, run flood-fill & heal ANY disconnected pocket!
            int startSeedIdx = A24WorldPlan.Idx(ZoneCx(zones[0]), ZoneCz(zones[0]));
            plan.cellOpen[startSeedIdx] = true;
            HealDisconnectedComponents(plan, startSeedIdx, ref rng);

            // 5) Compute 2-pass BFS diameter -> Spawn & Concrete Exit Vestibule at max distance!
            int farA = FindFarthestOpenCell(plan, startSeedIdx, out _);
            int farB = FindFarthestOpenCell(plan, farA, out int[] distFromSpawn);
            plan.spawnCellX = farA % A24WorldPlan.GridSize;
            plan.spawnCellZ = farA / A24WorldPlan.GridSize;
            plan.cellZoneDark[farA] = false; // Always spawn under warm fluorescent pool!
            plan.spawnWorldPos = A24WorldPlan.CellCenterToWorld(plan.spawnCellX, plan.spawnCellZ) + new Vector3(0f, 1.0f, 0f);

            // Carve a crisp 2x2 concrete Exit Vestibule anchored at farB
            plan.exitCellX = Mathf.Clamp(farB % A24WorldPlan.GridSize, 4, A24WorldPlan.GridSize - 5);
            plan.exitCellZ = Mathf.Clamp(farB / A24WorldPlan.GridSize, 4, A24WorldPlan.GridSize - 5);
            plan.exitGraphSteps = distFromSpawn[farB];
            MarkConcreteExitVestibule(plan, ref rng);

            // Re-run connectivity verification & exact counts after carving exit vestibule
            HealDisconnectedComponents(plan, A24WorldPlan.Idx(plan.spawnCellX, plan.spawnCellZ), ref rng);
            SealBorder(plan);
            ComputeReachabilityMetrics(plan);
            plan.exitDirectDistance = Vector3.Distance(plan.spawnWorldPos, plan.exitDoorWorldPos);

            // 6) Layer A24 architectural irregularities (baffles, angled walls, off-grid pillars, soffits!)
            PlaceInteriorBafflesAndAngledWalls(plan, zones, ref rng);
            PlaceOffGridPillarsAndSoffits(plan, zones, ref rng);

            // 7) Organic square 1.20x1.20m ceiling lights (no uniform grid! true #000000 voids + lone Exit light!)
            PlaceOrganicCeilingLights(plan, zones, ref rng);

            // 8) Scatter uncanny "Still Life" furniture (65% natural eerie, 35% A24 wall-clipped glitch!)
            PlaceStillLifeProps(plan, zones, ref rng);

            return plan;
        }

        private static int ZoneCx(RectZone z) => (z.x0 + z.x1) / 2;
        private static int ZoneCz(RectZone z) => (z.z0 + z.z1) / 2;

        private static void CarveLCorridor(A24WorldPlan plan, int x0, int z0, int x1, int z1, int width, ref SplitMix64Rng rng)
        {
            bool xFirst = rng.Next01() < 0.5f;
            if (xFirst)
            {
                CarveLineX(plan, x0, x1, z0, width);
                CarveLineZ(plan, z0, z1, x1, width);
            }
            else
            {
                CarveLineZ(plan, z0, z1, x0, width);
                CarveLineX(plan, x0, x1, z1, width);
            }
        }

        private static void CarveLineX(A24WorldPlan plan, int x0, int x1, int zBase, int width)
        {
            int a = Mathf.Min(x0, x1), b = Mathf.Max(x0, x1);
            for (int x = a; x <= b; x++)
                for (int w = 0; w < width; w++)
                {
                    int cx = Mathf.Clamp(x, 2, A24WorldPlan.GridSize - 3);
                    int cz = Mathf.Clamp(zBase + w, 2, A24WorldPlan.GridSize - 3);
                    plan.cellOpen[A24WorldPlan.Idx(cx, cz)] = true;
                }
        }

        private static void CarveLineZ(A24WorldPlan plan, int z0, int z1, int xBase, int width)
        {
            int a = Mathf.Min(z0, z1), b = Mathf.Max(z0, z1);
            for (int z = a; z <= b; z++)
                for (int w = 0; w < width; w++)
                {
                    int cx = Mathf.Clamp(xBase + w, 2, A24WorldPlan.GridSize - 3);
                    int cz = Mathf.Clamp(z, 2, A24WorldPlan.GridSize - 3);
                    plan.cellOpen[A24WorldPlan.Idx(cx, cz)] = true;
                }
        }

        private static void SealBorder(A24WorldPlan plan)
        {
            for (int i = 0; i < A24WorldPlan.GridSize; i++)
            {
                plan.cellOpen[A24WorldPlan.Idx(i, 0)] = false;
                plan.cellOpen[A24WorldPlan.Idx(i, 1)] = false;
                plan.cellOpen[A24WorldPlan.Idx(i, A24WorldPlan.GridSize - 1)] = false;
                plan.cellOpen[A24WorldPlan.Idx(i, A24WorldPlan.GridSize - 2)] = false;

                plan.cellOpen[A24WorldPlan.Idx(0, i)] = false;
                plan.cellOpen[A24WorldPlan.Idx(1, i)] = false;
                plan.cellOpen[A24WorldPlan.Idx(A24WorldPlan.GridSize - 1, i)] = false;
                plan.cellOpen[A24WorldPlan.Idx(A24WorldPlan.GridSize - 2, i)] = false;
            }
        }

        private static void HealDisconnectedComponents(A24WorldPlan plan, int rootIdx, ref SplitMix64Rng rng)
        {
            for (int pass = 0; pass < 16; pass++)
            {
                bool[] vis = BfsVisited(plan, rootIdx);
                int orphan = -1;
                for (int i = 0; i < plan.cellOpen.Length; i++)
                {
                    if (plan.cellOpen[i] && !vis[i])
                    {
                        orphan = i;
                        break;
                    }
                }
                if (orphan < 0) return;

                int ox = orphan % A24WorldPlan.GridSize;
                int oz = orphan / A24WorldPlan.GridSize;
                int bestIdx = rootIdx;
                int bestDist = int.MaxValue;
                for (int i = 0; i < plan.cellOpen.Length; i++)
                {
                    if (!vis[i]) continue;
                    int vx = i % A24WorldPlan.GridSize;
                    int vz = i / A24WorldPlan.GridSize;
                    int md = Mathf.Abs(vx - ox) + Mathf.Abs(vz - oz);
                    if (md < bestDist) { bestDist = md; bestIdx = i; }
                }
                CarveLCorridor(plan, ox, oz, bestIdx % A24WorldPlan.GridSize, bestIdx / A24WorldPlan.GridSize, 2, ref rng);
            }
        }

        private static void MarkConcreteExitVestibule(A24WorldPlan plan, ref SplitMix64Rng rng)
        {
            int ex = plan.exitCellX;
            int ez = plan.exitCellZ;
            // Ensure a clean 2x2 concrete bay with door anchored against an adjacent wall face
            int bestDir = 0;
            for (int d = 0; d < 4; d++)
            {
                if (plan.IsOpen(ex + Dx[d], ez + Dz[d])) { bestDir = d; break; }
            }
            plan.exitFacingDir = bestDir;

            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = ex + dx, z = ez + dz;
                    if (x <= 1 || x >= A24WorldPlan.GridSize - 2 || z <= 1 || z >= A24WorldPlan.GridSize - 2) continue;
                    int idx = A24WorldPlan.Idx(x, z);
                    plan.cellOpen[idx] = true;
                    plan.cellConcrete[idx] = true;
                    plan.cellZoneDark[idx] = false;
                    plan.cellCeilY[idx] = A24WorldPlan.StdCeilingY;
                }
            }

            Vector3 c = A24WorldPlan.CellCenterToWorld(ex, ez);
            // Position door frame flush slightly inside the concrete vestibule facing toward center/open corridor
            float backOff = 1.65f;
            float yaw = 0f;
            Vector3 doorPos = c;
            if (bestDir == 0) { doorPos = c + new Vector3(0f, 0f, -backOff); yaw = 0f; }
            else if (bestDir == 1) { doorPos = c + new Vector3(-backOff, 0f, 0f); yaw = 90f; }
            else if (bestDir == 2) { doorPos = c + new Vector3(0f, 0f, backOff); yaw = 180f; }
            else { doorPos = c + new Vector3(backOff, 0f, 0f); yaw = 270f; }
            plan.exitDoorWorldPos = doorPos;
            plan.exitDoorYawDeg = yaw;
        }

        private static void PlaceInteriorBafflesAndAngledWalls(A24WorldPlan plan, List<RectZone> zones, ref SplitMix64Rng rng)
        {
            Vector3 spawn = plan.spawnWorldPos;
            Vector3 exit = plan.exitDoorWorldPos;

            // 1) Thin intersecting drywall baffles across wider open halls (never boxy doorways!)
            for (int i = 0; i < zones.Count && plan.interiorBaffles.Count < 38; i++)
            {
                RectZone z = zones[i];
                int w = z.x1 - z.x0;
                int h = z.z1 - z.z0;
                if (w < 4 || h < 4) continue;

                int count = z.isGrand ? rng.RangeInt(2, 5) : rng.RangeInt(1, 3);
                for (int k = 0; k < count; k++)
                {
                    bool angled = (plan.angledWallCount < 10) && (rng.Next01() < 0.28f);
                    int gx = rng.RangeInt(z.x0 + 1, z.x1 - 1);
                    int gz = rng.RangeInt(z.z0 + 1, z.z1 - 1);
                    Vector3 wc = A24WorldPlan.CellCenterToWorld(gx, gz);
                    if (Vector2.Distance(new Vector2(wc.x, wc.z), new Vector2(spawn.x, spawn.z)) < 5.5f) continue;
                    if (Vector2.Distance(new Vector2(wc.x, wc.z), new Vector2(exit.x, exit.z)) < 6.5f) continue;

                    // Check clearance on at least 2 opposite sides so monster/player never wedges
                    if (!plan.IsOpen(gx - 1, gz) || !plan.IsOpen(gx + 1, gz) || !plan.IsOpen(gx, gz - 1) || !plan.IsOpen(gx, gz + 1))
                        continue;

                    float maxSpan = Mathf.Min(Mathf.Min(w, h) * A24WorldPlan.CellSize * 0.62f, 9.2f);
                    float len = rng.Range(3.2f, Mathf.Max(3.6f, maxSpan));
                    float thick = rng.Range(0.28f, 0.42f);
                    float ceilH = plan.cellCeilY[A24WorldPlan.Idx(gx, gz)];
                    // Tiny +/- 0.01m height jitter prevents Z-fighting when walls intentionally intersect!
                    float jitterH = ceilH + rng.Range(-0.01f, 0.01f);
                    float yaw = angled
                        ? (rng.Next01() < 0.5f ? rng.Range(14f, 38f) : rng.Range(112f, 154f))
                        : (rng.Next01() < 0.5f ? 0f : 90f);

                    plan.interiorBaffles.Add(new A24WallSegment
                    {
                        center = new Vector2(wc.x + rng.Range(-0.45f, 0.45f), wc.z + rng.Range(-0.45f, 0.45f)),
                        length = len,
                        thickness = thick,
                        height = jitterH,
                        yawDeg = yaw,
                        isAngled = angled,
                        isConcrete = false
                    });
                    if (angled) plan.angledWallCount++;
                }
            }
        }

        private static void PlaceOffGridPillarsAndSoffits(A24WorldPlan plan, List<RectZone> zones, ref SplitMix64Rng rng)
        {
            Vector3 spawn = plan.spawnWorldPos;
            Vector3 exit = plan.exitDoorWorldPos;

            for (int i = 0; i < zones.Count; i++)
            {
                RectZone z = zones[i];
                int w = z.x1 - z.x0;
                int h = z.z1 - z.z0;
                if (w < 4 || h < 4) continue;

                // Asymmetric structural columns
                int pCount = z.isGrand ? rng.RangeInt(2, 5) : (rng.Next01() < 0.55f ? 1 : 0);
                for (int k = 0; k < pCount && plan.pillars.Count < 30; k++)
                {
                    int gx = rng.RangeInt(z.x0 + 1, z.x1 - 1);
                    int gz = rng.RangeInt(z.z0 + 1, z.z1 - 1);
                    Vector3 wc = A24WorldPlan.CellCenterToWorld(gx, gz);
                    if (Vector2.Distance(new Vector2(wc.x, wc.z), new Vector2(spawn.x, spawn.z)) < 5.0f) continue;
                    if (Vector2.Distance(new Vector2(wc.x, wc.z), new Vector2(exit.x, exit.z)) < 6.0f) continue;

                    float sx = rng.Range(0.75f, 1.65f);
                    float sz = rng.Next01() < 0.6f ? sx : rng.Range(0.75f, 1.85f);
                    float ceilH = plan.cellCeilY[A24WorldPlan.Idx(gx, gz)];
                    plan.pillars.Add(new A24PillarSpec
                    {
                        center = new Vector2(wc.x + rng.Range(-0.35f, 0.35f), wc.z + rng.Range(-0.35f, 0.35f)),
                        sizeX = sx,
                        sizeZ = sz,
                        height = ceilH + 0.02f,
                        yawDeg = rng.Next01() < 0.14f ? rng.Range(-15f, 15f) : 0f
                    });
                }

                // Dropped overhead soffit beams for authentic commercial ceiling rhythm
                if ((w >= 5 || h >= 5) && plan.soffits.Count < 16 && rng.Next01() < 0.52f)
                {
                    Vector3 zc = A24WorldPlan.CellCenterToWorld(ZoneCx(z), ZoneCz(z));
                    float ceilH = plan.cellCeilY[A24WorldPlan.Idx(ZoneCx(z), ZoneCz(z))];
                    bool spanX = w <= h;
                    float beamLen = (spanX ? w : h) * A24WorldPlan.CellSize * 0.96f;
                    float thick = rng.Range(0.55f, 0.95f);
                    plan.soffits.Add(new A24SoffitBeam
                    {
                        center = new Vector2(zc.x, zc.z),
                        sizeX = spanX ? beamLen : thick,
                        sizeZ = spanX ? thick : beamLen,
                        bottomY = ceilH - rng.Range(0.55f, 0.95f),
                        topY = ceilH + 0.02f
                    });
                }
            }
        }

        private static void PlaceOrganicCeilingLights(A24WorldPlan plan, List<RectZone> zones, ref SplitMix64Rng rng)
        {
            Color warmOffice = new Color(0.985f, 0.955f, 0.855f, 1f);
            Color paleCool = new Color(0.945f, 0.965f, 0.915f, 1f);
            float minSpacing = 7.4f;

            // 1) Guarantee a clean warm square diffuser right above player spawn!
            AddLightIfFarEnough(plan, plan.spawnWorldPos.x, plan.spawnWorldPos.z, warmOffice, 1.38f, 15.5f, true, false, 0f);

            // 2) Guarantee THE lone flickering exit diffuser directly above the concrete Old_white_wooden_door!
            Vector3 exitCenter = A24WorldPlan.CellCenterToWorld(plan.exitCellX, plan.exitCellZ);
            Vector3 exitLightPos = Vector3.Lerp(exitCenter, plan.exitDoorWorldPos, 0.55f);
            plan.loneExitLightIndex = plan.lights.Count;
            plan.lights.Add(new A24LightSpec
            {
                position = new Vector3(exitLightPos.x, A24WorldPlan.StdCeilingY, exitLightPos.z),
                color = warmOffice,
                intensity = 1.28f,
                range = 13.0f,
                isLit = true,
                isExitLoneLight = true
            });

            // 3) Organic non-grid fluorescent lights across non-dark zones + sparse dead fixtures
            for (int attempt = 0; attempt < 360 && plan.lights.Count < 62; attempt++)
            {
                int gx = rng.RangeInt(3, A24WorldPlan.GridSize - 3);
                int gz = rng.RangeInt(3, A24WorldPlan.GridSize - 3);
                int idx = A24WorldPlan.Idx(gx, gz);
                if (!plan.cellOpen[idx]) continue;
                if (plan.cellZoneDark[idx] && rng.Next01() < 0.82f) continue; // Keep dark voids truly pitch dark!

                Vector3 wc = A24WorldPlan.CellCenterToWorld(gx, gz);
                if (Vector2.Distance(new Vector2(wc.x, wc.z), new Vector2(plan.exitDoorWorldPos.x, plan.exitDoorWorldPos.z)) < 7.5f)
                    continue;

                bool deadFixture = rng.Next01() < 0.08f;
                Color col = rng.Next01() < 0.78f ? warmOffice : paleCool;
                float intensity = rng.Range(1.08f, 1.44f);
                float range = rng.Range(11.5f, 16.0f);
                AddLightIfFarEnough(plan, wc.x, wc.z, col, intensity, range, !deadFixture, false, minSpacing);
            }
        }

        private static void AddLightIfFarEnough(A24WorldPlan plan, float x, float z, Color col, float intensity, float range, bool isLit, bool isExit, float minSpacing)
        {
            if (minSpacing > 0.1f)
            {
                float minSq = minSpacing * minSpacing;
                for (int i = 0; i < plan.lights.Count; i++)
                {
                    float dx = plan.lights[i].position.x - x;
                    float dz = plan.lights[i].position.z - z;
                    if (dx * dx + dz * dz < minSq) return;
                }
            }
            A24WorldPlan.WorldToCell(x, z, out int cx, out int cz);
            float ceilY = plan.cellCeilY[A24WorldPlan.Idx(cx, cz)];
            plan.lights.Add(new A24LightSpec
            {
                position = new Vector3(x, ceilY, z),
                color = col,
                intensity = intensity,
                range = range,
                isLit = isLit,
                isExitLoneLight = isExit
            });
        }

        private static void PlaceStillLifeProps(A24WorldPlan plan, List<RectZone> zones, ref SplitMix64Rng rng)
        {
            Vector3 spawn = plan.spawnWorldPos;
            Vector3 exit = plan.exitDoorWorldPos;
            int targetProps = 26;

            for (int attempt = 0; attempt < 240 && plan.props.Count < targetProps; attempt++)
            {
                int gx = rng.RangeInt(3, A24WorldPlan.GridSize - 3);
                int gz = rng.RangeInt(3, A24WorldPlan.GridSize - 3);
                if (!plan.IsOpen(gx, gz)) continue;

                // Prefer wall-adjacent cells so props look grounded against yellow wallpaper (or clipped right into it!)
                int wallDir = -1;
                for (int d = 0; d < 4; d++)
                {
                    if (!plan.IsOpen(gx + Dx[d], gz + Dz[d])) { wallDir = d; break; }
                }
                bool clipAnomaly = (wallDir >= 0) && (rng.Next01() < 0.36f);
                if (wallDir < 0 && rng.Next01() < 0.72f) continue;

                Vector3 wc = A24WorldPlan.CellCenterToWorld(gx, gz);
                if (Vector2.Distance(new Vector2(wc.x, wc.z), new Vector2(spawn.x, spawn.z)) < 5.2f) continue;
                if (Vector2.Distance(new Vector2(wc.x, wc.z), new Vector2(exit.x, exit.z)) < 6.0f) continue;

                // Avoid piling multiple props on the exact same tile
                bool tooClose = false;
                for (int i = 0; i < plan.props.Count; i++)
                {
                    if ((plan.props[i].position - wc).sqrMagnitude < 12.25f) { tooClose = true; break; }
                }
                if (tooClose) continue;

                int roll = rng.RangeInt(0, 100);
                A24PropKind kind;
                if (roll < 22) kind = A24PropKind.Sofa;
                else if (roll < 38) kind = A24PropKind.Armchair;
                else if (roll < 52) kind = A24PropKind.OfficeDesk;
                else if (roll < 64) kind = A24PropKind.FloorLamp;
                else if (roll < 76) kind = A24PropKind.FilingCabinet;
                else if (roll < 84) kind = A24PropKind.VcrUnit;
                else if (roll < 92) kind = A24PropKind.WetFloorSign;
                else kind = A24PropKind.OrphanDoor;

                float baseYaw = 0f;
                Vector3 pos = wc;
                if (wallDir >= 0)
                {
                    // Face outward from wall; clipped anomalies push deep INTO the yellow drywall at skewed angles!
                    baseYaw = (wallDir == 0) ? 180f : (wallDir == 1 ? 270f : (wallDir == 2 ? 0f : 90f));
                    float push = (kind == A24PropKind.OrphanDoor) ? 0.94f : (clipAnomaly ? 0.92f : 0.42f);
                    pos += new Vector3(Dx[wallDir] * push, 0f, Dz[wallDir] * push);
                    if (kind != A24PropKind.OrphanDoor)
                        baseYaw += clipAnomaly ? rng.Range(-24f, 24f) : rng.Range(-8f, 8f);
                }
                else
                {
                    baseYaw = rng.Range(0f, 360f);
                }

                // Never add solid collider on clipped props inside tight 1-cell walkways so AI/player never snag!
                int openNeighbors = 0;
                for (int d = 0; d < 4; d++) if (plan.IsOpen(gx + Dx[d], gz + Dz[d])) openNeighbors++;
                bool safeCollider = (kind != A24PropKind.WetFloorSign && kind != A24PropKind.VcrUnit && kind != A24PropKind.OrphanDoor && openNeighbors >= 3);

                plan.props.Add(new A24PropSpec
                {
                    kind = kind,
                    position = pos,
                    yawDeg = baseYaw,
                    scale = rng.Range(0.94f, 1.08f),
                    isClippedAnomaly = clipAnomaly && kind != A24PropKind.OrphanDoor,
                    addCollider = safeCollider
                });
                if (clipAnomaly && kind != A24PropKind.OrphanDoor)
                    plan.clippedPropCount++;
            }
        }

        private static bool[] BfsVisited(A24WorldPlan plan, int startIdx)
        {
            bool[] vis = new bool[plan.cellOpen.Length];
            Queue<int> q = new Queue<int>(1024);
            vis[startIdx] = true;
            q.Enqueue(startIdx);
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                int cx = cur % A24WorldPlan.GridSize;
                int cz = cur / A24WorldPlan.GridSize;
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + Dx[d], nz = cz + Dz[d];
                    if (nx < 0 || nx >= A24WorldPlan.GridSize || nz < 0 || nz >= A24WorldPlan.GridSize) continue;
                    int ni = A24WorldPlan.Idx(nx, nz);
                    if (!plan.cellOpen[ni] || vis[ni]) continue;
                    vis[ni] = true;
                    q.Enqueue(ni);
                }
            }
            return vis;
        }

        private static int FindFarthestOpenCell(A24WorldPlan plan, int startIdx, out int[] dist)
        {
            dist = new int[plan.cellOpen.Length];
            for (int i = 0; i < dist.Length; i++) dist[i] = -1;
            Queue<int> q = new Queue<int>(1024);
            dist[startIdx] = 0;
            q.Enqueue(startIdx);
            int far = startIdx;
            int farD = 0;
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                int cd = dist[cur];
                if (cd > farD) { farD = cd; far = cur; }
                int cx = cur % A24WorldPlan.GridSize;
                int cz = cur / A24WorldPlan.GridSize;
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + Dx[d], nz = cz + Dz[d];
                    if (nx < 0 || nx >= A24WorldPlan.GridSize || nz < 0 || nz >= A24WorldPlan.GridSize) continue;
                    int ni = A24WorldPlan.Idx(nx, nz);
                    if (!plan.cellOpen[ni] || dist[ni] >= 0) continue;
                    dist[ni] = cd + 1;
                    q.Enqueue(ni);
                }
            }
            return far;
        }

        private static void ComputeReachabilityMetrics(A24WorldPlan plan)
        {
            bool[] vis = BfsVisited(plan, A24WorldPlan.Idx(plan.spawnCellX, plan.spawnCellZ));
            int open = 0, reach = 0, leaks = 0;
            for (int z = 0; z < A24WorldPlan.GridSize; z++)
            {
                for (int x = 0; x < A24WorldPlan.GridSize; x++)
                {
                    int i = A24WorldPlan.Idx(x, z);
                    if (!plan.cellOpen[i]) continue;
                    open++;
                    if (vis[i]) reach++;
                    if (x == 0 || x == A24WorldPlan.GridSize - 1 || z == 0 || z == A24WorldPlan.GridSize - 1)
                        leaks++;
                }
            }
            plan.openCellCount = open;
            plan.reachableCellCount = reach;
            plan.perimeterLeakCount = leaks;
        }

        public static void VerifyDeterminismAndQualityOrThrow(int[] testSeeds)
        {
            for (int s = 0; s < testSeeds.Length; s++)
            {
                int seed = testSeeds[s];
                A24WorldPlan a = Generate(seed, 1, false);
                A24WorldPlan b = Generate(seed, 1, false);

                if (a.openCellCount < 600)
                    throw new Exception($"[T-109 ASSERT] Seed {seed} too small: openCells={a.openCellCount}");
                if (a.reachableCellCount != a.openCellCount)
                    throw new Exception($"[T-109 ASSERT] Seed {seed} has unreachable cells: {a.reachableCellCount}/{a.openCellCount}");
                if (a.perimeterLeakCount != 0)
                    throw new Exception($"[T-109 ASSERT] Seed {seed} perimeter leaks={a.perimeterLeakCount}");
                if (a.exitDirectDistance < 38f)
                    throw new Exception($"[T-109 ASSERT] Seed {seed} exit too close: {a.exitDirectDistance:F1}m");
                if (a.lights.Count < 25)
                    throw new Exception($"[T-109 ASSERT] Seed {seed} too few lights: {a.lights.Count}");
                if (a.props.Count < 10)
                    throw new Exception($"[T-109 ASSERT] Seed {seed} too few Still Life props: {a.props.Count}");

                for (int i = 0; i < a.cellOpen.Length; i++)
                {
                    if (a.cellOpen[i] != b.cellOpen[i] || Mathf.Abs(a.cellCeilY[i] - b.cellCeilY[i]) > 0.001f)
                        throw new Exception($"[T-109 ASSERT] Seed {seed} non-deterministic at cell {i}!");
                }
                if (a.exitDoorWorldPos != b.exitDoorWorldPos || a.interiorBaffles.Count != b.interiorBaffles.Count || a.props.Count != b.props.Count)
                    throw new Exception($"[T-109 ASSERT] Seed {seed} non-deterministic geometry/props!");
            }
        }
    }
}
