using System;
using System.Collections.Generic;

namespace Backrooms.Core.Math
{
    [Flags]
    public enum WallMask : byte
    {
        None  = 0,
        North = 1 << 0,
        East  = 1 << 1,
        South = 1 << 2,
        West  = 1 << 3,
        All   = North | East | South | West
    }

    public enum CellRole : byte
    {
        Corridor = 0,
        SpawnRoom = 1,
        ExitThreshold = 2,
        BreakerRoom = 3,
        HidingCloset = 4,
        AnomalyNode = 5,
        PillarHall = 6
    }

    public struct SectorCell
    {
        public int X;
        public int Z;
        public WallMask Walls;
        public CellRole Role;
    }

    public sealed class SectorLayout
    {
        public readonly int Width;
        public readonly int Height;
        public readonly int Seed;
        public readonly SectorCell[] Cells;
        public readonly int SpawnIndex;
        public readonly int ExitIndex;

        public SectorLayout(int width, int height, int seed, SectorCell[] cells, int spawnIndex, int exitIndex)
        {
            Width = width;
            Height = height;
            Seed = seed;
            Cells = cells;
            SpawnIndex = spawnIndex;
            ExitIndex = exitIndex;
        }

        public int ToIndex(int x, int z) => z * Width + x;
        public bool InBounds(int x, int z) => x >= 0 && x < Width && z >= 0 && z < Height;
    }

    public static class SectorGridMath
    {
        private static readonly int[] Dx = { 0, 1, 0, -1 };
        private static readonly int[] Dz = { 1, 0, -1, 0 };
        private static readonly WallMask[] DirWall = { WallMask.North, WallMask.East, WallMask.South, WallMask.West };
        private static readonly WallMask[] OppWall = { WallMask.South, WallMask.West, WallMask.North, WallMask.East };

        public static SectorLayout GenerateSector(int width, int height, int seed, int requiredBreakers = 2, float loopBraidChance = 0.32f)
        {
            if (width < 4) width = 4;
            if (height < 4) height = 4;

            var rng = new DeterministicRng(seed);
            int total = width * height;
            var cells = new SectorCell[total];
            var visited = new bool[total];

            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = z * width + x;
                    cells[idx] = new SectorCell
                    {
                        X = x,
                        Z = z,
                        Walls = WallMask.All,
                        Role = CellRole.Corridor
                    };
                }
            }

            var stack = new Stack<int>(total);
            int spawnIdx = 0;
            visited[spawnIdx] = true;
            stack.Push(spawnIdx);

