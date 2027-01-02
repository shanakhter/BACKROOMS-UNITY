using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Backrooms.Runtime.World.A24
{
    /// <summary>
    /// R4: Builds 1 static camera-aligned dust mote mesh (12 motes per lit A24LightSpec,
    /// capped at 700 quads = 1 draw call) drifting softly under fluorescent ceiling fixtures.
    /// </summary>
    public static class A24DustMotesBuilder
    {
        public const int MotesPerLitFixture = 12;
        public const int MaxMoteQuads = 700;

        private static readonly Vector2 CornerBL = new Vector2(-0.5f, -0.5f);
        private static readonly Vector2 CornerBR = new Vector2(0.5f, -0.5f);
        private static readonly Vector2 CornerTR = new Vector2(0.5f, 0.5f);
        private static readonly Vector2 CornerTL = new Vector2(-0.5f, 0.5f);

        public static GameObject Build(A24WorldPlan plan, Shader dustShader, Transform parent)
        {
            if (plan == null || plan.lights == null || plan.lights.Count == 0)
                return null;

            Shader sh = dustShader != null ? dustShader : Shader.Find("Unlisted/DustMotes");
            if (sh == null)
                return null;

            int estimatedQuads = Mathf.Min(MaxMoteQuads, plan.lights.Count * MotesPerLitFixture);
            List<Vector3> verts = new List<Vector3>(estimatedQuads * 4);
            List<Vector2> uv0 = new List<Vector2>(estimatedQuads * 4);
            List<Vector3> uv1 = new List<Vector3>(estimatedQuads * 4);
            List<Color> colors = new List<Color>(estimatedQuads * 4);
            List<int> tris = new List<int>(estimatedQuads * 6);

            SplitMix64Rng rng = new SplitMix64Rng(plan.seed ^ 0x51A7B3D);
            Color warmBase = new Color(1.0f, 0.96f, 0.84f, 1.0f);

            int quadCount = 0;
            for (int i = 0; i < plan.lights.Count && quadCount < MaxMoteQuads; i++)
            {
                A24LightSpec lt = plan.lights[i];
                if (!lt.isLit) continue;

                float ceilY = lt.position.y;
                float minY = Mathf.Max(0.25f, ceilY - 2.15f);
                float maxY = Mathf.Max(minY + 0.05f, ceilY - 0.18f);
                float isExit = lt.isExitLoneLight ? 1.0f : 0.0f;

                for (int m = 0; m < MotesPerLitFixture && quadCount < MaxMoteQuads; m++)
                {
                    float ox = rng.Range(-0.52f, 0.52f);
                    float oz = rng.Range(-0.52f, 0.52f);
                    float oy = rng.Range(minY, maxY);

                    Vector3 center = new Vector3(lt.position.x + ox, oy, lt.position.z + oz);
                    float phase = rng.Next01();
                    float sizeMeters = rng.Range(0.018f, 0.036f);
                    Vector3 moteData = new Vector3(phase, sizeMeters, isExit);

                    Color tint = Color.Lerp(lt.color, warmBase, 0.35f);
                    tint.a = rng.Range(0.60f, 1.0f);

                    int baseIdx = verts.Count;
                    verts.Add(center);
                    verts.Add(center);
                    verts.Add(center);
                    verts.Add(center);

                    uv0.Add(CornerBL);
                    uv0.Add(CornerBR);
                    uv0.Add(CornerTR);
                    uv0.Add(CornerTL);

                    uv1.Add(moteData);
                    uv1.Add(moteData);
                    uv1.Add(moteData);
                    uv1.Add(moteData);

                    colors.Add(tint);
                    colors.Add(tint);
                    colors.Add(tint);
                    colors.Add(tint);

                    tris.Add(baseIdx + 0);
                    tris.Add(baseIdx + 1);
                    tris.Add(baseIdx + 2);
                    tris.Add(baseIdx + 0);
                    tris.Add(baseIdx + 2);
                    tris.Add(baseIdx + 3);

                    quadCount++;
                }
            }

            if (quadCount == 0)
                return null;

            Mesh mesh = new Mesh { name = $"A24_DustMotes_Mesh_{plan.seed}" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateBounds();
            Bounds b = mesh.bounds;
            b.Expand(new Vector3(0.50f, 0.50f, 0.50f)); // +0.25m on all 6 faces
            mesh.bounds = b;

            Material mat = new Material(sh) { name = "M_A24_DustMotes_Runtime" };
            mat.SetFloat("_BaseAlpha", 0.22f);

            GameObject go = new GameObject("A24_DustMotes");
            if (parent != null) go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

            return go;
        }

        public static GameObject BuildFromPoints(IReadOnlyList<Vector3> lightPositions, int seed, Shader dustShader, Transform parent, Vector3 exitLonePos)
        {
            if (lightPositions == null || lightPositions.Count == 0)
                return null;

            Shader sh = dustShader != null ? dustShader : Shader.Find("Unlisted/DustMotes");
            if (sh == null)
                return null;

            int estimatedQuads = Mathf.Min(MaxMoteQuads, lightPositions.Count * MotesPerLitFixture);
            List<Vector3> verts = new List<Vector3>(estimatedQuads * 4);
            List<Vector2> uv0 = new List<Vector2>(estimatedQuads * 4);
            List<Vector3> uv1 = new List<Vector3>(estimatedQuads * 4);
            List<Color> colors = new List<Color>(estimatedQuads * 4);
            List<int> tris = new List<int>(estimatedQuads * 6);

            SplitMix64Rng rng = new SplitMix64Rng(seed ^ 0x51A7B3D);
            Color warmBase = new Color(1.0f, 0.96f, 0.84f, 1.0f);

            int quadCount = 0;
            for (int i = 0; i < lightPositions.Count && quadCount < MaxMoteQuads; i++)
            {
                Vector3 lp = lightPositions[i];
                float ceilY = lp.y;
                float minY = Mathf.Max(0.25f, ceilY - 2.15f);
                float maxY = Mathf.Max(minY + 0.05f, ceilY - 0.18f);
                float dx = lp.x - exitLonePos.x;
                float dz = lp.z - exitLonePos.z;
                float isExit = (dx * dx + dz * dz) <= 16.0f ? 1.0f : 0.0f;

                for (int m = 0; m < MotesPerLitFixture && quadCount < MaxMoteQuads; m++)
                {
                    Vector3 center = new Vector3(lp.x + rng.Range(-0.55f, 0.55f), rng.Range(minY, maxY), lp.z + rng.Range(-0.55f, 0.55f));
                    Vector3 moteData = new Vector3(rng.Next01(), rng.Range(0.018f, 0.036f), isExit);
                    Color tint = warmBase;
                    tint.a = rng.Range(0.55f, 1.0f);

                    int baseIdx = verts.Count;
                    verts.Add(center); verts.Add(center); verts.Add(center); verts.Add(center);
                    uv0.Add(CornerBL); uv0.Add(CornerBR); uv0.Add(CornerTR); uv0.Add(CornerTL);
                    uv1.Add(moteData); uv1.Add(moteData); uv1.Add(moteData); uv1.Add(moteData);
                    colors.Add(tint); colors.Add(tint); colors.Add(tint); colors.Add(tint);
                    tris.Add(baseIdx + 0); tris.Add(baseIdx + 1); tris.Add(baseIdx + 2);
                    tris.Add(baseIdx + 0); tris.Add(baseIdx + 2); tris.Add(baseIdx + 3);
                    quadCount++;
                }
            }

            if (quadCount == 0)
                return null;

            Mesh mesh = new Mesh { name = $"EB_DustMotes_Mesh_{seed}" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateBounds();
            Bounds b = mesh.bounds;
            b.Expand(new Vector3(0.50f, 0.50f, 0.50f));
            mesh.bounds = b;

            Material mat = new Material(sh) { name = "M_EB_DustMotes_Runtime" };
            mat.SetFloat("_BaseAlpha", 0.22f);

            GameObject go = new GameObject("EB_DustMotes");
            if (parent != null) go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return go;
        }
    }
}
