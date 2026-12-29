using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Backrooms.Runtime.Level0;
using Material = UnityEngine.Material;
using Object = UnityEngine.Object;

namespace Backrooms.Editor
{
    /// <summary>
    /// T-106 original 5-zone 26x20 Level 0 Map Builder + Uncompressed Baked Lightmaps:
    /// - Builds the verbatim 26x20 ASCII blueprint (cell=3.0m, 78x60m, ceiling=3.416m).
    /// - Reuses calibrated Liminality textures from Assets/LiminalityPort/Textures/.
    /// - Generates crisp procedural storytelling textures under Assets/Generated/UnlistedL0/Textures/.
    /// - Places all 15 Hero Micro-Details once each, C1..C5 chalk checkpoints, Logs 1..3,
    ///   8-switch breaker panel (B1..B8), doors D/G/b/M/X/E/P, 4-flight stairwell (0 -> -13.6m),
    ///   and Level 1 threshold with 2 dynamic sodium lamps.
    /// - Forces 1:1 Liminality RenderSettings (ambient=0, fog=OFF, reflectionIntensity=0),
    ///   omnidirectional Baked Point lights, non-overlapping UV2s, and LightmapCompression.None
    ///   + FilterType.ATrous + DenoiserType.None + indirectScale=0.1f + AO=false + 256 indirect spp.
    /// </summary>
    public static class UnlistedLevel0MapBuilder
    {
        public const float CellSize = 3.0f;
        public const float CeilingHeight = 3.416f;
        public const float WallThickness = 0.30f;
        public const float PillarSize = 1.0f;

        private const string GenRoot = "Assets/Generated/UnlistedL0";
        private const string GenTexDir = GenRoot + "/Textures";
        private const string GenMatDir = GenRoot + "/Materials";
        private const string GenMeshDir = GenRoot + "/Meshes";
        private const string LightSettingsPath = GenRoot + "/UnlistedL0_LightingSettings.lighting";

        // Verbatim 26x20 ASCII Map (index 0 = Z=00 South, index 19 = Z=19 North; North=+Z, East=+X)
        public static readonly string[] BlueprintRowsSouthToNorth =
        {
            "##########################", // Z=00
            "##E#######################", // Z=01
            "#.S...#...#..#...#...#####", // Z=02
            "#..O.O....#..#...#...#####", // Z=03
            "#.....#...#..#...#...#####", // Z=04
            "##.#.######.###.###.#.####", // Z=05
            "#..#......#.............##", // Z=06
            "#..######...###.#######P##", // Z=07
            "#..###########..O..####..#", // Z=08
            "##############.....#####.#", // Z=09
            "######################...#", // Z=10
            "#..#....#....#.........###", // Z=11
            "#..#....D....###.####.####", // Z=12
            "#..#.O..#.O....#.......###", // Z=13
            "#.vM....G....#...O..O..###", // Z=14
            "#..#....#....##........###", // Z=15
            "#.X#....b....###.......###", // Z=16
            "#...######################", // Z=17
            "#...######################", // Z=18
            "##########################"  // Z=19
        };

        public struct BuildResultStats
        {
            public Vector3 SpawnPos;
            public Quaternion SpawnRot;
            public int ObjectsPlaced;
            public int StaticRenderers;
            public int MaterialsBuilt;
            public int LightsBaked;
            public int DynamicLightsRegistered;
            public int LightmapCount;
            public int Uv2GeneratedCount;
            public int Uv2MissingCount;
            public float BakeSeconds;
            public int MicroDetailsPlaced;
            public bool AmbientIsZero;
            public bool FogIsOff;
            public bool CompressionIsNone;
            public Bounds SceneBounds;
        }

        public static void ValidateBlueprintOrThrow()
        {
            if (BlueprintRowsSouthToNorth.Length != 20)
                throw new Exception($"[T-106] Blueprint must have 20 rows, got {BlueprintRowsSouthToNorth.Length}.");

            for (int z = 0; z < 20; z++)
            {
                if (BlueprintRowsSouthToNorth[z].Length != 26)
                    throw new Exception($"[T-106] Blueprint row Z={z:00} length={BlueprintRowsSouthToNorth[z].Length}, expected 26.");
            }

            AssertCell(2, 2, 'S');
            AssertCell(2, 1, 'E');
            AssertCell(23, 7, 'P');
            AssertCell(8, 12, 'D');
            AssertCell(8, 14, 'G');
            AssertCell(8, 16, 'b');
            AssertCell(3, 14, 'M');
            AssertCell(2, 14, 'v');
            AssertCell(2, 16, 'X');
        }

        private static void AssertCell(int cx, int cz, char expected)
        {
            char actual = BlueprintRowsSouthToNorth[cz][cx];
            if (actual != expected)
                throw new Exception($"[T-106] Blueprint key cell ({cx:00},{cz:00}) expected '{expected}', got '{actual}'.");
        }

        public static char CellAt(int cx, int cz)
        {
            if (cx < 0 || cx >= 26 || cz < 0 || cz >= 20) return '#';
            return BlueprintRowsSouthToNorth[cz][cx];
        }

        private static bool IsStairShaftCell(int cx, int cz)
        {
            return (cx == 1 || cx == 2) && cz >= 11 && cz <= 16;
        }

        private static bool IsLevel1ThresholdCell(int cx, int cz)
        {
            return cx >= 1 && cx <= 3 && (cz == 17 || cz == 18);
        }

