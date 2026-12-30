using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Backrooms.Runtime.World.A24
{
    public struct A24MaterialSet
    {
        public Material WallMat;
        public Material CarpetMat;
        public Material RoofMat;
        public Material ConcreteMat;
        public Material DoorWoodMat;
        public Material DiffuserLitMat;
        public Material DiffuserDarkMat;
        public Material SofaFabricMat;
        public Material DarkWoodMat;
        public Material AgedMetalMat;
        public Material LampShadeMat;
        public Material WetSignMat;
    }

    public sealed class A24BuiltWorldRefs
    {
        public GameObject Root;
        public Transform ExitDoorPivot;
        public Collider ExitDoorCollider;
        public Transform ExitDoorInteractTarget;
        public Renderer ExitLoneDiffuser;
        public Vector3 ExitLoneLightPos;
        public int TotalTriangles;
        public int DrawBatches;
        public int MergedWallQuads;
    }

    /// <summary>
    /// Studio-grade continuous merged mesh builder (T-109):
    /// - Zero pop-in: ENTIRE 128x128m world renders simultaneously in ~9-12 static draw calls!
    /// - Automatic winding-verified AddQuad prevents any inside-out triangles ever.
    /// - World-space seamless UVs across floors, varied ceiling heights (3.85/4.65/5.65m),
    ///   stepped coffer fascia strips, greedy-merged perimeter walls, intersecting stub baffles,
    ///   angled A24 glitch walls, off-grid columns, dropped soffits, strict 1.20x1.20m square diffusers,
    ///   concrete Exit Vestibule, and retro "Still Life" furniture vignettes (natural + wall-clipped!).
    /// </summary>
    public static class A24MeshBuilder
    {
        private const float DiffuserHalf = 0.60f; // Strict 1.20m x 1.20m 1:1 square
        private const float WallTileU = 3.0f;
        private const float WallTileV = 4.65f;
        private const float CarpetTile = 3.6f;
        private const float RoofTile = 2.4f;

        private sealed class MeshAccum
        {
            public readonly List<Vector3> verts = new List<Vector3>(4096);
            public readonly List<Vector3> norms = new List<Vector3>(4096);
            public readonly List<Vector2> uvs = new List<Vector2>(4096);
            public readonly List<int> tris = new List<int>(6144);

            public void AddQuad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 expectedNormal, Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3)
            {
                Vector3 cross = Vector3.Cross(p1 - p0, p2 - p0);
                if (Vector3.Dot(cross, expectedNormal) < 0f)
                {
                    // Swap p1 & p3 so LH outward winding strictly matches expectedNormal!
                    Vector3 tv = p1; p1 = p3; p3 = tv;
                    Vector2 tu = uv1; uv1 = uv3; uv3 = tu;
                }

                int idx = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2); verts.Add(p3);
                norms.Add(expectedNormal); norms.Add(expectedNormal); norms.Add(expectedNormal); norms.Add(expectedNormal);
                uvs.Add(uv0); uvs.Add(uv1); uvs.Add(uv2); uvs.Add(uv3);
                tris.Add(idx + 0); tris.Add(idx + 1); tris.Add(idx + 2);
                tris.Add(idx + 0); tris.Add(idx + 2); tris.Add(idx + 3);
            }

            public void AddWorldBox(Vector3 center, Vector3 size, Quaternion rot, float tileU, float tileV, bool skipTopBottom = false)
            {
                Vector3 h = size * 0.5f;
                Vector3[] lp =
                {
                    new(-h.x,-h.y, h.z), new( h.x,-h.y, h.z), new( h.x, h.y, h.z), new(-h.x, h.y, h.z), // +Z
                    new( h.x,-h.y,-h.z), new(-h.x,-h.y,-h.z), new(-h.x, h.y,-h.z), new( h.x, h.y,-h.z), // -Z
                    new( h.x,-h.y, h.z), new( h.x,-h.y,-h.z), new( h.x, h.y,-h.z), new( h.x, h.y, h.z), // +X
                    new(-h.x,-h.y,-h.z), new(-h.x,-h.y, h.z), new(-h.x, h.y, h.z), new(-h.x, h.y,-h.z), // -X
                    new(-h.x, h.y, h.z), new( h.x, h.y, h.z), new( h.x, h.y,-h.z), new(-h.x, h.y,-h.z), // +Y
                    new(-h.x,-h.y,-h.z), new( h.x,-h.y,-h.z), new( h.x,-h.y, h.z), new(-h.x,-h.y, h.z)  // -Y
                };
                Vector3[] ln = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down };
                float ux = size.x / Mathf.Max(0.1f, tileU);
                float uy = size.y / Mathf.Max(0.1f, tileV);
                float uz = size.z / Mathf.Max(0.1f, tileU);
                Vector2[] faceDim =
                {
                    new(ux, uy), new(ux, uy), new(uz, uy), new(uz, uy), new(ux, uz), new(ux, uz)
                };

                int maxFaces = skipTopBottom ? 4 : 6;
                for (int f = 0; f < maxFaces; f++)
                {
                    int o = f * 4;
                    Vector3 n = rot * ln[f];
                    Vector2 d = faceDim[f];
                    AddQuad(
                        center + rot * lp[o + 0],
                        center + rot * lp[o + 1],
                        center + rot * lp[o + 2],
                        center + rot * lp[o + 3],
                        n,
                        Vector2.zero, new Vector2(d.x, 0f), new Vector2(d.x, d.y), new Vector2(0f, d.y));
                }
            }

            public Mesh BuildMesh(string name, bool needTangents)
            {
                if (verts.Count == 0) return null;
                Mesh m = new Mesh { name = name };
                if (verts.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(verts);
                m.SetNormals(norms);
                m.SetUVs(0, uvs);
                m.SetTriangles(tris, 0, true);
                m.RecalculateBounds();
                if (needTangents) m.RecalculateTangents();
                return m;
            }
        }

        public static A24BuiltWorldRefs Build(A24WorldPlan plan, A24MaterialSet mats, Transform parent)
        {
            GameObject root = new GameObject($"A24_World_Seed_{plan.seed}_D{plan.depth}");
            if (parent != null) root.transform.SetParent(parent, false);

            GameObject colRoot = new GameObject("PhysicsColliders");
            colRoot.transform.SetParent(root.transform, false);

            MeshAccum wallAcc = new MeshAccum();
            MeshAccum carpetAcc = new MeshAccum();
            MeshAccum roofAcc = new MeshAccum();
            MeshAccum concAcc = new MeshAccum();
            MeshAccum diffLitAcc = new MeshAccum();
            MeshAccum diffDarkAcc = new MeshAccum();
            MeshAccum sofaAcc = new MeshAccum();
            MeshAccum woodAcc = new MeshAccum();
            MeshAccum metalAcc = new MeshAccum();
            MeshAccum lampAcc = new MeshAccum();
            MeshAccum signAcc = new MeshAccum();
            MeshAccum orphanDoorAcc = new MeshAccum();

            int mergedWallQuads = 0;

            // 1) Continuous unbroken floor slab (carpet) + per-cell ceiling heights + stepped coffer fascia!
            // Single floor collider spans the whole 128x128m world (Y = [-0.25..0.00]) -> zero seam snags!
            AddColliderBox(colRoot.transform, "FloorSlabCol", new Vector3(0f, -0.125f, 0f), new Vector3(A24WorldPlan.WorldSize, 0.25f, A24WorldPlan.WorldSize), Quaternion.identity);

            for (int gz = 0; gz < A24WorldPlan.GridSize; gz++)
            {
                for (int gx = 0; gx < A24WorldPlan.GridSize; gx++)
                {
                    int idx = A24WorldPlan.Idx(gx, gz);
                    if (!plan.cellOpen[idx]) continue;

                    float x0 = gx * A24WorldPlan.CellSize - A24WorldPlan.HalfWorld;
                    float z0 = gz * A24WorldPlan.CellSize - A24WorldPlan.HalfWorld;
                    float x1 = x0 + A24WorldPlan.CellSize;
                    float z1 = z0 + A24WorldPlan.CellSize;
                    float cy = plan.cellCeilY[idx];

                    // Floor quad (concrete inside Exit Vestibule, continuous Liminality carpet everywhere else!)
                    MeshAccum fTarget = plan.cellConcrete[idx] ? concAcc : carpetAcc;
                    float fScale = plan.cellConcrete[idx] ? 3.0f : CarpetTile;
                    fTarget.AddQuad(
                        new Vector3(x0, 0f, z1), new Vector3(x1, 0f, z1), new Vector3(x1, 0f, z0), new Vector3(x0, 0f, z0),
                        Vector3.up,
                        new Vector2(x0 / fScale, z1 / fScale), new Vector2(x1 / fScale, z1 / fScale),
                        new Vector2(x1 / fScale, z0 / fScale), new Vector2(x0 / fScale, z0 / fScale));

                    // Ceiling quad at cell's height (world-space UVs -> zero tile resets across rooms!)
                    roofAcc.AddQuad(
                        new Vector3(x0, cy, z0), new Vector3(x1, cy, z0), new Vector3(x1, cy, z1), new Vector3(x0, cy, z1),
                        Vector3.down,
                        new Vector2(x0 / RoofTile, z0 / RoofTile), new Vector2(x1 / RoofTile, z0 / RoofTile),
                        new Vector2(x1 / RoofTile, z1 / RoofTile), new Vector2(x0 / RoofTile, z1 / RoofTile));

                    // Vertical coffer fascia walls wherever neighbor open cell has a LOWER ceiling!
                    TryAddCeilingStepWall(plan, wallAcc, gx, gz, gx, gz + 1, x0, z1, x1, z1, Vector3.back, cy);
                    TryAddCeilingStepWall(plan, wallAcc, gx, gz, gx, gz - 1, x1, z0, x0, z0, Vector3.forward, cy);
                    TryAddCeilingStepWall(plan, wallAcc, gx, gz, gx + 1, gz, x1, z1, x1, z0, Vector3.left, cy);
                    TryAddCeilingStepWall(plan, wallAcc, gx, gz, gx - 1, gz, x0, z0, x0, z1, Vector3.right, cy);
                }
            }

            // 2) Greedy-merged structural wall faces + merged solid wall colliders!
            mergedWallQuads += BuildMergedBoundaryWallsAndColliders(plan, wallAcc, concAcc, colRoot.transform);

            // 3) Interior thin baffles, angled A24 glitch walls, off-grid columns, and dropped soffits
            for (int i = 0; i < plan.interiorBaffles.Count; i++)
            {
                A24WallSegment ws = plan.interiorBaffles[i];
                Quaternion rot = Quaternion.Euler(0f, ws.yawDeg, 0f);
                Vector3 center = new Vector3(ws.center.x, ws.height * 0.5f, ws.center.y);
                Vector3 size = new Vector3(ws.length, ws.height, ws.thickness);
                (ws.isConcrete ? concAcc : wallAcc).AddWorldBox(center, size, rot, WallTileU, WallTileV, true);
                AddColliderBox(colRoot.transform, $"Baffle_{i}", center, size, rot);
            }

            for (int i = 0; i < plan.pillars.Count; i++)
            {
                A24PillarSpec p = plan.pillars[i];
                Quaternion rot = Quaternion.Euler(0f, p.yawDeg, 0f);
                Vector3 center = new Vector3(p.center.x, p.height * 0.5f, p.center.y);
                Vector3 size = new Vector3(p.sizeX, p.height, p.sizeZ);
                wallAcc.AddWorldBox(center, size, rot, WallTileU, WallTileV, true);
                AddColliderBox(colRoot.transform, $"Pillar_{i}", center, size, rot);
            }

            for (int i = 0; i < plan.soffits.Count; i++)
            {
                A24SoffitBeam s = plan.soffits[i];
                float h = Mathf.Max(0.25f, s.topY - s.bottomY);
                Vector3 center = new Vector3(s.center.x, s.bottomY + h * 0.5f, s.center.y);
                Vector3 size = new Vector3(s.sizeX, h, s.sizeZ);
                wallAcc.AddWorldBox(center, size, Quaternion.identity, WallTileU, WallTileV, false);
            }

            // 4) Strict 1.20x1.20m flush square ceiling diffusers (all static in 1 draw call; lone exit separate!)
            Renderer exitLoneRenderer = null;
            Vector3 exitLonePos = plan.exitDoorWorldPos + Vector3.up * 4.55f;
            for (int i = 0; i < plan.lights.Count; i++)
            {
                A24LightSpec lt = plan.lights[i];
                Vector3 p = lt.position;
                float qy = p.y - 0.008f;

                if (lt.isExitLoneLight)
                {
                    exitLonePos = new Vector3(p.x, p.y - 0.12f, p.z);
                    exitLoneRenderer = CreateSingleDiffuser(root.transform, "ExitLoneSquareDiffuser", new Vector3(p.x, qy, p.z), mats.DiffuserLitMat);
                }
                else
                {
                    MeshAccum target = lt.isLit ? diffLitAcc : diffDarkAcc;
                    target.AddQuad(
                        new Vector3(p.x - DiffuserHalf, qy, p.z - DiffuserHalf),
                        new Vector3(p.x + DiffuserHalf, qy, p.z - DiffuserHalf),
                        new Vector3(p.x + DiffuserHalf, qy, p.z + DiffuserHalf),
                        new Vector3(p.x - DiffuserHalf, qy, p.z + DiffuserHalf),
                        Vector3.down,
                        Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
                }
            }

            // 5) Concrete Exit Vestibule frame + hinged Old_white_wooden_door!
            Quaternion doorRot = Quaternion.Euler(0f, plan.exitDoorYawDeg, 0f);
            Vector3 doorFrameCenter = plan.exitDoorWorldPos;
            concAcc.AddWorldBox(doorFrameCenter + doorRot * new Vector3(-0.92f, 2.325f, 0f), new Vector3(0.48f, 4.65f, 0.36f), doorRot, 2.5f, 4.65f);
            concAcc.AddWorldBox(doorFrameCenter + doorRot * new Vector3(0.92f, 2.325f, 0f), new Vector3(0.48f, 4.65f, 0.36f), doorRot, 2.5f, 4.65f);
            concAcc.AddWorldBox(doorFrameCenter + doorRot * new Vector3(0f, 3.515f, 0f), new Vector3(1.40f, 2.27f, 0.36f), doorRot, 2.5f, 4.65f);
            AddColliderBox(colRoot.transform, "ExitFrameL", doorFrameCenter + doorRot * new Vector3(-0.92f, 2.325f, 0f), new Vector3(0.48f, 4.65f, 0.36f), doorRot);
            AddColliderBox(colRoot.transform, "ExitFrameR", doorFrameCenter + doorRot * new Vector3(0.92f, 2.325f, 0f), new Vector3(0.48f, 4.65f, 0.36f), doorRot);

            GameObject pivot = new GameObject("ExitDoorPivot");
            pivot.transform.SetParent(root.transform, false);
            pivot.transform.position = doorFrameCenter + doorRot * new Vector3(-0.68f, 0f, 0f);
            pivot.transform.rotation = doorRot;

            MeshAccum leafAcc = new MeshAccum();
            leafAcc.AddWorldBox(new Vector3(0.68f, 1.19f, 0f), new Vector3(1.36f, 2.38f, 0.11f), Quaternion.identity, 1.36f, 2.38f);
            GameObject leafGo = EmitMeshObject(pivot.transform, "OldWhiteWoodenDoor", leafAcc.BuildMesh("ExitDoorLeaf", true), mats.DoorWoodMat, ShadowCastingMode.Off);
            BoxCollider doorCol = leafGo.AddComponent<BoxCollider>();

            // 6) Scatter A24 "Still Life" retro furniture (natural + wall-clipped anomalies!)
            for (int i = 0; i < plan.props.Count; i++)
            {
                AddStillLifeProp(plan.props[i], sofaAcc, woodAcc, metalAcc, lampAcc, signAcc, orphanDoorAcc, colRoot.transform, i);
            }

            // Emit minimal draw-call merged static renderers
            int totalTris = 0;
            int batches = 0;
            EmitBatch(root.transform, "World_Walls", wallAcc, mats.WallMat, true, ref totalTris, ref batches);
            EmitBatch(root.transform, "World_Carpet", carpetAcc, mats.CarpetMat, true, ref totalTris, ref batches);
            EmitBatch(root.transform, "World_Ceiling", roofAcc, mats.RoofMat, true, ref totalTris, ref batches);
            EmitBatch(root.transform, "World_Concrete", concAcc, mats.ConcreteMat, true, ref totalTris, ref batches);
            EmitBatch(root.transform, "World_DiffusersLit", diffLitAcc, mats.DiffuserLitMat, false, ref totalTris, ref batches);
            EmitBatch(root.transform, "World_DiffusersDark", diffDarkAcc, mats.DiffuserDarkMat, false, ref totalTris, ref batches);
            EmitBatch(root.transform, "Props_Sofas", sofaAcc, mats.SofaFabricMat, true, ref totalTris, ref batches);
            EmitBatch(root.transform, "Props_Wood", woodAcc, mats.DarkWoodMat, true, ref totalTris, ref batches);
            EmitBatch(root.transform, "Props_Metal", metalAcc, mats.AgedMetalMat, true, ref totalTris, ref batches);
            EmitBatch(root.transform, "Props_LampShades", lampAcc, mats.LampShadeMat, true, ref totalTris, ref batches);
            EmitBatch(root.transform, "Props_WetSigns", signAcc, mats.WetSignMat, true, ref totalTris, ref batches);
            EmitBatch(root.transform, "Props_OrphanDoors", orphanDoorAcc, mats.DoorWoodMat, true, ref totalTris, ref batches);

            totalTris += leafAcc.tris.Count / 3;
            batches += (exitLoneRenderer != null ? 2 : 1);

            return new A24BuiltWorldRefs
            {
                Root = root,
                ExitDoorPivot = pivot.transform,
                ExitDoorCollider = doorCol,
                ExitDoorInteractTarget = leafGo.transform,
                ExitLoneDiffuser = exitLoneRenderer,
                ExitLoneLightPos = exitLonePos,
                TotalTriangles = totalTris,
                DrawBatches = batches,
                MergedWallQuads = mergedWallQuads
            };
        }

        private static void TryAddCeilingStepWall(A24WorldPlan plan, MeshAccum wallAcc, int gx, int gz, int nx, int nz, float x0, float z0, float x1, float z1, Vector3 inwardNormal, float myY)
        {
            if (!plan.IsOpen(nx, nz)) return;
            float nY = plan.cellCeilY[A24WorldPlan.Idx(nx, nz)];
            if (myY <= nY + 0.05f) return;

            float span = Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(z1 - z0));
            wallAcc.AddQuad(
                new Vector3(x0, nY, z0), new Vector3(x1, nY, z1),
                new Vector3(x1, myY, z1), new Vector3(x0, myY, z0),
                inwardNormal,
                new Vector2(0f, nY / WallTileV), new Vector2(span / WallTileU, nY / WallTileV),
                new Vector2(span / WallTileU, myY / WallTileV), new Vector2(0f, myY / WallTileV));
        }

        private static int BuildMergedBoundaryWallsAndColliders(A24WorldPlan plan, MeshAccum wallAcc, MeshAccum concAcc, Transform colParent)
        {
            int quads = 0;
            const int N = A24WorldPlan.GridSize;
            const float cs = A24WorldPlan.CellSize;
            const float hw = A24WorldPlan.HalfWorld;

            // Merge horizontal wall faces along Z boundaries (faces pointing +Z or -Z)
            for (int gz = 0; gz < N; gz++)
            {
                for (int dir = 0; dir < 2; dir++) // 0 = north face of open cell (+Z solid), 1 = south face (-Z solid)
                {
                    int dz = dir == 0 ? 1 : -1;
                    Vector3 faceNormal = dir == 0 ? Vector3.back : Vector3.forward;
                    float zPlane = (dir == 0 ? gz + 1 : gz) * cs - hw;

                    int gx = 0;
                    while (gx < N)
                    {
                        if (!NeedsFace(plan, gx, gz, gx, gz + dz)) { gx++; continue; }
                        int start = gx;
                        int idx0 = A24WorldPlan.Idx(gx, gz);
                        float h = plan.cellCeilY[idx0];
                        bool isConc = plan.cellConcrete[idx0];
                        while (gx + 1 < N && NeedsFace(plan, gx + 1, gz, gx + 1, gz + dz) &&
                               Mathf.Abs(plan.cellCeilY[A24WorldPlan.Idx(gx + 1, gz)] - h) < 0.02f &&
                               plan.cellConcrete[A24WorldPlan.Idx(gx + 1, gz)] == isConc)
                            gx++;

                        float xA = start * cs - hw;
                        float xB = (gx + 1) * cs - hw;
                        float uSpan = (xB - xA) / WallTileU;
                        float vSpan = h / WallTileV;
                        MeshAccum t = isConc ? concAcc : wallAcc;

                        if (dir == 0)
                            t.AddQuad(new Vector3(xA, 0f, zPlane), new Vector3(xB, 0f, zPlane), new Vector3(xB, h, zPlane), new Vector3(xA, h, zPlane), faceNormal, new Vector2(0, 0), new Vector2(uSpan, 0), new Vector2(uSpan, vSpan), new Vector2(0, vSpan));
                        else
                            t.AddQuad(new Vector3(xB, 0f, zPlane), new Vector3(xA, 0f, zPlane), new Vector3(xA, h, zPlane), new Vector3(xB, h, zPlane), faceNormal, new Vector2(0, 0), new Vector2(uSpan, 0), new Vector2(uSpan, vSpan), new Vector2(0, vSpan));

                        quads++;
                        gx++;
                    }
                }
            }

            // Merge vertical wall faces along X boundaries (faces pointing +X or -X)
            for (int gx = 0; gx < N; gx++)
            {
                for (int dir = 0; dir < 2; dir++) // 0 = east face (+X solid), 1 = west face (-X solid)
                {
                    int dx = dir == 0 ? 1 : -1;
                    Vector3 faceNormal = dir == 0 ? Vector3.left : Vector3.right;
                    float xPlane = (dir == 0 ? gx + 1 : gx) * cs - hw;

                    int gz = 0;
                    while (gz < N)
                    {
                        if (!NeedsFace(plan, gx, gz, gx + dx, gz)) { gz++; continue; }
                        int start = gz;
                        int idx0 = A24WorldPlan.Idx(gx, gz);
                        float h = plan.cellCeilY[idx0];
                        bool isConc = plan.cellConcrete[idx0];
                        while (gz + 1 < N && NeedsFace(plan, gx, gz + 1, gx + dx, gz + 1) &&
                               Mathf.Abs(plan.cellCeilY[A24WorldPlan.Idx(gx, gz + 1)] - h) < 0.02f &&
                               plan.cellConcrete[A24WorldPlan.Idx(gx, gz + 1)] == isConc)
                            gz++;

                        float zA = start * cs - hw;
                        float zB = (gz + 1) * cs - hw;
                        float uSpan = (zB - zA) / WallTileU;
                        float vSpan = h / WallTileV;
                        MeshAccum t = isConc ? concAcc : wallAcc;

                        if (dir == 0)
                            t.AddQuad(new Vector3(xPlane, 0f, zB), new Vector3(xPlane, 0f, zA), new Vector3(xPlane, h, zA), new Vector3(xPlane, h, zB), faceNormal, new Vector2(0, 0), new Vector2(uSpan, 0), new Vector2(uSpan, vSpan), new Vector2(0, vSpan));
                        else
                            t.AddQuad(new Vector3(xPlane, 0f, zA), new Vector3(xPlane, 0f, zB), new Vector3(xPlane, h, zB), new Vector3(xPlane, h, zA), faceNormal, new Vector2(0, 0), new Vector2(uSpan, 0), new Vector2(uSpan, vSpan), new Vector2(0, vSpan));

                        quads++;
                        gz++;
                    }
                }
            }

            // Merge solid wall cells into horizontal BoxColliders along X (super fast PhysX + NavMesh!)
            int colCount = 0;
            for (int gz = 0; gz < N; gz++)
            {
                int gx = 0;
                while (gx < N)
                {
                    if (plan.cellOpen[A24WorldPlan.Idx(gx, gz)]) { gx++; continue; }
                    // Only emit colliders for solid spans touching at least one open cell (skips deep interior void!)
                    int start = gx;
                    bool touchesOpen = false;
                    while (gx < N && !plan.cellOpen[A24WorldPlan.Idx(gx, gz)])
                    {
                        if (!touchesOpen && (plan.IsOpen(gx - 1, gz) || plan.IsOpen(gx + 1, gz) || plan.IsOpen(gx, gz - 1) || plan.IsOpen(gx, gz + 1)))
                            touchesOpen = true;
                        gx++;
                    }
                    if (touchesOpen)
                    {
                        float xA = start * cs - hw;
                        float xB = gx * cs - hw;
                        float zCenter = (gz + 0.5f) * cs - hw;
                        AddColliderBox(colParent, $"SolidWall_{colCount++}", new Vector3((xA + xB) * 0.5f, 2.85f, zCenter), new Vector3(xB - xA, 5.70f, cs), Quaternion.identity);
                    }
                }
            }

            return quads;
        }

        private static bool NeedsFace(A24WorldPlan plan, int ox, int oz, int sx, int sz)
        {
            return plan.IsOpen(ox, oz) && !plan.IsOpen(sx, sz);
        }

        private static void AddStillLifeProp(A24PropSpec p, MeshAccum sofaAcc, MeshAccum woodAcc, MeshAccum metalAcc, MeshAccum lampAcc, MeshAccum signAcc, MeshAccum orphanDoorAcc, Transform colParent, int idx)
        {
            Quaternion rot = Quaternion.Euler(0f, p.yawDeg, 0f);
            Vector3 b = p.position;
            float s = p.scale;

            switch (p.kind)
            {
                case A24PropKind.Sofa:
                    // Vintage 3-seat living room sofa (seat + back + 2 arms + 4 wooden legs!)
                    sofaAcc.AddWorldBox(b + rot * new Vector3(0f, 0.34f * s, 0.04f * s), new Vector3(2.05f * s, 0.28f * s, 0.82f * s), rot, 1.4f, 1.0f);
                    sofaAcc.AddWorldBox(b + rot * new Vector3(0f, 0.68f * s, -0.32f * s), new Vector3(2.05f * s, 0.62f * s, 0.24f * s), rot, 1.4f, 1.0f);
                    sofaAcc.AddWorldBox(b + rot * new Vector3(-0.96f * s, 0.50f * s, 0.02f * s), new Vector3(0.22f * s, 0.44f * s, 0.86f * s), rot, 1.0f, 1.0f);
                    sofaAcc.AddWorldBox(b + rot * new Vector3(0.96f * s, 0.50f * s, 0.02f * s), new Vector3(0.22f * s, 0.44f * s, 0.86f * s), rot, 1.0f, 1.0f);
                    woodAcc.AddWorldBox(b + rot * new Vector3(-0.88f * s, 0.10f * s, 0.30f * s), new Vector3(0.10f * s, 0.20f * s, 0.10f * s), rot, 0.5f, 0.5f);
                    woodAcc.AddWorldBox(b + rot * new Vector3(0.88f * s, 0.10f * s, 0.30f * s), new Vector3(0.10f * s, 0.20f * s, 0.10f * s), rot, 0.5f, 0.5f);
                    woodAcc.AddWorldBox(b + rot * new Vector3(-0.88f * s, 0.10f * s, -0.30f * s), new Vector3(0.10f * s, 0.20f * s, 0.10f * s), rot, 0.5f, 0.5f);
                    woodAcc.AddWorldBox(b + rot * new Vector3(0.88f * s, 0.10f * s, -0.30f * s), new Vector3(0.10f * s, 0.20f * s, 0.10f * s), rot, 0.5f, 0.5f);
                    if (p.addCollider) AddColliderBox(colParent, $"Prop_Sofa_{idx}", b + rot * new Vector3(0f, 0.46f * s, 0f), new Vector3(2.0f * s, 0.92f * s, 0.82f * s), rot);
                    break;

                case A24PropKind.Armchair:
                    sofaAcc.AddWorldBox(b + rot * new Vector3(0f, 0.34f * s, 0.04f * s), new Vector3(0.86f * s, 0.26f * s, 0.78f * s), rot, 1.0f, 1.0f);
                    sofaAcc.AddWorldBox(b + rot * new Vector3(0f, 0.68f * s, -0.30f * s), new Vector3(0.86f * s, 0.62f * s, 0.22f * s), rot, 1.0f, 1.0f);
                    sofaAcc.AddWorldBox(b + rot * new Vector3(-0.38f * s, 0.50f * s, 0.02f * s), new Vector3(0.16f * s, 0.40f * s, 0.80f * s), rot, 1.0f, 1.0f);
                    sofaAcc.AddWorldBox(b + rot * new Vector3(0.38f * s, 0.50f * s, 0.02f * s), new Vector3(0.16f * s, 0.40f * s, 0.80f * s), rot, 1.0f, 1.0f);
                    if (p.addCollider) AddColliderBox(colParent, $"Prop_Chair_{idx}", b + rot * new Vector3(0f, 0.46f * s, 0f), new Vector3(0.88f * s, 0.92f * s, 0.80f * s), rot);
                    break;

                case A24PropKind.OfficeDesk:
                    woodAcc.AddWorldBox(b + rot * new Vector3(0f, 0.75f * s, 0f), new Vector3(1.55f * s, 0.07f * s, 0.76f * s), rot, 1.5f, 1.0f);
                    woodAcc.AddWorldBox(b + rot * new Vector3(-0.56f * s, 0.36f * s, 0f), new Vector3(0.36f * s, 0.72f * s, 0.68f * s), rot, 1.0f, 1.0f);
                    metalAcc.AddWorldBox(b + rot * new Vector3(0.68f * s, 0.36f * s, 0.28f * s), new Vector3(0.06f * s, 0.72f * s, 0.06f * s), rot, 0.5f, 1.0f);
                    metalAcc.AddWorldBox(b + rot * new Vector3(0.68f * s, 0.36f * s, -0.28f * s), new Vector3(0.06f * s, 0.72f * s, 0.06f * s), rot, 0.5f, 1.0f);
                    if (p.addCollider) AddColliderBox(colParent, $"Prop_Desk_{idx}", b + rot * new Vector3(0f, 0.40f * s, 0f), new Vector3(1.55f * s, 0.80f * s, 0.76f * s), rot);
                    break;

                case A24PropKind.FloorLamp:
                    metalAcc.AddWorldBox(b + new Vector3(0f, 0.03f * s, 0f), new Vector3(0.34f * s, 0.06f * s, 0.34f * s), rot, 0.5f, 0.5f);
                    metalAcc.AddWorldBox(b + new Vector3(0f, 0.86f * s, 0f), new Vector3(0.045f * s, 1.62f * s, 0.045f * s), rot, 0.2f, 1.5f);
                    lampAcc.AddWorldBox(b + new Vector3(0f, 1.68f * s, 0f), new Vector3(0.38f * s, 0.32f * s, 0.38f * s), rot, 1.0f, 1.0f);
                    break;

                case A24PropKind.FilingCabinet:
                    metalAcc.AddWorldBox(b + rot * new Vector3(0f, 0.68f * s, 0f), new Vector3(0.46f * s, 1.36f * s, 0.66f * s), rot, 1.0f, 1.4f);
                    metalAcc.AddWorldBox(b + rot * new Vector3(0f, 1.04f * s, 0.34f * s), new Vector3(0.18f * s, 0.04f * s, 0.04f * s), rot, 0.5f, 0.5f);
                    metalAcc.AddWorldBox(b + rot * new Vector3(0f, 0.54f * s, 0.34f * s), new Vector3(0.18f * s, 0.04f * s, 0.04f * s), rot, 0.5f, 0.5f);
                    if (p.addCollider) AddColliderBox(colParent, $"Prop_Cab_{idx}", b + rot * new Vector3(0f, 0.68f * s, 0f), new Vector3(0.46f * s, 1.36f * s, 0.66f * s), rot);
                    break;

                case A24PropKind.VcrUnit:
                    woodAcc.AddWorldBox(b + rot * new Vector3(0f, 0.26f * s, 0f), new Vector3(0.68f * s, 0.52f * s, 0.48f * s), rot, 1.0f, 1.0f);
                    metalAcc.AddWorldBox(b + rot * new Vector3(0f, 0.72f * s, 0f), new Vector3(0.52f * s, 0.42f * s, 0.44f * s), rot, 1.0f, 1.0f);
                    break;

                case A24PropKind.WetFloorSign:
                    Quaternion leanA = rot * Quaternion.Euler(14f, 0f, 0f);
                    Quaternion leanB = rot * Quaternion.Euler(-14f, 0f, 0f);
                    signAcc.AddWorldBox(b + rot * new Vector3(0f, 0.30f * s, -0.09f * s), new Vector3(0.32f * s, 0.62f * s, 0.025f * s), leanA, 1.0f, 1.0f);
                    signAcc.AddWorldBox(b + rot * new Vector3(0f, 0.30f * s, 0.09f * s), new Vector3(0.32f * s, 0.62f * s, 0.025f * s), leanB, 1.0f, 1.0f);
                    break;

                case A24PropKind.OrphanDoor:
                    // Uncanny white wooden door embedded flush in a solid yellow wall leading nowhere!
                    orphanDoorAcc.AddWorldBox(b + rot * new Vector3(0f, 1.15f, 0f), new Vector3(1.18f, 2.30f, 0.14f), rot, 1.18f, 2.30f);
                    break;
            }
        }

        private static Renderer CreateSingleDiffuser(Transform parent, string name, Vector3 pos, Material mat)
        {
            MeshAccum q = new MeshAccum();
            q.AddQuad(
                new Vector3(-DiffuserHalf, 0f, -DiffuserHalf),
                new Vector3(DiffuserHalf, 0f, -DiffuserHalf),
                new Vector3(DiffuserHalf, 0f, DiffuserHalf),
                new Vector3(-DiffuserHalf, 0f, DiffuserHalf),
                Vector3.down,
                Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
            GameObject go = EmitMeshObject(parent, name, q.BuildMesh(name + "_Mesh", false), mat, ShadowCastingMode.Off);
            go.transform.position = pos;
            return go.GetComponent<Renderer>();
        }

        private static void EmitBatch(Transform parent, string name, MeshAccum acc, Material mat, bool needTangents, ref int totalTris, ref int batches)
        {
            if (acc.tris.Count == 0 || mat == null) return;
            Mesh m = acc.BuildMesh(name + "_Mesh", needTangents);
            EmitMeshObject(parent, name, m, mat, ShadowCastingMode.Off);
            totalTris += acc.tris.Count / 3;
            batches++;
        }

        private static GameObject EmitMeshObject(Transform parent, string name, Mesh mesh, Material mat, ShadowCastingMode shadows)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = shadows;
            mr.receiveShadows = false;
            return go;
        }

        private static void AddColliderBox(Transform parent, string name, Vector3 center, Vector3 size, Quaternion rot)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.transform.rotation = rot;
            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.size = size;
        }
    }
}
