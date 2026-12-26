using UnityEngine;
using Backrooms.Core.Config;
using Backrooms.Core.Content;
using Backrooms.Core.Contracts;
using Backrooms.Core.Systems;
using Backrooms.Runtime.Assets;
using Backrooms.Runtime.Input;

namespace Backrooms.Runtime.Boot
{
    /// <summary>
    /// Backrooms: Unlisted — Phase 0 Proof-of-Life Bootstrap.
    /// Zero AI-Slop: loads real CEO-supplied PBR materials & recorded audio if present in Assets/Resources/.
    /// Otherwise renders an honest neutral metric dev-greybox room and silent ambience until real assets arrive.
    /// </summary>
    public sealed class BackroomsBoot : MonoBehaviour
    {
        public Material baseMaterial;
        public Material emissiveMaterial;

        private IContentCatalog _catalog;
        private IGameSessionBridge _session;
        private RealAssetLoader _assetLoader;
        private MobileTouchInputProvider _input;

        private CharacterController _controller;
        private Transform _cameraPivot;
        private Transform _flashlightPivot;
        private Light _flashlight;

        private float _yaw;
        private float _pitch;
        private float _verticalVelocity;
        private float _bobTimer;
        private bool _flashlightOn = true;

        private GUIStyle _recStyle;
        private GUIStyle _devBannerStyle;
        private GUIStyle _diagStyle;
        private float _smoothedFps = 60f;
        private const float MoveSpeed = 3.4f;

        private void Start()
        {
            QualitySettings.vSyncCount = 0;
            QualitySettings.pixelLightCount = 5;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            _catalog = new BaseCampaignCatalog();
            _assetLoader = new RealAssetLoader(baseMaterial);
            _session = new OfflineSessionBridge();
            _session.StartOfflineSession(new RunConfig
            {
                ChapterId = "phase0_greybox_test",
                Mode = GameModeType.Sandbox,
                Biome = SectorBiome.OfficeLevelZero,
                Seed = 199104,
                EntitiesEnabled = false
            });

            _input = new MobileTouchInputProvider();
            _input.SetFlashlightLabelState(_flashlightOn);

            SetupAtmosphere();
            BuildPhaseZeroTestSpace();
            BuildPlayer();
            SetupRealAmbienceAudio();
        }