        public static BuildResultStats BuildAndBakeLevel0Scene(Scene scene, string scenePath)
        {
            ValidateBlueprintOrThrow();

            Directory.CreateDirectory(GenTexDir);
            Directory.CreateDirectory(GenMatDir);
            Directory.CreateDirectory(GenMeshDir);

            // Generate crisp procedural signage/storytelling textures first
            Dictionary<string, Texture2D> genTex = GenerateAllProceduralTextures();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // Build shared modular materials (reusing calibrated Liminality textures)
            MaterialPack mats = BuildMaterialPack(genTex);

            BuildResultStats stats = new BuildResultStats();
            stats.MaterialsBuilt = mats.MaterialCount;

            // Create clean root hierarchy
            GameObject worldRoot = new GameObject("Unlisted_Level0_World");
            GameObject archRoot = new GameObject("Architecture");
            archRoot.transform.SetParent(worldRoot.transform, false);
            GameObject lightRoot = new GameObject("Lighting");
            lightRoot.transform.SetParent(worldRoot.transform, false);
            GameObject detailsRoot = new GameObject("HeroMicroDetails");
            detailsRoot.transform.SetParent(worldRoot.transform, false);
            GameObject interactRoot = new GameObject("Interactables");
            interactRoot.transform.SetParent(worldRoot.transform, false);
            GameObject menuRoot = new GameObject("MenuMutations");
            menuRoot.transform.SetParent(worldRoot.transform, false);

            GameObject directorGo = new GameObject("Level0WorldDirector");
            Level0WorldDirector director = directorGo.AddComponent<Level0WorldDirector>();

            // Shared persisted static unit cube & quad meshes with guaranteed clean UV2!
            Mesh cubeMesh = GetOrCreateUnitBoxMesh("Msh_UnitBox");
            Mesh quadMesh = GetOrCreateQuadMesh("Msh_UnitQuad");
            Mesh wallBoxMesh = GetOrCreateUvTiledBoxMesh("Msh_WallTile3m", 3.0f, CeilingHeight, 3.0f, 1.0f, 1.0f, 1.0f);
            Mesh pillarMesh = GetOrCreateUvTiledBoxMesh("Msh_Pillar1m", PillarSize, CeilingHeight, PillarSize, 0.333f, 1.0f, 0.333f);
            Mesh floorMesh = GetOrCreateUvTiledBoxMesh("Msh_FloorTile3m", CellSize, 0.16f, CellSize, 1.0f, 0.1f, 1.0f);
            Mesh ceilingMesh = GetOrCreateUvTiledBoxMesh("Msh_CeilTile3m", CellSize, 0.16f, CellSize, 1.0f, 0.1f, 1.0f);
            Mesh stairRampMesh = GetOrCreateStairFlightMesh("Msh_StairFlight16", 2.90f, 3.4f, 6.0f, 16);

            List<Renderer> staticRenderers = new List<Renderer>(1024);
            int objectsPlaced = 0;

            // Build all 26x20 grid cells (floors, ceilings, walls, pillars)
            for (int cz = 0; cz < 20; cz++)
            {
                for (int cx = 0; cx < 26; cx++)
                {
                    char c = CellAt(cx, cz);
                    Vector3 center = Level0WorldDirector.CellToWorldCenter(cx, cz, 0f);

                    if (c == '#')
                    {
                        // Only instantiate wall blocks adjacent to at least one non-'#' cell (keeps draw count & UV2 lean!)
                        if (!HasOpenNeighbor(cx, cz))
                            continue;

                        Material wallMat = IsTideLineWall(cx, cz) ? mats.WallTideLine40 :
                                           IsStairPerimeterWall(cx, cz) ? mats.ConcreteStairwell :
                                           mats.WallWetOlive;

                        GameObject w = SpawnStaticMesh(
                            $"Wall_{cx:00}_{cz:00}",
                            wallBoxMesh,
                            wallMat,
                            new Vector3(center.x, CeilingHeight * 0.5f, center.z),
                            Quaternion.identity,
                            Vector3.one,
                            archRoot.transform,
                            true,
                            staticRenderers);
                        objectsPlaced++;

                        // Extend stairwell perimeter walls all the way down to Y=-13.6m
                        if (IsStairPerimeterWall(cx, cz))
                        {
                            GameObject sub = SpawnStaticMesh(
                                $"StairWallLow_{cx:00}_{cz:00}",
                                wallBoxMesh,
                                mats.ConcreteStairwell,
                                new Vector3(center.x, -6.8f, center.z),
                                Quaternion.identity,
                                new Vector3(1f, 13.6f / CeilingHeight, 1f),
                                archRoot.transform,
                                true,
                                staticRenderers);
                            objectsPlaced++;
                        }
                        continue;
                    }

                    // Level 1 Threshold cells are built strictly at Y=-13.6m
                    if (IsLevel1ThresholdCell(cx, cz))
                        continue;

                    // Stairwell shaft handled separately below
                    if (IsStairShaftCell(cx, cz))
                        continue;

                    // Floor tile (Zone 1..4)
                    Material fMat = GetFloorMaterial(cx, cz, mats);
                    SpawnStaticMesh(
                        $"Floor_{cx:00}_{cz:00}",
                        floorMesh,
                        fMat,
                        new Vector3(center.x, -0.08f, center.z),
                        Quaternion.identity,
                        Vector3.one,
                        archRoot.transform,
                        true,
                        staticRenderers);
                    objectsPlaced++;

                    // Ceiling tile (with Zone 2 +0.30m half-offset grid detail #6!)
                    bool isOffsetGrid = (cx >= 14 && cx <= 16 && cz >= 2 && cz <= 4);
                    Vector3 ceilPos = new Vector3(center.x, CeilingHeight + 0.08f, center.z);
                    if (isOffsetGrid)
                    {
                        Material offMat = mats.CeilingOffset;
                        GameObject ceilGo = SpawnStaticMesh(
                            $"CeilOffset_{cx:00}_{cz:00}",
                            ceilingMesh,
                            offMat,
                            ceilPos,
                            Quaternion.identity,
                            Vector3.one,
                            archRoot.transform,
                            true,
                            staticRenderers);
                        if (cx == 15 && cz == 3)
                        {
                            // Subtle ceiling stain overlay right above Paper Cup #8 (facing DOWN -Y)
                            SpawnStaticMesh("Stain_PaperCup", quadMesh, mats.StainQuad,
                                new Vector3(center.x, CeilingHeight - 0.008f, center.z),
                                Quaternion.Euler(-90f, 0f, 0f), new Vector3(1.1f, 1.1f, 1f),
                                detailsRoot.transform, false, staticRenderers);
                        }
                    }
                    else
                    {
                        // Leave Zone 2 (19,06) wet drop tile and Zone 3 (18,15) drop tile movable!
                        bool isMovableDrop = (cx == 19 && cz == 6) || (cx == 18 && cz == 15);
                        GameObject ceilGo = SpawnStaticMesh(
                            $"Ceil_{cx:00}_{cz:00}",
                            ceilingMesh,
                            mats.CeilingGrid,
                            ceilPos,
                            Quaternion.identity,
                            Vector3.one,
                            archRoot.transform,
                            !isMovableDrop,
                            staticRenderers);
                        if (cx == 19 && cz == 6) director.wetTileDropTransform = ceilGo.transform;
                        if (cx == 18 && cz == 15) director.zone3DropTile = ceilGo.transform;
                    }
                    objectsPlaced++;

                    // Pillar cell ('O')
                    if (c == 'O')
                    {
                        SpawnStaticMesh(
                            $"Pillar_{cx:00}_{cz:00}",
                            pillarMesh,
                            mats.WallWetOlive,
                            new Vector3(center.x, CeilingHeight * 0.5f, center.z),
                            Quaternion.identity,
                            Vector3.one,
                            archRoot.transform,
                            true,
                            staticRenderers);
                        objectsPlaced++;
                    }
                }
            }

            // Build Zone 5 4-flight switchback concrete stairwell (Y=0.0 -> -13.6m) & Level 1 Threshold
            BuildStairwellAndLevel1Threshold(archRoot.transform, detailsRoot.transform, interactRoot.transform,
                floorMesh, ceilingMesh, wallBoxMesh, quadMesh, stairRampMesh, cubeMesh, mats, director, staticRenderers, ref objectsPlaced);

            // Build Doors & Barriers: E, P, D, G, b, M, X + Wallpapered Swing Door #14
            BuildSpecialDoorsAndBarriers(interactRoot.transform, detailsRoot.transform, cubeMesh, quadMesh, mats, director, staticRenderers, ref objectsPlaced);

            // Build Zone 4 8-Switch Breaker Panel (B1..B8) + wrong directory card
            BuildBreakerPanel(interactRoot.transform, cubeMesh, quadMesh, mats, director, staticRenderers, ref objectsPlaced);

            // Build all 15 Hero Micro-Details ONCE each + Chalk Checkpoints C1..C5 + Found Logs 1 & 2
            stats.MicroDetailsPlaced = BuildHeroMicroDetailsAndProps(detailsRoot.transform, interactRoot.transform, cubeMesh, quadMesh, mats, director, staticRenderers, ref objectsPlaced);

            // Build Zone 1 Menu Background Evolution props (0..4)
            BuildMenuMutationObjects(menuRoot.transform, cubeMesh, quadMesh, mats, director);

            // Exact Spawn S (02,02) facing North-East toward Corridor B & Entry
            stats.SpawnPos = Level0WorldDirector.CellToWorldCenter(2, 2, 1.0f);
            stats.SpawnRot = Quaternion.Euler(0f, 38f, 0f);

            // Menu camera anchor parked in Zone 1 Intake Bay looking down Corridor B (eye height 1.77m -> feet Y=0.0)
            GameObject menuAnchor = new GameObject("MenuCameraAnchor");
            menuAnchor.transform.SetParent(worldRoot.transform, false);
            menuAnchor.transform.position = Level0WorldDirector.CellToWorldCenter(1, 2, 1.77f);
            menuAnchor.transform.rotation = Quaternion.Euler(2f, 44f, 0f);
            director.menuCameraAnchor = menuAnchor.transform;

            // Checkpoint spawn transforms C1..C5
            int[][] cpCoords = { new[] { 2, 3 }, new[] { 11, 6 }, new[] { 22, 10 }, new[] { 12, 13 }, new[] { 2, 14 } };
            director.checkpointSpawns = new Transform[5];
            for (int i = 0; i < 5; i++)
            {
                GameObject sp = new GameObject($"CheckpointSpawn_C{i + 1}");
                sp.transform.SetParent(worldRoot.transform, false);
                sp.transform.position = Level0WorldDirector.CellToWorldCenter(cpCoords[i][0], cpCoords[i][1], 1.0f);
                director.checkpointSpawns[i] = sp.transform;
            }

            // Build Zone 1..5 overhead fixtures + omnidirectional Baked Point lights + pooled dynamic lights
            BuildLightingAndFixtures(lightRoot.transform, quadMesh, cubeMesh, mats, director, staticRenderers, ref stats);

            // Compute scene bounds
            Bounds b = new Bounds(Level0WorldDirector.CellToWorldCenter(13, 10, 0f), Vector3.zero);
            for (int i = 0; i < staticRenderers.Count; i++)
            {
                if (staticRenderers[i] != null) b.Encapsulate(staticRenderers[i].bounds);
            }
            stats.SceneBounds = b;
            stats.ObjectsPlaced = objectsPlaced;
            stats.StaticRenderers = staticRenderers.Count;

            // Audit UV2 coverage across all ContributeGI MeshFilters
            int uv2Missing = 0;
            int uv2Present = 0;
            for (int i = 0; i < staticRenderers.Count; i++)
            {
                Renderer r = staticRenderers[i];
                if (r == null) continue;
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                if (mf.sharedMesh.uv2 != null && mf.sharedMesh.uv2.Length > 0) uv2Present++;
                else uv2Missing++;
            }
            stats.Uv2GeneratedCount = uv2Present;
            stats.Uv2MissingCount = uv2Missing;

            // Exact 1:1 Liminality RenderSettings (pitch-black unlit zones!)
            ApplyLiminalityRenderSettings();
            stats.AmbientIsZero = (RenderSettings.ambientIntensity <= 0.0001f && RenderSettings.ambientLight.maxColorComponent <= 0.0001f);
            stats.FogIsOff = !RenderSettings.fog;

            // Save scene before baking so Lightmapping outputs persist cleanly next to Boot.unity
            EditorSceneManager.SaveScene(scene, scenePath);

            // Configure uncompressed ATrous ProgressiveCPU LightingSettings and bake
            LightingSettings ls = CreateAndApplyLightingSettings();
            stats.CompressionIsNone = (ls.lightmapCompression == LightmapCompression.None);

            float t0 = Time.realtimeSinceStartup;
            Debug.Log($"[T-106][Bake] Starting Lightmapping.Bake() | StaticRenderers={stats.StaticRenderers} | BakedLights={stats.LightsBaked} | UV2Missing={stats.Uv2MissingCount} | Comp=None | Filter=ATrous | Denoiser=None | Res=16 | Direct=64 | Indirect=256 | Bounces=1 | AO=false");
            bool bakeOk = Lightmapping.Bake();
            stats.BakeSeconds = Time.realtimeSinceStartup - t0;
            stats.LightmapCount = LightmapSettings.lightmaps != null ? LightmapSettings.lightmaps.Length : 0;

            Debug.Log($"[T-106][Bake] Finished ok={bakeOk} | LM={stats.LightmapCount} | BakeSeconds={stats.BakeSeconds:F1}s | MicroDetails={stats.MicroDetailsPlaced} | DynLights={stats.DynamicLightsRegistered}");

            EditorSceneManager.SaveScene(scene, scenePath);
            AssetDatabase.SaveAssets();
            return stats;
        }

