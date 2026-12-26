using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Backrooms.Runtime.Boot;
using Backrooms.Runtime.Platform;

namespace Backrooms.Editor
{
    public static class HeadlessAndroidBuilder
    {
        public const string GameTitle = "Backrooms: Unlisted";
        public const string AndroidPackageId = "com.backrooms.unlisted";

        private const string ScenePath = "Assets/Scenes/Boot.unity";
        private const string BaseMaterialPath = "Assets/Materials/BackroomsBase.mat";
        private const string EmissiveMaterialPath = "Assets/Materials/BackroomsEmissive.mat";
        private const string VivoxTempResourcePath = "Assets/Resources/VivoxRuntimeConfig.json";

        public static void BuildApk()
        {
            PreBuildSelfTests.RunAllOrThrow();

            string outputPath = GetArg("-customBuildPath", "build/Android/BackroomsUnlisted.apk");
            string outputDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }

            bool injectedVivoxConfig = TryWriteTemporaryVivoxConfig();

            try
            {
                Directory.CreateDirectory("Assets/Scenes");
                Directory.CreateDirectory("Assets/Materials");
                AssetDatabase.Refresh();

                Material baseMat = EnsureMaterial(BaseMaterialPath, emissive: false);
                Material emissiveMat = EnsureMaterial(EmissiveMaterialPath, emissive: true);

                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var bootObj = new GameObject("BackroomsBoot");
                BackroomsBoot boot = bootObj.AddComponent<BackroomsBoot>();
                boot.baseMaterial = baseMat;
                boot.emissiveMaterial = emissiveMat;

                EditorSceneManager.SaveScene(scene, ScenePath);
                EditorBuildSettings.scenes = new[]
                {
                    new EditorBuildSettingsScene(ScenePath, true)
                };

                PlayerSettings.companyName = "UnlistedStudio";
                PlayerSettings.productName = GameTitle;
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, AndroidPackageId);
                PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.GameActivity;
                EditorUserBuildSettings.buildAppBundle = false;

                var options = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = outputPath,
                    target = BuildTarget.Android,
                    options = BuildOptions.None
                };

                BuildReport report = BuildPipeline.BuildPlayer(options);
                if (report.summary.result != BuildResult.Succeeded)
                {
                    throw new Exception(
                        $"[Backrooms: Unlisted] Android build failed: {report.summary.result} ({report.summary.totalErrors} errors)");
                }

                Debug.Log($"[Backrooms: Unlisted] APK built successfully ({report.summary.totalSize} bytes) at: {outputPath}");
            }
            finally
            {
                if (injectedVivoxConfig && File.Exists(VivoxTempResourcePath))
                {
                    File.Delete(VivoxTempResourcePath);
                    string metaPath = VivoxTempResourcePath + ".meta";
                    if (File.Exists(metaPath)) File.Delete(metaPath);
                    Debug.Log("[Backrooms: Unlisted] Cleaned up temporary CI VivoxRuntimeConfig.json.");
                }
            }
        }

        private static Material EnsureMaterial(string assetPath, bool emissive)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                Shader shader = Shader.Find("Standard") ?? Shader.Find("Mobile/Diffuse");
                mat = new Material(shader);
                mat.SetFloat("_Glossiness", 0.15f);
                if (emissive)
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", new Color(0.95f, 0.94f, 0.86f));
                }
                AssetDatabase.CreateAsset(mat, assetPath);
                AssetDatabase.SaveAssets();
            }
            return mat;
        }

        private static bool TryWriteTemporaryVivoxConfig()
        {
            string server = Environment.GetEnvironmentVariable("VIVOX_SERVER");
            string domain = Environment.GetEnvironmentVariable("VIVOX_DOMAIN");
            string issuer = Environment.GetEnvironmentVariable("VIVOX_ISSUER");

            if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(issuer))
            {
                Debug.Log("[Backrooms: Unlisted] Vivox CI env vars not set (expected during offline Phases 0-3).");
                return false;
            }

            Directory.CreateDirectory("Assets/Resources");
            var cfg = new VivoxRuntimeConfig
            {
                Server = server.Trim(),
                Domain = domain.Trim(),
                Issuer = issuer.Trim()
            };
            File.WriteAllText(VivoxTempResourcePath, JsonUtility.ToJson(cfg, true));
            Debug.Log("[Backrooms: Unlisted] Injected temporary CI VivoxRuntimeConfig.json for build.");
            return true;
        }

        private static string GetArg(string flag, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }
            return fallback;
        }
    }
}