        private void SetupAtmosphere()
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.08f, 0.08f, 0.08f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.04f, 0.04f, 0.04f);
            RenderSettings.fogDensity = 0.038f;
        }

        private void BuildPhaseZeroTestSpace()
        {
            Material wallMat = _assetLoader.LoadPbrMaterialOrGreybox(
                AssetSlotCatalog.L0WallpaperBase, new Color(0.55f, 0.55f, 0.55f), 0.10f);
            Material floorMat = _assetLoader.LoadPbrMaterialOrGreybox(
                AssetSlotCatalog.L0CarpetBase, new Color(0.36f, 0.36f, 0.36f), 0.05f);
            Material ceilMat = _assetLoader.LoadPbrMaterialOrGreybox(
                AssetSlotCatalog.L0CeilingBase, new Color(0.65f, 0.65f, 0.65f), 0.12f);

            const float w = 16f;
            const float h = 3.2f;
            const float d = 16f;

            // Thick 1.0m floor slab (top surface at y = 0.0) prevents tunneling on slow startup frames
            CreateBox("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(w, 1.0f, d), floorMat, 6f, 6f);
            CreateBox("Ceiling", new Vector3(0f, h + 0.25f, 0f), new Vector3(w, 0.5f, d), ceilMat, 6f, 6f);
            CreateBox("Wall_North", new Vector3(0f, h * 0.5f, d * 0.5f), new Vector3(w, h, 0.4f), wallMat, 6f, 1.2f);
            CreateBox("Wall_South", new Vector3(0f, h * 0.5f, -d * 0.5f), new Vector3(w, h, 0.4f), wallMat, 6f, 1.2f);
            CreateBox("Wall_East", new Vector3(w * 0.5f, h * 0.5f, 0f), new Vector3(0.4f, h, d), wallMat, 6f, 1.2f);
            CreateBox("Wall_West", new Vector3(-w * 0.5f, h * 0.5f, 0f), new Vector3(0.4f, h, d), wallMat, 6f, 1.2f);

            // Simple architectural shadow-testing dividers (replaced in Phase 1 by CEO handcrafted kit)
            CreateBox("Partition_A", new Vector3(-3.2f, h * 0.5f, -1.0f), new Vector3(0.35f, h, 7.5f), wallMat, 3f, 1.2f);
            CreateBox("Partition_B", new Vector3(2.8f, h * 0.5f, 2.2f), new Vector3(6.8f, h, 0.35f), wallMat, 3f, 1.2f);
            CreateBox("Pillar_Center", new Vector3(3.2f, h * 0.5f, -3.5f), new Vector3(1.1f, h, 1.1f), wallMat, 0.6f, 1.2f);

            Vector3[] fixturePositions =
            {
                new Vector3(-5.0f, h - 0.04f, -4.5f),
                new Vector3(4.5f, h - 0.04f, -4.5f),
                new Vector3(-5.0f, h - 0.04f, 4.5f),
                new Vector3(4.5f, h - 0.04f, 4.5f)
            };

            Material fixtureMat = emissiveMaterial != null
                ? new Material(emissiveMaterial)
                : new Material(Shader.Find("Standard"));
            fixtureMat.EnableKeyword("_EMISSION");
            fixtureMat.SetColor("_EmissionColor", new Color(0.95f, 0.94f, 0.86f) * 1.3f);

            for (int i = 0; i < fixturePositions.Length; i++)
            {
                Vector3 pos = fixturePositions[i];
                GameObject panel = CreateBox($"CeilingLightPanel_{i}", pos, new Vector3(1.4f, 0.06f, 0.55f), fixtureMat, 1f, 1f);
                Destroy(panel.GetComponent<Collider>());

                var lightObj = new GameObject($"FillLight_{i}");
                lightObj.transform.position = pos + Vector3.down * 0.25f;
                Light pt = lightObj.AddComponent<Light>();
                pt.type = LightType.Point;
                pt.color = new Color(0.98f, 0.96f, 0.88f);
                pt.range = 10.5f;
                pt.intensity = 0.65f;
                pt.shadows = LightShadows.None;
            }
            // Flush scaled BoxColliders into the physics world immediately (Unity 6 autoSyncTransforms defaults to false)
            Physics.SyncTransforms();
        }

        private void BuildPlayer()
        {
            var player = new GameObject("Player");
            player.transform.position = new Vector3(0f, 1.05f, -6.0f);

            _controller = player.AddComponent<CharacterController>();
            _controller.height = 1.72f;
            _controller.radius = 0.32f;
            _controller.center = Vector3.zero;
            _controller.skinWidth = 0.08f;
            _controller.stepOffset = 0.3f;
            _controller.slopeLimit = 45f;
            _controller.minMoveDistance = 0f;
            Physics.SyncTransforms();

            var pivotObj = new GameObject("CameraPivot");
            pivotObj.transform.SetParent(player.transform, false);
            pivotObj.transform.localPosition = new Vector3(0f, 0.66f, 0f);
            _cameraPivot = pivotObj.transform;

            var camObj = new GameObject("MainCamera");
            camObj.tag = "MainCamera";
            camObj.transform.SetParent(_cameraPivot, false);
            Camera cam = camObj.AddComponent<Camera>();
            cam.fieldOfView = 68f;
            cam.nearClipPlane = 0.08f;
            cam.farClipPlane = 60f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = RenderSettings.fogColor;
            camObj.AddComponent<AudioListener>();

            var flashObj = new GameObject("Flashlight");
            flashObj.transform.SetParent(player.transform, false);
            flashObj.transform.position = _cameraPivot.position + new Vector3(0.14f, -0.10f, 0.12f);
            _flashlightPivot = flashObj.transform;

            _flashlight = flashObj.AddComponent<Light>();
            _flashlight.type = LightType.Spot;
            _flashlight.color = new Color(1.0f, 0.96f, 0.88f);
            _flashlight.range = 24f;
            _flashlight.spotAngle = 56f;
            _flashlight.intensity = 3.0f;
            _flashlight.renderMode = LightRenderMode.ForcePixel;
            _flashlight.shadows = LightShadows.Soft;
            _flashlight.shadowResolution = UnityEngine.Rendering.LightShadowResolution.Medium;
            _flashlight.shadowBias = 0.03f;
        }

        private void SetupRealAmbienceAudio()
        {
            // Never fake audio with synthetic buzz: plays ONLY when CEO drops real recorded audio
            AudioClip clip = _assetLoader.LoadRealAudioOrNull(AssetSlotCatalog.L0FluorescentHumAudio);
            if (clip == null) return;

            AudioSource audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.clip = clip;
            audioSource.loop = true;
            audioSource.volume = 0.55f;
            audioSource.spatialBlend = 0f;
            audioSource.Play();
        }

        private void Update()
        {
            // Clamp startup/hitch deltaTime so CharacterController cannot tunnel past the floor slab
            float rawDt = Time.deltaTime;
            float dt = Mathf.Min(rawDt, 0.05f);
            if (rawDt > 0.0001f)
            {
                _smoothedFps = Mathf.Lerp(_smoothedFps, 1f / rawDt, 0.08f);
            }
            PlayerInputFrame frame = _input.SampleFrame(dt);

            if (frame.FlashlightToggled)
            {
                _flashlightOn = !_flashlightOn;
                _input.SetFlashlightLabelState(_flashlightOn);
            }

            _yaw += frame.LookDelta.x;
            _pitch = Mathf.Clamp(_pitch - frame.LookDelta.y, -75f, 75f);

            _controller.transform.rotation = Quaternion.Euler(0f, _yaw, 0f);
            _cameraPivot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);

            Vector3 moveDir = _controller.transform.right * frame.MoveAxes.x + _controller.transform.forward * frame.MoveAxes.y;
            if (moveDir.sqrMagnitude > 1f) moveDir.Normalize();

            if (_controller.isGrounded && _verticalVelocity < 0f)
            {
                _verticalVelocity = -2f;
            }
            _verticalVelocity -= 12f * dt;

            Vector3 velocity = moveDir * MoveSpeed;
            velocity.y = _verticalVelocity;
            _controller.Move(velocity * dt);

            float speedRatio = moveDir.magnitude;
            if (speedRatio > 0.05f && _controller.isGrounded)
            {
                _bobTimer += dt * (7.5f * speedRatio);
                float bobY = Mathf.Sin(_bobTimer) * 0.032f;
                float bobX = Mathf.Cos(_bobTimer * 0.5f) * 0.018f;
                _cameraPivot.localPosition = new Vector3(bobX, 0.66f + bobY, 0f);
            }
            else
            {
                _cameraPivot.localPosition = Vector3.Lerp(
                    _cameraPivot.localPosition,
                    new Vector3(0f, 0.66f, 0f),
                    dt * 8f);
            }

            Vector3 targetFlashPos = _cameraPivot.TransformPoint(new Vector3(0.14f, -0.10f, 0.12f));
            _flashlightPivot.position = Vector3.Lerp(_flashlightPivot.position, targetFlashPos, dt * 16f);
            _flashlightPivot.rotation = Quaternion.Slerp(_flashlightPivot.rotation, _cameraPivot.rotation, dt * 11f);
            _flashlight.enabled = _flashlightOn;
        }

        private void OnGUI()
        {
            float uiScale = Mathf.Clamp(Screen.height / 720f, 1.0f, 2.5f);
            Rect safe = Screen.safeArea;
            float leftX = safe.xMin + 24f * uiScale;
            float topY = (Screen.height - safe.yMax) + 18f * uiScale;

            if (_recStyle == null)
            {
                _recStyle = new GUIStyle(GUI.skin.label)
                {
                    fontStyle = FontStyle.Bold
                };
                _recStyle.normal.textColor = new Color(0.95f, 0.95f, 0.92f, 0.88f);

                _devBannerStyle = new GUIStyle(GUI.skin.label);
                _devBannerStyle.normal.textColor = new Color(0.95f, 0.82f, 0.35f, 0.88f);

                _diagStyle = new GUIStyle(GUI.skin.label);
                _diagStyle.normal.textColor = new Color(0.75f, 0.92f, 0.80f, 0.82f);
            }

            _recStyle.fontSize = Mathf.RoundToInt(22f * uiScale);
            _devBannerStyle.fontSize = Mathf.RoundToInt(15f * uiScale);
            _diagStyle.fontSize = Mathf.RoundToInt(14f * uiScale);

            int secs = Mathf.FloorToInt(Time.time);
            int hh = secs / 3600;
            int mm = (secs % 3600) / 60;
            int ss = secs % 60;
            string dot = (secs % 2 == 0) ? "● " : "  ";
            GUI.Label(new Rect(leftX, topY, 520f * uiScale, 36f * uiScale), $"{dot}REC  {hh:00}:{mm:00}:{ss:00}  | UNLISTED [P0]", _recStyle);

            float nextY = topY + 34f * uiScale;
            if (_assetLoader != null && _assetLoader.IsUsingAnyDevGreybox)
            {
                GUI.Label(
                    new Rect(leftX, nextY, 760f * uiScale, 28f * uiScale),
                    $"[DEV GREYBOX] Waiting for {_assetLoader.MissingRealAssets.Count} real CEO assets (see ASSET_MANIFEST.json)",
                    _devBannerStyle);
                nextY += 26f * uiScale;
            }

            if (_controller != null)
            {
                Vector3 p = _controller.transform.position;
                GUI.Label(
                    new Rect(leftX, nextY, 620f * uiScale, 26f * uiScale),
                    $"POS ({p.x:F1}, {p.y:F2}, {p.z:F1})  |  GROUNDED: {(_controller.isGrounded ? "YES" : "NO")}  |  FPS: {Mathf.RoundToInt(_smoothedFps)}",
                    _diagStyle);
            }

            _input?.RenderOverlayGui();
        }

        private GameObject CreateBox(string name, Vector3 pos, Vector3 scale, Material mat, float tileX, float tileY)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.position = pos;
            box.transform.localScale = scale;

            var instMat = new Material(mat);
            instMat.mainTextureScale = new Vector2(tileX, tileY);
            box.GetComponent<MeshRenderer>().sharedMaterial = instMat;
            if (box.GetComponent<BoxCollider>() == null)
            {
                box.AddComponent<BoxCollider>();
            }
            return box;
        }
    }
}