        private static bool HasOpenNeighbor(int cx, int cz)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int nx = cx + dx;
                    int nz = cz + dz;
                    if (nx >= 0 && nx < 26 && nz >= 0 && nz < 20 && CellAt(nx, nz) != '#')
                        return true;
                }
            }
            return false;
        }

        private static bool IsTideLineWall(int cx, int cz)
        {
            // Micro-Detail #7: 40cm brown waterline around Zone 2 bays (11..12,02..04) & (18..20,02..04)
            if (cz >= 1 && cz <= 5)
            {
                if ((cx >= 10 && cx <= 13) || (cx >= 17 && cx <= 21))
                    return true;
            }
            return false;
        }

        private static bool IsStairPerimeterWall(int cx, int cz)
        {
            return (cx >= 0 && cx <= 3 && cz >= 10 && cz <= 19) && !(cx == 3 && cz == 14);
        }

        private static Material GetFloorMaterial(int cx, int cz, MaterialPack mats)
        {
            if (cx == 2 && cz == 7) return mats.CarpetDeskCrush;   // Micro-Detail #2
            if (cx == 6 && cz == 11) return mats.CarpetDoorArc;    // Micro-Detail #14 worn arc
            if (cx >= 11 && cz <= 9) return mats.CarpetWetDark;    // Zone 2 darker wet carpet
            if (cx >= 14 && cz >= 10 && cz <= 16) return mats.CarpetWetDark;
            return mats.CarpetMain;
        }

        private static void BuildStairwellAndLevel1Threshold(
            Transform archParent,
            Transform detailsParent,
            Transform interactParent,
            Mesh floorMesh,
            Mesh ceilingMesh,
            Mesh wallBoxMesh,
            Mesh quadMesh,
            Mesh stairRampMesh,
            Mesh cubeMesh,
            MaterialPack mats,
            Level0WorldDirector director,
            List<Renderer> staticRenderers,
            ref int objectsPlaced)
        {
            // Stairwell ceiling cap at Y=3.416 over (1..2, 11..16)
            for (int cz = 11; cz <= 16; cz++)
            {
                for (int cx = 1; cx <= 2; cx++)
                {
                    Vector3 c = Level0WorldDirector.CellToWorldCenter(cx, cz, CeilingHeight + 0.08f);
                    SpawnStaticMesh($"StairCeil_{cx}_{cz}", ceilingMesh, mats.ConcreteStairwell, c, Quaternion.identity, Vector3.one, archParent, true, staticRenderers);
                    objectsPlaced++;
                }
            }

            // Top landing (Y=0.0): cz=14..15, x=[3..9] (z=42..48)
            for (int cz = 14; cz <= 15; cz++)
            {
                for (int cx = 1; cx <= 2; cx++)
                {
                    Vector3 p = Level0WorldDirector.CellToWorldCenter(cx, cz, -0.08f);
                    SpawnStaticMesh($"StairTopLanding_{cx}_{cz}", floorMesh, mats.ConcreteStairwell, p, Quaternion.identity, Vector3.one, archParent, true, staticRenderers);
                    objectsPlaced++;
                }
            }
            // Guardrail wall along z=48 on top landing so player can't walk into cz=16 drop-off at Y=0
            SpawnStaticMesh("StairTopGuard", cubeMesh, mats.ConcreteStairwell,
                new Vector3(6.0f, 1.708f, 48.0f), Quaternion.identity, new Vector3(6.0f, 3.416f, 0.25f),
                archParent, true, staticRenderers);

            // Central spine divider between East (x=6..9) and West (x=3..6) lanes
            SpawnStaticMesh("StairCenterSpine", cubeMesh, mats.ConcreteStairwell,
                new Vector3(6.0f, -6.8f, 39.0f), Quaternion.identity, new Vector3(0.18f, 13.8f, 6.0f),
                archParent, true, staticRenderers);

            // Intermediate Landings 1 (-3.4), 2 (-6.8), 3 (-10.2), Bottom (-13.6)
            BuildLanding("Landing1", -3.4f, 33.0f, 36.0f, archParent, detailsParent, floorMesh, quadMesh, mats, staticRenderers, ref objectsPlaced);
            BuildLanding("Landing2", -6.8f, 42.0f, 45.0f, archParent, detailsParent, floorMesh, quadMesh, mats, staticRenderers, ref objectsPlaced);
            BuildLanding("Landing3", -10.2f, 33.0f, 36.0f, archParent, detailsParent, floorMesh, quadMesh, mats, staticRenderers, ref objectsPlaced);

            // Top Landing FLOOR 1 plaque too (West shaft wall, facing East +X)
            SpawnStaticMesh("Plaque_Top_Floor1", quadMesh, mats.CardFloor1,
                new Vector3(3.18f, 1.85f, 45.0f), Quaternion.Euler(0f, -90f, 0f), new Vector3(0.85f, 0.42f, 1f),
                detailsParent, false, staticRenderers);

            // 4 concrete flights (16 steps visual + smooth ramp collider)
            BuildFlight("Flight1", 7.5f, 42.0f, 0.0f, 180f, stairRampMesh, archParent, mats, staticRenderers, ref objectsPlaced);   // South 0 -> -3.4
            BuildFlight("Flight2", 4.5f, 36.0f, -3.4f, 0f, stairRampMesh, archParent, mats, staticRenderers, ref objectsPlaced);    // North -3.4 -> -6.8
            BuildFlight("Flight3", 7.5f, 42.0f, -6.8f, 180f, stairRampMesh, archParent, mats, staticRenderers, ref objectsPlaced);  // South -6.8 -> -10.2
            BuildFlight("Flight4", 4.5f, 36.0f, -10.2f, 0f, stairRampMesh, archParent, mats, staticRenderers, ref objectsPlaced);   // North -10.2 -> -13.6

            // Bottom landing (Y=-13.6): cz=14..16 (z=42..51), x=[3..9]
            for (int cz = 14; cz <= 16; cz++)
            {
                for (int cx = 1; cx <= 2; cx++)
                {
                    Vector3 p = Level0WorldDirector.CellToWorldCenter(cx, cz, -13.68f);
                    SpawnStaticMesh($"StairBottom_{cx}_{cz}", floorMesh, mats.ConcreteStairwell, p, Quaternion.identity, Vector3.one, archParent, true, staticRenderers);
                    objectsPlaced++;
                }
            }
            SpawnStaticMesh("Plaque_Bottom_Floor1", quadMesh, mats.CardFloor1,
                new Vector3(3.18f, -11.75f, 48.0f), Quaternion.Euler(0f, -90f, 0f), new Vector3(0.85f, 0.42f, 1f),
                detailsParent, false, staticRenderers);

            // Level 1 Threshold (01..03, 17..18) at Y=-13.6m
            for (int cz = 17; cz <= 18; cz++)
            {
                for (int cx = 1; cx <= 3; cx++)
                {
                    Vector3 pf = Level0WorldDirector.CellToWorldCenter(cx, cz, -13.68f);
                    Vector3 pc = Level0WorldDirector.CellToWorldCenter(cx, cz, -13.6f + CeilingHeight + 0.08f);
                    SpawnStaticMesh($"L1_Floor_{cx}_{cz}", floorMesh, mats.ConcreteStairwell, pf, Quaternion.identity, Vector3.one, archParent, true, staticRenderers);
                    SpawnStaticMesh($"L1_Ceil_{cx}_{cz}", ceilingMesh, mats.ConcreteStairwell, pc, Quaternion.identity, Vector3.one, archParent, true, staticRenderers);
                    objectsPlaced += 2;
                }
            }

            // Two sodium tube housings + dynamic lights (#D96B8A -> #FF9A2E over 120s)
            GameObject tubeL = SpawnStaticMesh("SodiumTube_Left", cubeMesh, mats.SodiumTube,
                new Vector3(5.6f, -10.35f, 54.0f), Quaternion.identity, new Vector3(1.25f, 0.08f, 0.16f),
                detailsParent, false, staticRenderers);
            GameObject tubeR = SpawnStaticMesh("SodiumTube_Right", cubeMesh, mats.SodiumTube,
                new Vector3(9.4f, -10.35f, 54.0f), Quaternion.identity, new Vector3(1.25f, 0.08f, 0.16f),
                detailsParent, false, staticRenderers);
            director.sodiumTubeLeft = tubeL.GetComponent<Renderer>();
            director.sodiumTubeRight = tubeR.GetComponent<Renderer>();
            director.sodiumTubeMat = mats.SodiumTube;
        }

        private static void BuildLanding(
            string name, float y, float zMin, float zMax, Transform archParent, Transform detailsParent,
            Mesh floorMesh, Mesh quadMesh, MaterialPack mats, List<Renderer> staticRenderers, ref int objectsPlaced)
        {
            float zMid = (zMin + zMax) * 0.5f;
            float depth = zMax - zMin;
            GameObject l = SpawnStaticMesh(name, floorMesh, mats.ConcreteStairwell,
                new Vector3(6.0f, y - 0.08f, zMid), Quaternion.identity, new Vector3(2.0f, 1.0f, depth / 3.0f),
                archParent, true, staticRenderers);
            SpawnStaticMesh($"Plaque_{name}_Floor1", quadMesh, mats.CardFloor1,
                new Vector3(3.18f, y + 1.85f, zMid), Quaternion.Euler(0f, -90f, 0f), new Vector3(0.85f, 0.42f, 1f),
                detailsParent, false, staticRenderers);
            objectsPlaced++;
        }

        private static void BuildFlight(
            string name, float centerX, float startZ, float startY, float yawDeg,
            Mesh stairRampMesh, Transform archParent, MaterialPack mats, List<Renderer> staticRenderers, ref int objectsPlaced)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(archParent, false);
            go.transform.position = new Vector3(centerX, startY, startZ);
            go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI | StaticEditorFlags.BatchingStatic);

            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = stairRampMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mats.ConcreteStairwell;
            staticRenderers.Add(mr);

            // Smooth angled BoxCollider ramp so CharacterController walks effortlessly with zero snag
            float len = Mathf.Sqrt(6.0f * 6.0f + 3.4f * 3.4f);
            float pitch = Mathf.Atan2(3.4f, 6.0f) * Mathf.Rad2Deg;
            GameObject ramp = new GameObject(name + "_RampCollider");
            ramp.transform.SetParent(go.transform, false);
            ramp.transform.localPosition = new Vector3(0f, -1.78f, 3.0f);
            ramp.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            BoxCollider bc = ramp.AddComponent<BoxCollider>();
            bc.size = new Vector3(2.90f, 0.16f, len);
            objectsPlaced++;
        }

        private static void BuildSpecialDoorsAndBarriers(
            Transform interactParent, Transform detailsParent, Mesh cubeMesh, Mesh quadMesh, MaterialPack mats,
            Level0WorldDirector director, List<Renderer> staticRenderers, ref int objectsPlaced)
        {
            // E (02,01): Vanishing entry wall (starts open frame, swaps silently to solid wallpaper at (06,06))
            Vector3 ePos = Level0WorldDirector.CellToWorldCenter(2, 1, CeilingHeight * 0.5f);
            GameObject entryOpen = SpawnStaticMesh("EntryFrameOpen_E", cubeMesh, mats.ConcreteStairwell,
                ePos + new Vector3(0f, 0f, -1.35f), Quaternion.identity, new Vector3(3.0f, CeilingHeight, 0.20f),
                detailsParent, false, staticRenderers);
            GameObject entryClosed = SpawnStaticMesh("EntryWallClosed_E", cubeMesh, mats.WallWetOlive,
                ePos, Quaternion.identity, new Vector3(3.0f, CeilingHeight, 0.30f),
                detailsParent, false, staticRenderers);
            entryClosed.SetActive(false);
            director.entryExitFrameOpen = entryOpen;
            director.entryExitWallClosed = entryClosed;
            objectsPlaced += 2;

            // D (08,12): Fire Door (locked until B6, nudged 2.5cm by B3 air-handler)
            director.fireDoorD = CreateDoorAssembly("Door_D_Fire", Level0DoorInteractable.DoorKind.FireDoorD,
                Level0WorldDirector.CellToWorldCenter(8, 12, 0f), 90f, 1.35f, 2.35f,
                mats.DoorWood, mats.ConcreteStairwell, cubeMesh, interactParent, true,
                "Mag-locked. Check the breaker panel east of the glass.", "UNLOCKED", false);

            // G (08,14): Glass Door (always unlocked, see-through pane!)
            director.glassDoorG = CreateDoorAssembly("Door_G_Glass", Level0DoorInteractable.DoorKind.SwingWallpaper,
                Level0WorldDirector.CellToWorldCenter(8, 14, 0f), 90f, 1.35f, 2.35f,
                mats.GlassPane, mats.ConcreteStairwell, cubeMesh, interactParent, false,
                "", "", false);

            // b (08,16): Solo Bypass Shutter (slides open in solo, sealed in 2-6P Co-op)
            director.soloBypassShutter = CreateDoorAssembly("Door_b_SoloBypass", Level0DoorInteractable.DoorKind.SoloBypassShutter,
                Level0WorldDirector.CellToWorldCenter(8, 16, 0f), 90f, 1.35f, 2.25f,
                mats.ConcreteStairwell, mats.ConcreteStairwell, cubeMesh, interactParent, false,
                "Service bypass. Bolted in multi-crew split.", "Bypass latch unhooked.", true);

            // M (03,14): Mag-Lock door to Zone 5 Stairwell (locked until B6, red LED -> dark)
            Level0DoorInteractable doorM = CreateDoorAssembly("Door_M_MagLock", Level0DoorInteractable.DoorKind.MagLockM,
                Level0WorldDirector.CellToWorldCenter(3, 14, 0f), 90f, 1.35f, 2.35f,
                mats.ConcreteStairwell, mats.ConcreteStairwell, cubeMesh, interactParent, true,
                "Mag-lock engaged. Red LED holds steady.", "Mag-lock released. Stairwell ahead.", false);
            GameObject ledGo = SpawnStaticMesh("MagLock_LED", cubeMesh, mats.ExitRedUnlit,
                Level0WorldDirector.CellToWorldCenter(3, 14, 2.0f) + new Vector3(0.45f, 0f, 0.85f),
                Quaternion.identity, new Vector3(0.10f, 0.16f, 0.10f), interactParent, false, staticRenderers);
            doorM.ledRenderer = ledGo.GetComponent<Renderer>();
            doorM.lockedLedMaterial = mats.ExitRedUnlit;
            doorM.unlockedLedMaterial = mats.DiffuserDead;
            director.magLockM = doorM;

            // P (23,07): Patched drywall wall connecting Zone 2 Wet Hall to Zone 3 Airlock
            director.patchedWallP = CreateDoorAssembly("Patch_P_Drywall", Level0DoorInteractable.DoorKind.PatchedWallP,
                Level0WorldDirector.CellToWorldCenter(23, 7, 0f), 0f, 2.90f, CeilingHeight,
                mats.WallPatched, mats.WallWetOlive, cubeMesh, interactParent, false,
                "", "Drywall patch shifts aside, revealing the airlock.", true);
            director.patchedWallP.openLocalOffset = new Vector3(0f, CeilingHeight + 0.1f, 0f);

            // X (02,16): Level 1 Steel Exit Door at bottom landing Y=-13.6m (opens North to L1 Threshold)
            director.exitSteelX = CreateDoorAssembly("Exit_X_Level1", Level0DoorInteractable.DoorKind.ExitSteelX,
                new Vector3(7.5f, -13.6f, 50.85f), 0f, 1.45f, 2.40f,
                mats.ConcreteStairwell, mats.ConcreteStairwell, cubeMesh, interactParent, false,
                "", "Floor 1 corridor stretches ahead.", false);

            // Micro-Detail #14: Wallpapered swing door at (06,11) South wall swinging +Z onto matching wall 0.05m behind
            Level0DoorInteractable door14 = CreateDoorAssembly("Detail14_WallpaperSwingDoor", Level0DoorInteractable.DoorKind.SwingWallpaper,
                Level0WorldDirector.CellToWorldCenter(6, 11, 0f) + new Vector3(0f, 0f, -1.25f), 0f, 1.05f, 2.20f,
                mats.WallWetOlive, mats.WallWetOlive, cubeMesh, interactParent, false,
                "", "Door opens flush onto identical wallpaper 5 cm behind.", false);
            door14.isEvidence = true;
            door14.evidenceId = "ev14_swingdoor";
            door14.evidenceTitle = "Wallpapered Swing Door";
            door14.evidenceZone = 4;
            door14.evidenceNote = "Hinged flush into matching wallpaper with worn arc.";
            door14.openYaw = 92f;
            objectsPlaced += 7;
        }

        private static Level0DoorInteractable CreateDoorAssembly(
            string name, Level0DoorInteractable.DoorKind kind, Vector3 centerFloor, float yawDeg,
            float leafWidth, float leafHeight, Material leafMat, Material frameMat, Mesh cubeMesh,
            Transform parent, bool locked, string lockedSub, string inspectSub, bool slide)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = centerFloor;
            root.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

            // Side flanking frame blocks filling remainder of 3.0m doorway width
            float rem = Mathf.Max(0.1f, (3.0f - leafWidth) * 0.5f);
            SpawnStaticPart("FrameL", cubeMesh, frameMat, new Vector3(-(leafWidth + rem) * 0.5f, CeilingHeight * 0.5f, 0f), new Vector3(rem, CeilingHeight, 0.28f), root.transform, true);
            SpawnStaticPart("FrameR", cubeMesh, frameMat, new Vector3((leafWidth + rem) * 0.5f, CeilingHeight * 0.5f, 0f), new Vector3(rem, CeilingHeight, 0.28f), root.transform, true);
            float topH = Mathf.Max(0.1f, CeilingHeight - leafHeight);
            if (topH > 0.12f)
                SpawnStaticPart("Header", cubeMesh, frameMat, new Vector3(0f, leafHeight + topH * 0.5f, 0f), new Vector3(leafWidth, topH, 0.28f), root.transform, true);

            // Pivot at left hinge edge
            GameObject pivot = new GameObject("Pivot");
            pivot.transform.SetParent(root.transform, false);
            pivot.transform.localPosition = new Vector3(-leafWidth * 0.5f, 0f, 0f);

            GameObject leaf = new GameObject("Leaf");
            leaf.transform.SetParent(pivot.transform, false);
            leaf.transform.localPosition = new Vector3(leafWidth * 0.5f, leafHeight * 0.5f, 0f);
            leaf.transform.localScale = new Vector3(leafWidth, leafHeight, 0.10f);
            leaf.AddComponent<MeshFilter>().sharedMesh = cubeMesh;
            leaf.AddComponent<MeshRenderer>().sharedMaterial = leafMat;
            BoxCollider bc = leaf.AddComponent<BoxCollider>();

            Level0DoorInteractable door = leaf.AddComponent<Level0DoorInteractable>();
            door.doorKind = kind;
            door.pivotTransform = pivot.transform;
            door.doorCollider = bc;
            door.isLocked = locked;
            door.lockedSubtitle = lockedSub;
            door.inspectSubtitle = inspectSub;
            door.slideInsteadOfSwing = slide;
            door.openYaw = 92f;
            return door;
        }

        private static void BuildBreakerPanel(
            Transform interactParent, Mesh cubeMesh, Mesh quadMesh, MaterialPack mats,
            Level0WorldDirector director, List<Renderer> staticRenderers, ref int objectsPlaced)
        {
            // Mounted on East face of wall (08,15) facing East into (09,15) right next to G & b
            Vector3 panelBase = new Vector3(27.08f, 1.48f, Level0WorldDirector.CellToWorldCenter(9, 15, 0f).z);
            GameObject panel = new GameObject("Zone4_BreakerPanel");
            panel.transform.SetParent(interactParent, false);
            panel.transform.position = panelBase;
            panel.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

            SpawnStaticPart("Cabinet", cubeMesh, mats.ConcreteStairwell, Vector3.zero, new Vector3(1.10f, 0.85f, 0.18f), panel.transform, true);

            // Intentionally wrong printed directory card beside the switches (rotated 180 to face panel +Z = East)
            SpawnStaticMesh("BreakerDirectoryCard", quadMesh, mats.CardBreakerDir,
                new Vector3(0f, 0.62f, 0.11f), Quaternion.Euler(0f, 180f, 0f), new Vector3(0.95f, 0.34f, 1f),
                panel.transform, false, staticRenderers);

            // Wrong directory labels (B6 is actually the stairwell/fire door solution!)
            string[] labels = { "B1 LITE", "B2 AUX", "B3 HVAC", "B4 WEST", "B5 SUB", "B6 EXIT*", "B7 GLAS", "B8 UNL" };
            director.breakerSwitches = new Level0BreakerSwitch[8];

            for (int i = 0; i < 8; i++)
            {
                int row = i / 4;
                int col = i % 4;
                float lx = -0.34f + col * 0.225f;
                float ly = 0.16f - row * 0.30f;

                GameObject swRoot = new GameObject($"Breaker_B{i + 1}");
                swRoot.transform.SetParent(panel.transform, false);
                swRoot.transform.localPosition = new Vector3(lx, ly, 0.10f);

                GameObject pivot = new GameObject("HandlePivot");
                pivot.transform.SetParent(swRoot.transform, false);

                GameObject handle = new GameObject("Handle");
                handle.transform.SetParent(pivot.transform, false);
                handle.transform.localPosition = new Vector3(0f, 0f, 0.045f);
                handle.transform.localScale = new Vector3(0.08f, 0.14f, 0.09f);
                handle.AddComponent<MeshFilter>().sharedMesh = cubeMesh;
                handle.AddComponent<MeshRenderer>().sharedMaterial = mats.DoorWood;
                handle.AddComponent<BoxCollider>();

                GameObject led = GameObject.CreatePrimitive(PrimitiveType.Quad);
                led.name = "Indicator";
                Object.DestroyImmediate(led.GetComponent<Collider>());
                led.transform.SetParent(swRoot.transform, false);
                led.transform.localPosition = new Vector3(0f, 0.11f, 0.01f);
                led.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                led.transform.localScale = new Vector3(0.06f, 0.04f, 1f);
                Renderer ledR = led.GetComponent<Renderer>();
                ledR.sharedMaterial = mats.DiffuserDead;

                Level0BreakerSwitch sw = handle.AddComponent<Level0BreakerSwitch>();
                sw.switchIndex = i + 1;
                sw.displayedLabel = labels[i];
                sw.handlePivot = pivot.transform;
                sw.statusIndicator = ledR;
                sw.offIndicatorMat = mats.DiffuserDead;
                sw.onIndicatorMat = mats.DiffuserLitZ4;
                sw.isSnapBackTrap = (i == 7); // B8 UNL exact 8.0s snap-back trap
                sw.snapBackDelay = 8.0f;
                director.breakerSwitches[i] = sw;
            }
            objectsPlaced++;
        }

        private static int BuildHeroMicroDetailsAndProps(
            Transform detailsParent, Transform interactParent, Mesh cubeMesh, Mesh quadMesh, MaterialPack mats,
            Level0WorldDirector director, List<Renderer> staticRenderers, ref int objectsPlaced)
        {
            int count = 0;

            // #1 Pencil measurements (04,06) West jamb Y=1.55m (facing East +X)
            CreateEvidenceCard("Ev01_PencilNotes", mats.CardPencilNotes,
                new Vector3(12.03f, 1.55f, Level0WorldDirector.CellToWorldCenter(4, 6).z), Quaternion.Euler(0f, -90f, 0f),
                new Vector3(0.45f, 0.30f, 1f), "ev01_pencil", "Pencil Measurements", 1,
                "58' 0\", 58' 9\", and 61' 4\" crossed out by hand.", interactParent); count++;

            // #2 Four square carpet desk crush marks (02,07) Y=0.00m
            CreateEvidenceCard("Ev02_DeskCrush", mats.CarpetDeskCrush,
                Level0WorldDirector.CellToWorldCenter(2, 7, 0.01f), Quaternion.Euler(90f, 0f, 0f),
                new Vector3(2.2f, 2.2f, 1f), "ev02_deskcrush", "Desk Leg Crush Marks", 1,
                "Four square indentations left by heavy steel legs.", interactParent); count++;

            // #3 Fire extinguisher + Oct/Nov-Feb signed tag (08,02) South wall Y=1.15m
            Vector3 extPos = new Vector3(Level0WorldDirector.CellToWorldCenter(8, 2).x, 1.15f, 6.22f);
            GameObject extCyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            extCyl.name = "Ev03_FireExtinguisher";
            extCyl.transform.SetParent(interactParent, false);
            extCyl.transform.position = extPos;
            extCyl.transform.localScale = new Vector3(0.16f, 0.28f, 0.16f);
            extCyl.GetComponent<Renderer>().sharedMaterial = mats.ExitRedUnlit;
            AttachEvidence(extCyl, "ev03_extinguisher", "Signed Fire Extinguisher", 1, "Inspection tag stops abruptly in February.");
            CreateEvidenceCard("Ev03_Tag", mats.CardExtTag, extPos + new Vector3(0.14f, 0.23f, 0.08f), Quaternion.Euler(0f, 180f, 0f),
                new Vector3(0.16f, 0.24f, 1f), "ev03_extinguisher", "Signed Fire Extinguisher", 1, "Signed Oct/Nov, blank past February.", interactParent); count++;

            // #4 Sun-faded BACK IN 5 sticky note (01,08) West wall Y=1.48m
            CreateEvidenceCard("Ev04_StickyBackIn5", mats.CardStickyNote,
                new Vector3(3.04f, 1.48f, Level0WorldDirector.CellToWorldCenter(1, 8).z), Quaternion.Euler(0f, -90f, 0f),
                new Vector3(0.24f, 0.24f, 1f), "ev04_stickynote", "BACK IN 5 Note", 1,
                "Sun-faded yellow slip curled at the bottom edge.", interactParent); count++;

            // #5 Sideways shoulder-height outlet + looped cord (09,04) East wall Y=1.45m
            GameObject outlet = SpawnStaticMesh("Ev05_ShoulderOutlet", cubeMesh, mats.DoorWood,
                new Vector3(29.90f, 1.45f, Level0WorldDirector.CellToWorldCenter(9, 4).z), Quaternion.identity,
                new Vector3(0.08f, 0.14f, 0.22f), interactParent, false, staticRenderers);
            outlet.AddComponent<BoxCollider>();
            AttachEvidence(outlet, "ev05_outlet", "Shoulder-Height Outlet", 1, "Mounted sideways with a looped brown power cord."); count++;

            // #6 Offset ceiling grid plaque marker (15,03) Y=3.36m
            CreateEvidenceCard("Ev06_OffsetGridInspect", mats.CardPencilNotes,
                Level0WorldDirector.CellToWorldCenter(15, 3, 2.55f), Quaternion.Euler(90f, 0f, 0f),
                new Vector3(0.30f, 0.30f, 1f), "ev06_offsetgrid", "Offset Ceiling Grid", 2,
                "Tile seams shifted 30 cm off the adjoining corridor.", interactParent).GetComponent<Renderer>().enabled = false; count++;

            // #7 40cm brown tide line inspect trigger on (11,03) wall
            GameObject tideTrig = new GameObject("Ev07_TideLineInspect");
            tideTrig.transform.SetParent(interactParent, false);
            tideTrig.transform.position = new Vector3(33.15f, 0.45f, Level0WorldDirector.CellToWorldCenter(11, 3).z);
            tideTrig.AddComponent<BoxCollider>().size = new Vector3(0.4f, 0.8f, 1.4f);
            AttachEvidence(tideTrig, "ev07_tideline", "40 cm Tide Line", 2, "Uniform brown waterline along both lower walls."); count++;

            // #8 Full paper cup under ceiling stain (15,03) Y=0.00m
            GameObject cup = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cup.name = "Ev08_PaperCup";
            cup.transform.SetParent(interactParent, false);
            cup.transform.position = Level0WorldDirector.CellToWorldCenter(15, 3, 0.065f);
            cup.transform.localScale = new Vector3(0.085f, 0.065f, 0.085f);
            cup.GetComponent<Renderer>().sharedMaterial = mats.DoorWood;
            AttachEvidence(cup, "ev08_papercup", "Full Paper Cup", 2, "Placed under the damp stain and completely full."); count++;

            // #9 Broken left-tube pattern break inspect trigger at F2-6 (23,06)
            GameObject tubeBreak = new GameObject("Ev09_TubeBreakInspect");
            tubeBreak.transform.SetParent(interactParent, false);
            tubeBreak.transform.position = Level0WorldDirector.CellToWorldCenter(23, 6, 2.3f);
            tubeBreak.AddComponent<BoxCollider>().size = new Vector3(1.2f, 1.2f, 1.2f);
            AttachEvidence(tubeBreak, "ev09_tubebreak", "Broken Tube Pattern", 2, "Only the sixth fixture lights its north tube."); count++;

            // #10 Seven wiped dead 4ft tubes leaning 12 deg against North wall (17,09)
            GameObject tubeGroup = new GameObject("Ev10_SevenWipedTubes");
            tubeGroup.transform.SetParent(interactParent, false);
            tubeGroup.transform.position = new Vector3(Level0WorldDirector.CellToWorldCenter(17, 9).x, 0f, 29.75f);
            tubeGroup.AddComponent<BoxCollider>().size = new Vector3(0.95f, 1.2f, 0.35f);
            for (int t = 0; t < 7; t++)
            {
                GameObject tube = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Object.DestroyImmediate(tube.GetComponent<Collider>());
                tube.transform.SetParent(tubeGroup.transform, false);
                tube.transform.localPosition = new Vector3(-0.30f + t * 0.10f, 0.60f, -0.10f);
                tube.transform.localRotation = Quaternion.Euler(-12f, 0f, 0f);
                tube.transform.localScale = new Vector3(0.036f, 0.62f, 0.036f);
                tube.GetComponent<Renderer>().sharedMaterial = mats.DoorWood;
            }
            AttachEvidence(tubeGroup, "ev10_wipedtubes", "Seven Wiped Tubes", 2, "Dead 4 ft tubes stacked at 12 degrees, spotless."); count++;

            // #11 Double key-scratched arrows (21,05) South wall Y=0.25m
            CreateEvidenceCard("Ev11_ScratchedArrows", mats.CardArrows,
                new Vector3(Level0WorldDirector.CellToWorldCenter(21, 5).x, 0.25f, 15.05f), Quaternion.Euler(0f, 180f, 0f),
                new Vector3(0.75f, 0.32f, 1f), "ev11_arrows", "Scratched Key Arrows", 2,
                "Two parallel gouges dragged low near the baseboard.", interactParent); count++;

            // #12 Wall phone + taut coiled cord wrapped from North wall (20,12) across (20,13) to pillar O (20,14)
            Vector3 phonePos = new Vector3(Level0WorldDirector.CellToWorldCenter(20, 12).x, 1.40f, 39.12f);
            GameObject phone = SpawnStaticMesh("Ev12_WallPhone", cubeMesh, mats.ConcreteStairwell,
                phonePos, Quaternion.identity, new Vector3(0.18f, 0.26f, 0.12f), interactParent, false, staticRenderers);
            phone.AddComponent<BoxCollider>();
            AttachEvidence(phone, "ev12_wallphone", "Taut Wall Phone", 3, "Coiled handset cord stretched tight round the pillar.");
            Vector3 cordEnd = Level0WorldDirector.CellToWorldCenter(20, 14, 1.25f) + new Vector3(0f, 0f, -0.52f);
            SpawnStaticMesh("Ev12_TautCord", cubeMesh, mats.DoorWood,
                Vector3.Lerp(phonePos, cordEnd, 0.5f),
                Quaternion.LookRotation(cordEnd - phonePos),
                new Vector3(0.025f, 0.025f, Vector3.Distance(phonePos, cordEnd)),
                detailsParent, false, staticRenderers); count++;

            // #13 Red battery EXIT sign (#D92B2B) at Z3 (14,11) West wall Y=2.85m (facing East +X)
            CreateEvidenceCard("Ev13_ExitSignRed", mats.ExitRedSign,
                new Vector3(42.06f, 2.85f, Level0WorldDirector.CellToWorldCenter(14, 11).z), Quaternion.Euler(0f, -90f, 0f),
                new Vector3(0.56f, 0.24f, 1f), "ev13_exitsign", "Red Battery EXIT", 3,
                "Sole lit fixture left running on backup cells.", interactParent); count++;

            // #14 is attached directly to Detail14_WallpaperSwingDoor in BuildSpecialDoorsAndBarriers!
            count++;

            // #15 Reception ledge + tacky whited-out visitor log (12,11) East wall Y=1.05m
            Vector3 ledgePos = new Vector3(38.65f, 1.00f, Level0WorldDirector.CellToWorldCenter(12, 11).z);
            SpawnStaticMesh("Ev15_ReceptionLedge", cubeMesh, mats.DoorWood, ledgePos, Quaternion.identity,
                new Vector3(0.65f, 0.08f, 1.45f), detailsParent, true, staticRenderers);
            CreateEvidenceCard("Ev15_VisitorLog", mats.CardVisitorLog, ledgePos + new Vector3(0f, 0.055f, 0f),
                Quaternion.Euler(90f, -90f, 0f), new Vector3(0.42f, 0.30f, 1f),
                "ev15_visitorlog", "Whited-Out Visitor Log", 4, "Correction fluid still tacky on the final row.", interactParent); count++;

            // Chalk Checkpoints C1..C5
            CreateChalkMark("Chalk_C1", 1, new Vector3(9.96f, 1.35f, Level0WorldDirector.CellToWorldCenter(3, 3).z), Quaternion.Euler(0f, 90f, 0f), mats.CardChalk, interactParent);
            CreateChalkMark("Chalk_C2", 2, new Vector3(Level0WorldDirector.CellToWorldCenter(11, 6).x, 1.35f, 20.92f), Quaternion.identity, mats.CardChalk, interactParent);
            CreateChalkMark("Chalk_C3", 3, new Vector3(66.06f, 1.35f, Level0WorldDirector.CellToWorldCenter(22, 10).z), Quaternion.Euler(0f, -90f, 0f), mats.CardChalk, interactParent);
            CreateChalkMark("Chalk_C4", 4, new Vector3(Level0WorldDirector.CellToWorldCenter(13, 12).x, 1.35f, 39.06f), Quaternion.Euler(0f, 180f, 0f), mats.CardChalk, interactParent);
            CreateChalkMark("Chalk_C5", 5, new Vector3(3.15f, 1.35f, Level0WorldDirector.CellToWorldCenter(2, 14).z), Quaternion.Euler(0f, -90f, 0f), mats.CardChalk, interactParent);

            // Found Cassettes: Log 1 (15,08) & Log 2 (17,15) (Log 3 auto-triggers at Landing 2!)
            GameObject tape1 = SpawnStaticMesh("TapeLog1_Archive", cubeMesh, mats.DoorWood,
                Level0WorldDirector.CellToWorldCenter(15, 8, 0.25f), Quaternion.Euler(0f, 18f, 0f),
                new Vector3(0.28f, 0.08f, 0.16f), interactParent, false, staticRenderers);
            tape1.AddComponent<BoxCollider>();
            Level0Interactable i1 = tape1.AddComponent<Level0Interactable>();
            i1.promptLabel = "PLAY TAPE 01";
            i1.isFoundTape = true;
            i1.tapeLogIndex = 1;
            director.archiveTapeLog1Prop = tape1;

            GameObject tape2 = SpawnStaticMesh("TapeLog2_WarmTube", cubeMesh, mats.DoorWood,
                Level0WorldDirector.CellToWorldCenter(17, 15, 0.08f), Quaternion.Euler(0f, -24f, 0f),
                new Vector3(0.28f, 0.08f, 0.16f), interactParent, false, staticRenderers);
            tape2.AddComponent<BoxCollider>();
            Level0Interactable i2 = tape2.AddComponent<Level0Interactable>();
            i2.promptLabel = "PLAY TAPE 02";
            i2.isFoundTape = true;
            i2.tapeLogIndex = 2;
            director.tapeLog2Prop = tape2;

            objectsPlaced += count + 7;
            return count;
        }

        private static void BuildMenuMutationObjects(Transform menuParent, Mesh cubeMesh, Mesh quadMesh, MaterialPack mats, Level0WorldDirector director)
        {
            director.menuMutationObjects = new GameObject[5];

            // 0: Clean baseline placeholder
            director.menuMutationObjects[0] = new GameObject("MenuMut0_Baseline");
            director.menuMutationObjects[0].transform.SetParent(menuParent, false);

            // 1: Darkened overhead fixture patch near Zone 1 spawn
            GameObject m1 = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(m1.GetComponent<Collider>());
            m1.name = "MenuMut1_DeadTube";
            m1.transform.SetParent(menuParent, false);
            m1.transform.position = Level0WorldDirector.CellToWorldCenter(3, 3, CeilingHeight - 0.05f);
            m1.transform.localScale = new Vector3(1.18f, 0.06f, 0.58f);
            m1.GetComponent<Renderer>().sharedMaterial = mats.DiffuserDead;
            director.menuMutationObjects[1] = m1;

            // 2: Leaning wiped tube near pillar (03,03)
            GameObject m2 = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.DestroyImmediate(m2.GetComponent<Collider>());
            m2.name = "MenuMut2_LeaningTube";
            m2.transform.SetParent(menuParent, false);
            m2.transform.position = Level0WorldDirector.CellToWorldCenter(3, 3, 0.62f) + new Vector3(-0.55f, 0f, 0f);
            m2.transform.rotation = Quaternion.Euler(0f, 0f, 12f);
            m2.transform.localScale = new Vector3(0.04f, 0.62f, 0.04f);
            m2.GetComponent<Renderer>().sharedMaterial = mats.DoorWood;
            director.menuMutationObjects[2] = m2;

            // 3: Extra sticky note on pillar (03,03)
            GameObject m3 = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.DestroyImmediate(m3.GetComponent<Collider>());
            m3.name = "MenuMut3_StickyNote";
            m3.transform.SetParent(menuParent, false);
            m3.transform.position = Level0WorldDirector.CellToWorldCenter(3, 3, 1.48f) + new Vector3(-0.52f, 0f, 0f);
            m3.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            m3.transform.localScale = new Vector3(0.24f, 0.24f, 1f);
            m3.GetComponent<Renderer>().sharedMaterial = mats.CardStickyNote;
            director.menuMutationObjects[3] = m3;

            // 4: Paper cup + chalk mark shift
            GameObject m4 = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.DestroyImmediate(m4.GetComponent<Collider>());
            m4.name = "MenuMut4_CupPlaced";
            m4.transform.SetParent(menuParent, false);
            m4.transform.position = Level0WorldDirector.CellToWorldCenter(3, 2, 0.065f);
            m4.transform.localScale = new Vector3(0.085f, 0.065f, 0.085f);
            m4.GetComponent<Renderer>().sharedMaterial = mats.DoorWood;
            director.menuMutationObjects[4] = m4;
        }

        private static void BuildLightingAndFixtures(
            Transform lightRoot, Mesh quadMesh, Mesh cubeMesh, MaterialPack mats,
            Level0WorldDirector director, List<Renderer> staticRenderers, ref BuildResultStats stats)
        {
            int bakedCount = 0;

            // Zone 1 Intake Bay & Corridor B: #FFF7E0, 1.15, Range 10.5m
            int[][] z1Fixtures = { new[] { 2, 2 }, new[] { 4, 4 }, new[] { 8, 3 }, new[] { 1, 7 }, new[] { 6, 6 }, new[] { 9, 6 } };
            for (int i = 0; i < z1Fixtures.Length; i++)
            {
                PlaceBakedFixture($"Z1_Fix_{i}", z1Fixtures[i][0], z1Fixtures[i][1], CeilingHeight - 0.02f,
                    new Color(1.0f, 0.969f, 0.878f), 1.15f, 10.5f, mats.DiffuserLitZ1, lightRoot, quadMesh, staticRenderers);
                bakedCount++;
            }

            // Zone 2 Wet Hall: #EFE8C2, 0.95, Range 9.8m + Micro-Detail #9 left-tube pattern break (F2-1..F2-6)
            int[][] z2Fixtures = { new[] { 12, 3 }, new[] { 15, 3 }, new[] { 19, 3 }, new[] { 16, 6 }, new[] { 16, 9 } };
            for (int i = 0; i < z2Fixtures.Length; i++)
            {
                PlaceBakedFixture($"Z2_Fix_{i}", z2Fixtures[i][0], z2Fixtures[i][1], CeilingHeight - 0.02f,
                    new Color(0.937f, 0.910f, 0.761f), 0.95f, 9.8f, mats.DiffuserLitZ2, lightRoot, quadMesh, staticRenderers);
                bakedCount++;
            }
            for (int f = 0; f < 6; f++)
            {
                int fx = 13 + f * 2;
                bool isF26 = (f == 5); // F2-6 at (23,06): North=LIT, South=DEAD! (breaks pattern!)
                Vector3 basePos = Level0WorldDirector.CellToWorldCenter(fx, 6, CeilingHeight - 0.02f);
                SpawnStaticMesh($"F2_{f + 1}_NorthTube", quadMesh, isF26 ? mats.DiffuserLitZ2 : mats.DiffuserDead,
                    basePos + new Vector3(0f, 0f, 0.28f), Quaternion.Euler(-90f, 0f, 0f), new Vector3(1.18f, 0.24f, 1f), lightRoot, false, staticRenderers);
                SpawnStaticMesh($"F2_{f + 1}_SouthTube", quadMesh, isF26 ? mats.DiffuserDead : mats.DiffuserLitZ2,
                    basePos + new Vector3(0f, 0f, -0.28f), Quaternion.Euler(-90f, 0f, 0f), new Vector3(1.18f, 0.24f, 1f), lightRoot, false, staticRenderers);
                CreateBakedPoint($"F2_{f + 1}_Pt", basePos + Vector3.down * 0.14f, new Color(0.937f, 0.910f, 0.761f), 0.90f, 9.8f, lightRoot);
                bakedCount++;
            }

            // Zone 3: ZERO white baked lights! ONLY 1 dim red EXIT Point (#B02020, 0.45, 5.5m) at (14,11)
            CreateBakedPoint("Z3_ExitRed_Pt", new Vector3(42.5f, 2.75f, Level0WorldDirector.CellToWorldCenter(14, 11).z),
                new Color(0.690f, 0.125f, 0.125f), 0.45f, 5.5f, lightRoot);
            bakedCount++;

            // Zone 3 Blackout wave visual diffusers (5 fixtures along Z=11) + F3-NEW warm tube at (17,15)
            director.blackoutWaveDiffusers = new Renderer[5];
            for (int i = 0; i < 5; i++)
            {
                int cx = 21 - i * 2;
                GameObject d = SpawnStaticMesh($"Z3_WaveDiffuser_{i}", quadMesh, mats.DiffuserLitZ3,
                    Level0WorldDirector.CellToWorldCenter(cx, 11, CeilingHeight - 0.02f),
                    Quaternion.Euler(-90f, 0f, 0f), new Vector3(1.18f, 0.58f, 1f), lightRoot, false, staticRenderers);
                director.blackoutWaveDiffusers[i] = d.GetComponent<Renderer>();
            }
            director.diffuserLitZ3Mat = mats.DiffuserLitZ3;
            director.diffuserWarmNewMat = mats.DiffuserLitZ1;
            director.diffuserDeadMat = mats.DiffuserDead;

            SpawnStaticMesh("Z3_F3New_WarmTube", quadMesh, mats.DiffuserLitZ1,
                Level0WorldDirector.CellToWorldCenter(17, 15, CeilingHeight - 0.02f),
                Quaternion.Euler(-90f, 0f, 0f), new Vector3(1.18f, 0.58f, 1f), lightRoot, false, staticRenderers);

            // Zone 4 Breaker Wing: #F2F6EC, 1.00, Range 10.0m
            int[][] z4Fixtures = { new[] { 6, 13 }, new[] { 6, 15 }, new[] { 10, 14 }, new[] { 11, 11 } };
            for (int i = 0; i < z4Fixtures.Length; i++)
            {
                PlaceBakedFixture($"Z4_Fix_{i}", z4Fixtures[i][0], z4Fixtures[i][1], CeilingHeight - 0.02f,
                    new Color(0.949f, 0.965f, 0.925f), 1.00f, 10.0f, mats.DiffuserLitZ4, lightRoot, quadMesh, staticRenderers);
                bakedCount++;
            }

            // Zone 5 Stairwell: #D8DFD5, 0.65, Range 8.5m per landing
            float[] landingYs = { 2.85f, -0.55f, -3.95f, -7.35f, -10.75f };
            float[] landingZs = { 45.0f, 34.5f, 43.5f, 34.5f, 45.0f };
            for (int i = 0; i < landingYs.Length; i++)
            {
                CreateBakedPoint($"Z5_Stair_{i}", new Vector3(6.0f, landingYs[i], landingZs[i]),
                    new Color(0.847f, 0.875f, 0.835f), 0.65f, 8.5f, lightRoot);
                bakedCount++;
            }

            // Pooled Dynamic Room Lights (strictly <= 3 enabled simultaneously via Level0WorldDirector!)
            director.blackoutWaveLights = new Light[2];
            for (int i = 0; i < 2; i++)
            {
                director.blackoutWaveLights[i] = CreateDynamicPoint($"Dyn_Z3Wave_{i}",
                    Level0WorldDirector.CellToWorldCenter(21 - i * 2, 11, 3.22f),
                    new Color(0.93f, 0.96f, 0.88f), 1.0f, 9.5f, lightRoot);
            }
            director.f3NewWarmLight = CreateDynamicPoint("Dyn_F3NewWarm",
                Level0WorldDirector.CellToWorldCenter(17, 15, 3.22f),
                new Color(1.0f, 0.94f, 0.78f), 1.05f, 9.5f, lightRoot);
            director.zone4HallLight = CreateDynamicPoint("Dyn_Z4Hall",
                Level0WorldDirector.CellToWorldCenter(9, 13, 3.22f),
                new Color(0.95f, 0.97f, 0.92f), 0.95f, 9.0f, lightRoot);
            director.zone4WestLight = CreateDynamicPoint("Dyn_Z4West",
                Level0WorldDirector.CellToWorldCenter(5, 14, 3.22f),
                new Color(0.95f, 0.97f, 0.92f), 0.95f, 9.0f, lightRoot);
            director.sodiumLampLeft = CreateDynamicPoint("Dyn_SodiumL",
                new Vector3(5.6f, -10.65f, 54.0f), new Color(0.851f, 0.420f, 0.541f), 0.75f, 11.5f, lightRoot);
            director.sodiumLampRight = CreateDynamicPoint("Dyn_SodiumR",
                new Vector3(9.4f, -10.65f, 54.0f), new Color(0.851f, 0.420f, 0.541f), 0.75f, 11.5f, lightRoot);

            stats.LightsBaked = bakedCount;
            stats.DynamicLightsRegistered = 7; // Pool cap enforces <= 3 active at runtime (+1 torch = <= 4 total)
        }

        private static void PlaceBakedFixture(
            string name, int cx, int cz, float y, Color color, float intensity, float range,
            Material diffuserMat, Transform parent, Mesh quadMesh, List<Renderer> staticRenderers)
        {
            Vector3 pos = Level0WorldDirector.CellToWorldCenter(cx, cz, y);
            SpawnStaticMesh(name + "_Panel", quadMesh, diffuserMat, pos, Quaternion.Euler(-90f, 0f, 0f),
                new Vector3(1.18f, 0.58f, 1f), parent, false, staticRenderers);
            CreateBakedPoint(name + "_Pt", pos + Vector3.down * 0.14f, color, intensity, range, parent);
        }

        private static void CreateBakedPoint(string name, Vector3 pos, Color color, float intensity, float range, Transform parent)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.lightmapBakeType = LightmapBakeType.Baked;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.Soft;
        }

        private static Light CreateDynamicPoint(string name, Vector3 pos, Color color, float intensity, float range, Transform parent)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.lightmapBakeType = LightmapBakeType.Realtime;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            l.enabled = false;
            return l;
        }

        private static void ApplyLiminalityRenderSettings()
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientIntensity = 0f;
            RenderSettings.ambientSkyColor = Color.black;
            RenderSettings.ambientEquatorColor = Color.black;
            RenderSettings.ambientGroundColor = Color.black;
            RenderSettings.ambientLight = Color.black;
            RenderSettings.fog = false;
            RenderSettings.skybox = null;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.reflectionIntensity = 0f;
            RenderSettings.customReflectionTexture = null;
            RenderSettings.subtractiveShadowColor = Color.black;
        }

        private static LightingSettings CreateAndApplyLightingSettings()
        {
            LightingSettings ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(LightSettingsPath);
            if (ls == null)
            {
                ls = new LightingSettings();
                AssetDatabase.CreateAsset(ls, LightSettingsPath);
            }

            ls.bakedGI = true;
            ls.realtimeGI = false;
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveCPU;
            ls.directionalityMode = LightmapsMode.NonDirectional;
            ls.mixedBakeMode = MixedLightingMode.Shadowmask;
            ls.indirectScale = 0.1f; // Exact Liminality Light.lighting parity!
            ls.ao = false;
            ls.maxBounces = 1;
            ls.directSampleCount = 64;
            ls.indirectSampleCount = 256;
            ls.environmentSampleCount = 32;
            ls.lightmapResolution = 16f;
            ls.lightmapMaxSize = 2048;
            ls.lightmapPadding = 4;
            ls.lightmapCompression = LightmapCompression.None; // Eliminates pink/green/black blotches!
            ls.denoiserTypeDirect = LightingSettings.DenoiserType.None;
            ls.denoiserTypeIndirect = LightingSettings.DenoiserType.None;
            ls.denoiserTypeAO = LightingSettings.DenoiserType.None;
            ls.filterTypeDirect = LightingSettings.FilterType.ATrous;
            ls.filterTypeIndirect = LightingSettings.FilterType.ATrous;
            ls.filterTypeAO = LightingSettings.FilterType.ATrous;
            ls.filteringAtrousPositionSigmaDirect = 0.5f;
            ls.filteringAtrousPositionSigmaIndirect = 1.0f;
            ls.filteringAtrousPositionSigmaAO = 0.5f;

            EditorUtility.SetDirty(ls);
            Lightmapping.lightingSettings = ls;
            AssetDatabase.SaveAssets();
            return ls;
        }

        private static GameObject SpawnStaticMesh(
            string name, Mesh mesh, Material mat, Vector3 pos, Quaternion rot, Vector3 scale,
            Transform parent, bool contributeGi, List<Renderer> staticRenderers)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = scale;

            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            if (contributeGi)
            {
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI | StaticEditorFlags.BatchingStatic);
                go.AddComponent<BoxCollider>();
                staticRenderers.Add(mr);
            }
            return go;
        }

        private static void SpawnStaticPart(string name, Mesh mesh, Material mat, Vector3 localPos, Vector3 localScale, Transform parent, bool collider)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (collider) go.AddComponent<BoxCollider>();
        }

        private static GameObject CreateEvidenceCard(
            string name, Material mat, Vector3 pos, Quaternion rot, Vector3 scale,
            string id, string title, int zone, string note, Transform parent)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            AttachEvidence(go, id, title, zone, note);
            return go;
        }

        private static void AttachEvidence(GameObject go, string id, string title, int zone, string note)
        {
            Level0Interactable inter = go.AddComponent<Level0Interactable>();
            inter.promptLabel = "INSPECT";
            inter.isEvidence = true;
            inter.evidenceId = id;
            inter.evidenceTitle = title;
            inter.evidenceZone = zone;
            inter.evidenceNote = note;
            inter.inspectSubtitle = note;
        }

        private static void CreateChalkMark(string name, int cpIdx, Vector3 pos, Quaternion rot, Material mat, Transform parent)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = new Vector3(0.45f, 0.45f, 1f);
            go.GetComponent<Renderer>().sharedMaterial = mat;
            Level0Interactable inter = go.AddComponent<Level0Interactable>();
            inter.promptLabel = "MARK C" + cpIdx;
            inter.isChalkCheckpoint = true;
            inter.checkpointIndex = cpIdx;
        }

        private struct MaterialPack
        {
            public Material WallWetOlive;
            public Material WallTideLine40;
            public Material WallPatched;
            public Material CarpetMain;
            public Material CarpetWetDark;
            public Material CarpetDeskCrush;
            public Material CarpetDoorArc;
            public Material CeilingGrid;
            public Material CeilingOffset;
            public Material ConcreteStairwell;
            public Material DoorWood;
            public Material GlassPane;
            public Material DiffuserLitZ1;
            public Material DiffuserLitZ2;
            public Material DiffuserLitZ3;
            public Material DiffuserLitZ4;
            public Material DiffuserDead;
            public Material ExitRedUnlit;
            public Material ExitRedSign;
            public Material SodiumTube;
            public Material StainQuad;
            public Material CardPencilNotes;
            public Material CardExtTag;
            public Material CardStickyNote;
            public Material CardArrows;
            public Material CardVisitorLog;
            public Material CardBreakerDir;
            public Material CardChalk;
            public Material CardFloor1;
            public int MaterialCount;
        }

        private static MaterialPack BuildMaterialPack(Dictionary<string, Texture2D> genTex)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) urpLit = Shader.Find("Universal Render Pipeline/Simple Lit");
            Shader urpUnlit = Shader.Find("Universal Render Pipeline/Unlit");

            Texture2D wallTex = LoadLimTex("WallTexture_LVL0.png");
            if (wallTex == null) wallTex = LoadLimTex("WallTexture.png");
            Texture2D wallNorm = LoadLimTex("WallTexture_NM_0.png");
            Texture2D roofTex = LoadLimTex("RoofTexture.png");
            Texture2D roofNorm = LoadLimTex("RoofTexture_MN.png");
            Texture2D carpetTex = LoadLimTex("backrooms_ground.png");
            Texture2D carpetNorm = LoadLimTex("CarpetTexture_NM.png");
            Texture2D concreteTex = LoadLimTex("enduit_004.png");
            Texture2D doorTex = LoadLimTex("Old_white_wooden_doort_BaseColor.png");
            Texture2D doorNorm = LoadLimTex("Old_white_wooden_door_Normal.png");

            MaterialPack p = new MaterialPack();
            p.WallWetOlive = SaveLitMat("M_Wall_WetOlive", urpLit, wallTex, wallNorm, new Color(0.88f, 0.85f, 0.68f), 0.14f, 0.55f, Vector2.one, Vector2.zero);
            p.WallTideLine40 = SaveLitMat("M_Wall_TideLine40", urpLit, genTex["Wall_TideLine40"], wallNorm, Color.white, 0.22f, 0.55f, Vector2.one, Vector2.zero);
            p.WallPatched = SaveLitMat("M_Wall_Patched", urpLit, wallTex, wallNorm, new Color(0.76f, 0.75f, 0.66f), 0.08f, 0.35f, Vector2.one, Vector2.zero);

            p.CarpetMain = SaveLitMat("M_Carpet_Main", urpLit, carpetTex, carpetNorm, new Color(0.92f, 0.89f, 0.82f), 0.05f, 0.45f, Vector2.one, Vector2.zero);
            p.CarpetWetDark = SaveLitMat("M_Carpet_WetDark", urpLit, carpetTex, carpetNorm, new Color(0.64f, 0.60f, 0.54f), 0.26f, 0.45f, Vector2.one, Vector2.zero);
            p.CarpetDeskCrush = SaveLitMat("M_Carpet_DeskCrush", urpLit, genTex["Carpet_DeskCrush"], carpetNorm, Color.white, 0.08f, 0.40f, Vector2.one, Vector2.zero);
            p.CarpetDoorArc = SaveLitMat("M_Carpet_DoorArc", urpLit, genTex["Carpet_DoorArc"], carpetNorm, Color.white, 0.12f, 0.40f, Vector2.one, Vector2.zero);

            p.CeilingGrid = SaveLitMat("M_Ceiling_Grid", urpLit, roofTex, roofNorm, new Color(0.94f, 0.94f, 0.91f), 0.06f, 0.50f, Vector2.one, Vector2.zero);
            p.CeilingOffset = SaveLitMat("M_Ceiling_Offset", urpLit, roofTex, roofNorm, new Color(0.90f, 0.90f, 0.86f), 0.08f, 0.50f, Vector2.one, new Vector2(0.10f, 0.10f));
            p.ConcreteStairwell = SaveLitMat("M_Concrete_Stairwell", urpLit, concreteTex, null, new Color(0.62f, 0.64f, 0.62f), 0.10f, 0.40f, Vector2.one, Vector2.zero);
            p.DoorWood = SaveLitMat("M_Door_Wood", urpLit, doorTex, doorNorm, new Color(0.76f, 0.74f, 0.70f), 0.16f, 0.45f, Vector2.one, Vector2.zero);

            p.GlassPane = SaveUnlitMat("M_Door_Glass", urpUnlit, null, new Color(0.55f, 0.66f, 0.62f, 0.36f), true);

            p.DiffuserLitZ1 = SaveUnlitMat("M_Diffuser_Lit_Z1", urpUnlit, null, new Color(1.0f, 0.969f, 0.878f), false);
            p.DiffuserLitZ2 = SaveUnlitMat("M_Diffuser_Lit_Z2", urpUnlit, null, new Color(0.937f, 0.910f, 0.761f), false);
            p.DiffuserLitZ3 = SaveUnlitMat("M_Diffuser_Lit_Z3", urpUnlit, null, new Color(0.92f, 0.95f, 0.86f), false);
            p.DiffuserLitZ4 = SaveUnlitMat("M_Diffuser_Lit_Z4", urpUnlit, null, new Color(0.949f, 0.965f, 0.925f), false);
            p.DiffuserDead = SaveUnlitMat("M_Diffuser_Dead", urpUnlit, null, new Color(0.14f, 0.14f, 0.13f), false);

            p.ExitRedUnlit = SaveUnlitMat("M_ExitRed_Unlit", urpUnlit, null, new Color(0.851f, 0.169f, 0.169f), false);
            p.ExitRedSign = SaveUnlitMat("M_ExitRed_Sign", urpUnlit, genTex["Card_ExitSign"], Color.white, false);
            p.SodiumTube = SaveUnlitMat("M_SodiumTube", urpUnlit, null, new Color(0.851f, 0.420f, 0.541f), false);

            p.StainQuad = SaveUnlitMat("M_Stain_Quad", urpUnlit, genTex["Card_Stain"], new Color(1f, 1f, 1f, 0.72f), true);
            p.CardPencilNotes = SaveLitMat("M_Card_PencilNotes", urpLit, genTex["Card_PencilNotes"], null, Color.white, 0.05f, 0f, Vector2.one, Vector2.zero);
            p.CardExtTag = SaveLitMat("M_Card_ExtTag", urpLit, genTex["Card_ExtinguisherTag"], null, Color.white, 0.05f, 0f, Vector2.one, Vector2.zero);
            p.CardStickyNote = SaveLitMat("M_Card_StickyNote", urpLit, genTex["Card_StickyBackIn5"], null, Color.white, 0.05f, 0f, Vector2.one, Vector2.zero);
            p.CardArrows = SaveLitMat("M_Card_Arrows", urpLit, genTex["Card_Arrows"], null, Color.white, 0.05f, 0f, Vector2.one, Vector2.zero);
            p.CardVisitorLog = SaveLitMat("M_Card_VisitorLog", urpLit, genTex["Card_VisitorLog"], null, Color.white, 0.05f, 0f, Vector2.one, Vector2.zero);
            p.CardBreakerDir = SaveLitMat("M_Card_BreakerDir", urpLit, genTex["Card_BreakerDirectory"], null, Color.white, 0.05f, 0f, Vector2.one, Vector2.zero);
            p.CardChalk = SaveUnlitMat("M_Card_Chalk", urpUnlit, genTex["Chalk_Cross"], Color.white, true);
            p.CardFloor1 = SaveLitMat("M_Card_Floor1", urpLit, genTex["Card_Floor1"], null, Color.white, 0.08f, 0f, Vector2.one, Vector2.zero);

            p.MaterialCount = 29;
            return p;
        }

        private static Texture2D LoadLimTex(string filename)
        {
            return AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/LiminalityPort/Textures/{filename}");
        }

        private static Material SaveLitMat(string name, Shader sh, Texture2D albedo, Texture2D normal, Color tint, float smoothness, float bumpScale, Vector2 scale, Vector2 offset)
        {
            string path = $"{GenMatDir}/{name}.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) m = new Material(sh);
            m.shader = sh;
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", 0f);
            if (albedo != null)
            {
                m.SetTexture("_BaseMap", albedo);
                m.SetTextureScale("_BaseMap", scale);
                m.SetTextureOffset("_BaseMap", offset);
            }
            if (normal != null)
            {
                m.SetTexture("_BumpMap", normal);
                m.SetFloat("_BumpScale", bumpScale);
                m.EnableKeyword("_NORMALMAP");
            }
            if (AssetDatabase.GetAssetPath(m) == "") AssetDatabase.CreateAsset(m, path);
            else EditorUtility.SetDirty(m);
            return m;
        }

        private static Material SaveUnlitMat(string name, Shader sh, Texture2D tex, Color color, bool transparent)
        {
            string path = $"{GenMatDir}/{name}.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) m = new Material(sh);
            m.shader = sh;
            m.SetColor("_BaseColor", color);
            if (tex != null) m.SetTexture("_BaseMap", tex);
            if (transparent)
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_ZWrite", 0f);
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                m.renderQueue = (int)RenderQueue.Transparent;
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            if (AssetDatabase.GetAssetPath(m) == "") AssetDatabase.CreateAsset(m, path);
            else EditorUtility.SetDirty(m);
            return m;
        }

        private static Dictionary<string, Texture2D> GenerateAllProceduralTextures()
        {
            var dict = new Dictionary<string, Texture2D>();
            dict["Wall_TideLine40"] = MakeTideLineTexture("Wall_TideLine40.png");
            dict["Carpet_DeskCrush"] = MakeDeskCrushTexture("Carpet_DeskCrush.png");
            dict["Carpet_DoorArc"] = MakeDoorArcTexture("Carpet_DoorArc.png");
            dict["Card_Stain"] = MakeStainTexture("Card_Stain.png");
            dict["Card_PencilNotes"] = MakeCardTexture("Card_PencilNotes.png", new Color(0.84f, 0.80f, 0.62f), new Color(0.20f, 0.19f, 0.17f), 3);
            dict["Card_ExtinguisherTag"] = MakeCardTexture("Card_ExtinguisherTag.png", new Color(0.86f, 0.83f, 0.72f), new Color(0.55f, 0.16f, 0.14f), 4);
            dict["Card_StickyBackIn5"] = MakeCardTexture("Card_StickyBackIn5.png", new Color(0.92f, 0.84f, 0.42f), new Color(0.18f, 0.17f, 0.14f), 2);
            dict["Card_Arrows"] = MakeArrowsTexture("Card_Arrows.png");
            dict["Card_ExitSign"] = MakeExitSignTexture("Card_ExitSign.png");
            dict["Card_VisitorLog"] = MakeCardTexture("Card_VisitorLog.png", new Color(0.88f, 0.86f, 0.78f), new Color(0.16f, 0.16f, 0.18f), 6);
            dict["Card_BreakerDirectory"] = MakeCardTexture("Card_BreakerDirectory.png", new Color(0.85f, 0.83f, 0.74f), new Color(0.15f, 0.15f, 0.14f), 8);
            dict["Chalk_Cross"] = MakeChalkCrossTexture("Chalk_Cross.png");
            dict["Card_Floor1"] = MakeCardTexture("Card_Floor1.png", new Color(0.18f, 0.19f, 0.18f), new Color(0.90f, 0.89f, 0.84f), 1);
            return dict;
        }

        private static Texture2D SavePng(Texture2D tex, string fileName)
        {
            string fullPath = $"{GenTexDir}/{fileName}";
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(fullPath, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(fullPath);
        }

        private static Texture2D MakeTideLineTexture(string name)
        {
            int w = 256, h = 256;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            int tideY = Mathf.RoundToInt(h * (0.40f / CeilingHeight)); // exact 40cm waterline height
            Color dry = new Color(0.80f, 0.76f, 0.56f, 1f);
            Color wet = new Color(0.46f, 0.36f, 0.22f, 1f);
            Color ring = new Color(0.32f, 0.24f, 0.14f, 1f);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float stripe = ((x / 16) % 2 == 0) ? 0.96f : 1.03f;
                    float wave = Mathf.Sin(x * 0.12f) * 2.5f;
                    float d = y - (tideY + wave);
                    Color c = d < 0 ? Color.Lerp(wet, ring, Mathf.Clamp01(1f + d / 5f)) : Color.Lerp(ring, dry, Mathf.Clamp01(d / 12f));
                    c *= stripe;
                    c.a = 1f;
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return SavePng(tex, name);
        }

        private static Texture2D MakeDeskCrushTexture(string name)
        {
            int s = 256;
            Texture2D tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            Color carpet = new Color(0.55f, 0.49f, 0.36f, 1f);
            Color crush = new Color(0.28f, 0.24f, 0.17f, 1f);
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    bool leg = ((x > 36 && x < 68) || (x > 188 && x < 220)) && ((y > 48 && y < 80) || (y > 176 && y < 208));
                    tex.SetPixel(x, y, leg ? crush : carpet);
                }
            tex.Apply();
            return SavePng(tex, name);
        }

        private static Texture2D MakeDoorArcTexture(string name)
        {
            int s = 256;
            Texture2D tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            Color carpet = new Color(0.55f, 0.49f, 0.36f, 1f);
            Color worn = new Color(0.36f, 0.32f, 0.24f, 1f);
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float dx = x - 64f, dy = y - 64f;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    bool arc = dx >= 0 && dy >= 0 && Mathf.Abs(dist - 110f) < 12f;
                    tex.SetPixel(x, y, arc ? worn : carpet);
                }
            tex.Apply();
            return SavePng(tex, name);
        }

        private static Texture2D MakeStainTexture(string name)
        {
            int s = 128;
            Texture2D tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(64f, 64f)) / 56f;
                    float a = Mathf.Clamp01(1f - d * d);
                    tex.SetPixel(x, y, new Color(0.32f, 0.26f, 0.16f, a * 0.85f));
                }
            tex.Apply();
            return SavePng(tex, name);
        }

        private static Texture2D MakeCardTexture(string name, Color bg, Color ink, int lineCount)
        {
            int w = 256, h = 192;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool border = x < 6 || x >= w - 6 || y < 6 || y >= h - 6;
                    tex.SetPixel(x, y, border ? Color.Lerp(bg, ink, 0.35f) : bg);
                }

            for (int l = 0; l < lineCount; l++)
            {
                int ly = h - 28 - l * ((h - 52) / Mathf.Max(1, lineCount));
                int len = w - 48 - (l % 3) * 28;
                for (int y = ly - 3; y <= ly + 3; y++)
                    for (int x = 22; x < 22 + len; x++)
                        if (x >= 0 && x < w && y >= 0 && y < h)
                            tex.SetPixel(x, y, ink);
            }
            tex.Apply();
            return SavePng(tex, name);
        }

        private static Texture2D MakeArrowsTexture(string name)
        {
            int w = 256, h = 128;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            Color bg = new Color(0.76f, 0.72f, 0.54f, 1f);
            Color gouge = new Color(0.28f, 0.25f, 0.18f, 1f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool bar1 = Mathf.Abs(y - 44) <= 4 && x > 24 && x < 220;
                    bool bar2 = Mathf.Abs(y - 84) <= 4 && x > 24 && x < 220;
                    bool tip1 = x >= 190 && x < 226 && Mathf.Abs((x - 190) - Mathf.Abs(y - 44) * 1.4f) < 6f;
                    bool tip2 = x >= 190 && x < 226 && Mathf.Abs((x - 190) - Mathf.Abs(y - 84) * 1.4f) < 6f;
                    tex.SetPixel(x, y, (bar1 || bar2 || tip1 || tip2) ? gouge : bg);
                }
            tex.Apply();
            return SavePng(tex, name);
        }

        private static Texture2D MakeExitSignTexture(string name)
        {
            int w = 256, h = 128;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            Color red = new Color(0.851f, 0.169f, 0.169f, 1f);
            Color glow = new Color(1.0f, 0.72f, 0.72f, 1f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool border = x < 8 || x >= w - 8 || y < 8 || y >= h - 8;
                    bool block = x > 38 && x < w - 38 && y > 34 && y < h - 34 && ((x - 38) / 18) % 2 == 0;
                    tex.SetPixel(x, y, border ? Color.black : (block ? glow : red));
                }
            tex.Apply();
            return SavePng(tex, name);
        }

        private static Texture2D MakeChalkCrossTexture(string name)
        {
            int s = 128;
            Texture2D tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            Color clear = new Color(0f, 0f, 0f, 0f);
            Color chalk = new Color(0.90f, 0.89f, 0.84f, 0.86f);
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    bool diag1 = Mathf.Abs(x - y) <= 6 && x > 18 && x < s - 18;
                    bool diag2 = Mathf.Abs(x - (s - 1 - y)) <= 6 && x > 18 && x < s - 18;
                    bool ring = Mathf.Abs(Vector2.Distance(new Vector2(x, y), new Vector2(64f, 64f)) - 44f) <= 4f;
                    tex.SetPixel(x, y, (diag1 || diag2 || ring) ? chalk : clear);
                }
            tex.Apply();
            return SavePng(tex, name);
        }

        private static Mesh GetOrCreateUnitBoxMesh(string assetName)
        {
            return GetOrCreateUvTiledBoxMesh(assetName, 1f, 1f, 1f, 1f, 1f, 1f);
        }

        private static Mesh GetOrCreateUvTiledBoxMesh(string assetName, float sx, float sy, float sz, float ux, float uy, float uz)
        {
            string path = $"{GenMeshDir}/{assetName}.asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null && existing.uv2 != null && existing.uv2.Length > 0)
                return existing;

            float hx = sx * 0.5f, hy = sy * 0.5f, hz = sz * 0.5f;
            Vector3[] v =
            {
                // +Z
                new(-hx,-hy,hz), new(hx,-hy,hz), new(hx,hy,hz), new(-hx,hy,hz),
                // -Z
                new(hx,-hy,-hz), new(-hx,-hy,-hz), new(-hx,hy,-hz), new(hx,hy,-hz),
                // +X
                new(hx,-hy,hz), new(hx,-hy,-hz), new(hx,hy,-hz), new(hx,hy,hz),
                // -X
                new(-hx,-hy,-hz), new(-hx,-hy,hz), new(-hx,hy,hz), new(-hx,hy,-hz),
                // +Y
                new(-hx,hy,hz), new(hx,hy,hz), new(hx,hy,-hz), new(-hx,hy,-hz),
                // -Y
                new(-hx,-hy,-hz), new(hx,-hy,-hz), new(hx,-hy,hz), new(-hx,-hy,hz)
            };
            Vector2[] uv =
            {
                new(0,0),new(ux,0),new(ux,uy),new(0,uy),
                new(0,0),new(ux,0),new(ux,uy),new(0,uy),
                new(0,0),new(uz,0),new(uz,uy),new(0,uy),
                new(0,0),new(uz,0),new(uz,uy),new(0,uy),
                new(0,0),new(ux,0),new(ux,uz),new(0,uz),
                new(0,0),new(ux,0),new(ux,uz),new(0,uz)
            };
            int[] tris = new int[36];
            for (int f = 0; f < 6; f++)
            {
                int o = f * 4, t = f * 6;
                // Unity LH outward-facing winding: cross(p1-p0, p2-p0) == outward face normal
                tris[t + 0] = o + 0; tris[t + 1] = o + 1; tris[t + 2] = o + 2;
                tris[t + 3] = o + 0; tris[t + 4] = o + 2; tris[t + 5] = o + 3;
            }

            Mesh m = new Mesh { name = assetName, vertices = v, uv = uv, triangles = tris };
            m.RecalculateNormals();
            m.RecalculateBounds();
            Unwrapping.GenerateSecondaryUVSet(m);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static Mesh GetOrCreateQuadMesh(string assetName)
        {
            string path = $"{GenMeshDir}/{assetName}.asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null && existing.uv2 != null && existing.uv2.Length > 0)
                return existing;

            Mesh m = new Mesh
            {
                name = assetName,
                vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) },
                uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
                triangles = new[] { 0, 2, 1, 0, 3, 2 }
            };
            m.RecalculateNormals();
            m.RecalculateBounds();
            Unwrapping.GenerateSecondaryUVSet(m);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static Mesh GetOrCreateStairFlightMesh(string assetName, float width, float drop, float run, int steps)
        {
            string path = $"{GenMeshDir}/{assetName}.asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null && existing.uv2 != null && existing.uv2.Length > 0)
                return existing;

            List<Vector3> verts = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();
            float hw = width * 0.5f;
            float dy = drop / steps;
            float dz = run / steps;

            for (int i = 0; i < steps; i++)
            {
                float yTop = -i * dy;
                float yBot = -(i + 1) * dy;
                float z0 = i * dz;
                float z1 = (i + 1) * dz;

                // Riser (vertical front face)
                int b = verts.Count;
                verts.Add(new Vector3(-hw, yBot, z0)); verts.Add(new Vector3(hw, yBot, z0));
                verts.Add(new Vector3(hw, yTop, z0)); verts.Add(new Vector3(-hw, yTop, z0));
                uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(1, 0.25f)); uvs.Add(new Vector2(0, 0.25f));
                tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
                tris.Add(b); tris.Add(b + 3); tris.Add(b + 2);

                // Tread (horizontal top face)
                b = verts.Count;
                verts.Add(new Vector3(-hw, yBot, z0)); verts.Add(new Vector3(hw, yBot, z0));
                verts.Add(new Vector3(hw, yBot, z1)); verts.Add(new Vector3(-hw, yBot, z1));
                uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(1, 0.35f)); uvs.Add(new Vector2(0, 0.35f));
                tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
                tris.Add(b); tris.Add(b + 3); tris.Add(b + 2);
            }

            Mesh m = new Mesh { name = assetName, vertices = verts.ToArray(), uv = uvs.ToArray(), triangles = tris.ToArray() };
            m.RecalculateNormals();
            m.RecalculateBounds();
            Unwrapping.GenerateSecondaryUVSet(m);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
    }
}