            int[] dirOrder = { 0, 1, 2, 3 };
            while (stack.Count > 0)
            {
                int current = stack.Peek();
                int cx = cells[current].X;
                int cz = cells[current].Z;

                rng.Shuffle(dirOrder);
                bool carved = false;

                for (int i = 0; i < 4; i++)
                {
                    int d = dirOrder[i];
                    int nx = cx + Dx[d];
                    int nz = cz + Dz[d];
                    if (nx < 0 || nx >= width || nz < 0 || nz >= height) continue;

                    int nextIdx = nz * width + nx;
                    if (visited[nextIdx]) continue;

                    cells[current].Walls &= ~DirWall[d];
                    cells[nextIdx].Walls &= ~OppWall[d];
                    visited[nextIdx] = true;
                    stack.Push(nextIdx);
                    carved = true;
                    break;
                }

                if (!carved)
                {
                    stack.Pop();
                }
            }

            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = z * width + x;
                    for (int d = 0; d < 2; d++)
                    {
                        int nx = x + Dx[d];
                        int nz = z + Dz[d];
                        if (nx >= width || nz >= height) continue;

                        if ((cells[idx].Walls & DirWall[d]) != 0 && rng.NextChance(loopBraidChance))
                        {
                            int nextIdx = nz * width + nx;
                            cells[idx].Walls &= ~DirWall[d];
                            cells[nextIdx].Walls &= ~OppWall[d];
                        }
                    }
                }
            }

            int exitIdx = FindFarthestReachableCell(width, height, cells, spawnIdx, out int[] distances);
            cells[spawnIdx].Role = CellRole.SpawnRoom;
            cells[exitIdx].Role = CellRole.ExitThreshold;

            var candidateIndices = new List<int>(total);
            for (int i = 0; i < total; i++)
            {
                if (i != spawnIdx && i != exitIdx && distances[i] >= 2)
                {
                    candidateIndices.Add(i);
                }
            }

            int[] candidates = candidateIndices.ToArray();
            rng.Shuffle(candidates);

            int cursor = 0;
            int breakersToPlace = System.Math.Min(requiredBreakers, candidates.Length);
            for (int i = 0; i < breakersToPlace; i++)
            {
                cells[candidates[cursor++]].Role = CellRole.BreakerRoom;
            }

            int anomaliesToPlace = System.Math.Min(System.Math.Max(2, total / 16), candidates.Length - cursor);
            for (int i = 0; i < anomaliesToPlace; i++)
            {
                cells[candidates[cursor++]].Role = CellRole.AnomalyNode;
            }

            int closetsToPlace = System.Math.Min(System.Math.Max(3, total / 10), candidates.Length - cursor);
            for (int i = 0; i < closetsToPlace; i++)
            {
                cells[candidates[cursor++]].Role = CellRole.HidingCloset;
            }

            int pillarsToPlace = System.Math.Min(total / 8, candidates.Length - cursor);
            for (int i = 0; i < pillarsToPlace; i++)
            {
                cells[candidates[cursor++]].Role = CellRole.PillarHall;
            }

            return new SectorLayout(width, height, seed, cells, spawnIdx, exitIdx);
        }

        public static bool VerifyFullConnectivity(SectorLayout layout)
        {
            if (layout == null || layout.Cells == null || layout.Cells.Length == 0)
            {
                return false;
            }

            int total = layout.Width * layout.Height;
            var seen = new bool[total];
            var queue = new Queue<int>(total);
            seen[layout.SpawnIndex] = true;
            queue.Enqueue(layout.SpawnIndex);
            int visitedCount = 0;

            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                visitedCount++;
                SectorCell cell = layout.Cells[cur];

                for (int d = 0; d < 4; d++)
                {
                    if ((cell.Walls & DirWall[d]) != 0) continue;
                    int nx = cell.X + Dx[d];
                    int nz = cell.Z + Dz[d];
                    if (!layout.InBounds(nx, nz)) continue;

                    int nextIdx = layout.ToIndex(nx, nz);
                    if (!seen[nextIdx])
                    {
                        seen[nextIdx] = true;
                        queue.Enqueue(nextIdx);
                    }
                }
            }

            return visitedCount == total && seen[layout.ExitIndex];
        }

        private static int FindFarthestReachableCell(int width, int height, SectorCell[] cells, int startIdx, out int[] distances)
        {
            int total = width * height;
            distances = new int[total];
            for (int i = 0; i < total; i++) distances[i] = -1;

            var queue = new Queue<int>(total);
            distances[startIdx] = 0;
            queue.Enqueue(startIdx);

            int farthestIdx = startIdx;
            int maxDist = 0;

            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                int curDist = distances[cur];
                if (curDist > maxDist)
                {
                    maxDist = curDist;
                    farthestIdx = cur;
                }

                SectorCell cell = cells[cur];
                for (int d = 0; d < 4; d++)
                {
                    if ((cell.Walls & DirWall[d]) != 0) continue;
                    int nx = cell.X + Dx[d];
                    int nz = cell.Z + Dz[d];
                    if (nx < 0 || nx >= width || nz < 0 || nz >= height) continue;

                    int nextIdx = nz * width + nx;
                    if (distances[nextIdx] == -1)
                    {
                        distances[nextIdx] = curDist + 1;
                        queue.Enqueue(nextIdx);
                    }
                }
            }

            return farthestIdx;
        }
    }
}
