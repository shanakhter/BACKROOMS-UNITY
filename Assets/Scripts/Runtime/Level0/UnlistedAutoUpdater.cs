using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Zero-secret, zero-UGUI, offline-safe Android In-App Auto-Updater for sideloaded alpha builds:
    /// - Fetches version.json from a public GitHub Release (ZERO tokens inside APK!).
    /// - Streams APK straight to disk via DownloadHandlerFile (.part atomic temp -> ~0 MB RAM spike).
    /// - Verifies HTTPS-only URL, minimum APK size, ZIP/APK magic bytes (PK\x03\x04), exact byte length,
    ///   and optional background-thread SHA-256 checksum before launching Android's native Package Installer.
    /// - Handles Android 8-16 canRequestPackageInstalls() seamlessly with auto-resume on app refocus.
    /// - Automatically deletes stale update APKs on startup so phone storage stays clean.
    /// - Renders a clean 1998 Sony Hi8 update banner strictly on the Main Menu (never covers gameplay/lobby).
    /// </summary>
    public sealed class UnlistedAutoUpdater : MonoBehaviour
    {
        public const string DefaultManifestUrl =
            "https://github.com/shanakhter/BACKROOMS-UNITY/releases/latest/download/version.json";
        private const string ApkProviderAuthority = "com.backrooms.unlisted.apkprovider";
        private const string ApkFileName = "BackroomsUnlisted_Update.apk";
        private const string PartFileName = "BackroomsUnlisted_Update.apk.part";
        private const long MinValidApkBytes = 10L * 1024L * 1024L;

        [Serializable]
        private sealed class UpdateManifest
        {
            public int versionCode;
            public string versionName;
            public string apkUrl;
            public string sha256;
            public long sizeBytes;
            public string notes;
        }

        public enum UpdaterState
        {
            Idle = 0,
            Checking = 1,
            UpdateAvailable = 2,
            Downloading = 3,
            Verifying = 4,
            NeedsInstallPermission = 5,
            ReadyToInstall = 6,
            Error = 7,
            Dismissed = 8
        }

        private static readonly Color ColPhosphor = new Color(0.902f, 0.890f, 0.839f, 1f);
        private static readonly Color ColDimWhite = new Color(0.596f, 0.584f, 0.541f, 1f);
        private static readonly Color ColAmber = new Color(0.780f, 0.573f, 0.180f, 1f);
        private static readonly Color ColOffBlack = new Color(0.043f, 0.043f, 0.035f, 1f);

        public UpdaterState State { get; private set; } = UpdaterState.Idle;
        public string InstalledVersionName { get; private set; } = "0.5.0";
        public int InstalledVersionCode { get; private set; }
        public string StatusHint { get; private set; } = string.Empty;

        private string _updatesDir;
        private string _apkPath;
        private string _partPath;

        private UpdateManifest _pending;
        private UnityWebRequest _activeCheckReq;
        private UnityWebRequest _activeDlReq;
        private float _downloadProgress;
        private long _downloadedBytes;
        private string _statusLine = string.Empty;
        private string _errorMsg = string.Empty;
        private bool _waitingForPermReturn;
        private bool _autoCheckDone;
        private float _bootDelayTimer = 1.6f;

        private bool _stylesReady;
        private Texture2D _texWhite;
        private GUIStyle _titleStyle;
        private GUIStyle _subStyle;
        private GUIStyle _btnStyle;
        private GUIStyle _btnActiveStyle;

        private void Awake()
        {
            _updatesDir = Path.Combine(Application.persistentDataPath, "updates");
            _apkPath = Path.Combine(_updatesDir, ApkFileName);
            _partPath = Path.Combine(_updatesDir, PartFileName);

            ReadInstalledVersion();
            CleanupOldUpdateFiles();
        }

        private void OnDestroy()
        {
            CancelActiveRequests();
        }

        private void Update()
        {
            if (!_autoCheckDone)
            {
                _bootDelayTimer -= Time.unscaledDeltaTime;
                if (_bootDelayTimer <= 0f)
                {
                    _autoCheckDone = true;
                    CheckForUpdates(silent: true);
                }
            }

            if (State == UpdaterState.Downloading && _activeDlReq != null)
            {
                _downloadProgress = Mathf.Clamp01(_activeDlReq.downloadProgress);
                _downloadedBytes = (long)_activeDlReq.downloadedBytes;
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus || !_waitingForPermReturn) return;
            _waitingForPermReturn = false;

            if (State == UpdaterState.NeedsInstallPermission && File.Exists(_apkPath))
            {
                if (CanRequestPackageInstalls())
                {
                    State = UpdaterState.ReadyToInstall;
                    _statusLine = "PERMISSION OK — LAUNCHING INSTALLER";
                    LaunchAndroidInstaller();
                }
                else
                {
                    State = UpdaterState.ReadyToInstall;
                    _statusLine = "ALLOW INSTALLS IN SETTINGS, THEN TAP INSTALL";
                }
            }
        }

        public void CheckForUpdates(bool silent = false)
        {
            if (State == UpdaterState.Checking || State == UpdaterState.Downloading || State == UpdaterState.Verifying)
                return;

            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                StatusHint = "OFFLINE";
                if (!silent)
                {
                    _errorMsg = "OFFLINE — NO SIGNAL";
                    State = UpdaterState.Error;
                }
                return;
            }

            CancelActiveRequests();
            State = UpdaterState.Checking;
            StatusHint = "CHECKING...";
            _errorMsg = string.Empty;

            string url = DefaultManifestUrl + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            UnityWebRequest req = UnityWebRequest.Get(url);
            req.timeout = 10;
            _activeCheckReq = req;
            var op = req.SendWebRequest();
            op.completed += _ => HandleManifestResponse(req, silent);
        }

        private void HandleManifestResponse(UnityWebRequest req, bool silent)
        {
            if (_activeCheckReq != req) return;
            _activeCheckReq = null;

            try
            {
                if (req.result != UnityWebRequest.Result.Success)
                {
                    StatusHint = "CHECK FAILED";
                    if (!silent)
                    {
                        _errorMsg = "UPDATE CHECK FAILED";
                        State = UpdaterState.Error;
                    }
                    else
                    {
                        State = UpdaterState.Idle;
                    }
                    return;
                }

                string json = req.downloadHandler != null ? req.downloadHandler.text : string.Empty;
                if (string.IsNullOrWhiteSpace(json) || json.Length > 16384)
                {
                    State = silent ? UpdaterState.Idle : UpdaterState.Error;
                    if (!silent) _errorMsg = "INVALID MANIFEST";
                    return;
                }

                UpdateManifest manifest = JsonUtility.FromJson<UpdateManifest>(json);
                if (manifest == null ||
                    manifest.versionCode <= 0 ||
                    string.IsNullOrEmpty(manifest.apkUrl) ||
                    !manifest.apkUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    State = silent ? UpdaterState.Idle : UpdaterState.Error;
                    if (!silent) _errorMsg = "BAD UPDATE URL";
                    return;
                }

                if (manifest.versionCode > InstalledVersionCode)
                {
                    _pending = manifest;
                    State = UpdaterState.UpdateAvailable;
                    string vn = string.IsNullOrEmpty(manifest.versionName) ? ("#" + manifest.versionCode) : manifest.versionName;
                    _statusLine = $"UPDATE  v{vn}  AVAILABLE";
                    StatusHint = $"UPDATE v{vn} FOUND!";
                }
                else
                {
                    State = UpdaterState.Idle;
                    StatusHint = "UP TO DATE";
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Updater] Manifest parse skipped: {ex.Message}");
                State = silent ? UpdaterState.Idle : UpdaterState.Error;
                if (!silent) _errorMsg = "UPDATE PARSE ERROR";
            }
            finally
            {
                req.Dispose();
            }
        }

        public void StartDownload()
        {
            if (_pending == null || string.IsNullOrEmpty(_pending.apkUrl)) return;
            if (State == UpdaterState.Downloading || State == UpdaterState.Verifying) return;

            try
            {
                Directory.CreateDirectory(_updatesDir);
                SafeDelete(_partPath);
                SafeDelete(_apkPath);
            }
            catch (Exception ex)
            {
                _errorMsg = "STORAGE ERROR: " + ex.Message;
                State = UpdaterState.Error;
                return;
            }

            CancelActiveRequests();
            _downloadProgress = 0f;
            _downloadedBytes = 0;
            _errorMsg = string.Empty;
            State = UpdaterState.Downloading;

            UnityWebRequest req = new UnityWebRequest(_pending.apkUrl, UnityWebRequest.kHttpVerbGET);
            var dh = new DownloadHandlerFile(_partPath)
            {
                removeFileOnAbort = true
            };
            req.downloadHandler = dh;
            req.timeout = 240;
            req.redirectLimit = 8;
            _activeDlReq = req;
            var op = req.SendWebRequest();
            op.completed += _ => HandleDownloadCompleted(req);
        }

        public void CancelDownload()
        {
            CancelActiveRequests();
            SafeDelete(_partPath);
            State = _pending != null ? UpdaterState.UpdateAvailable : UpdaterState.Idle;
        }

        private async void HandleDownloadCompleted(UnityWebRequest req)
        {
            if (_activeDlReq != req) return;
            _activeDlReq = null;

            bool ok = req.result == UnityWebRequest.Result.Success;
            long errCode = req.responseCode;
            string reqErr = req.error;
            req.Dispose();

            if (!ok)
            {
                SafeDelete(_partPath);
                _errorMsg = errCode > 0 ? $"DL FAILED (HTTP {errCode})" : ("DL FAILED: " + (reqErr ?? "NET"));
                State = UpdaterState.Error;
                return;
            }

            State = UpdaterState.Verifying;
            _statusLine = "VERIFYING APK INTEGRITY...";

            string expectedSha = _pending != null ? (_pending.sha256 ?? string.Empty).Trim().ToLowerInvariant() : string.Empty;
            long expectedSize = _pending != null ? _pending.sizeBytes : 0L;
            string partPath = _partPath;
            string apkPath = _apkPath;

            string verifyErr = await Task.Run(() => VerifyAndPromoteApk(partPath, apkPath, expectedSize, expectedSha));
            if (this == null || !gameObject) return;
            if (!string.IsNullOrEmpty(verifyErr))
            {
                SafeDelete(_partPath);
                SafeDelete(_apkPath);
                _errorMsg = verifyErr;
                State = UpdaterState.Error;
                return;
            }

            State = UpdaterState.ReadyToInstall;
            _statusLine = "VERIFIED — OPENING INSTALLER";
            TryInstallDownloadedApk();
        }

        private static string VerifyAndPromoteApk(string partPath, string apkPath, long expectedSize, string expectedSha)
        {
            if (!File.Exists(partPath)) return "DOWNLOAD FILE MISSING";

            FileInfo fi = new FileInfo(partPath);
            if (fi.Length < MinValidApkBytes) return "INVALID APK SIZE";
            if (expectedSize > 0 && fi.Length != expectedSize) return "SIZE MISMATCH — RETRY";

            // Verify ZIP/APK header magic bytes (PK\x03\x04)
            byte[] magic = new byte[4];
            using (FileStream fs = File.OpenRead(partPath))
            {
                if (fs.Read(magic, 0, 4) != 4 || magic[0] != 0x50 || magic[1] != 0x4B || magic[2] != 0x03 || magic[3] != 0x04)
                    return "CORRUPT APK HEADER";
            }

            // Optional strict SHA-256 verification (64 hex chars)
            if (expectedSha.Length == 64)
            {
                using (SHA256 sha = SHA256.Create())
                using (FileStream fs = File.OpenRead(partPath))
                {
                    byte[] hash = sha.ComputeHash(fs);
                    string hex = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
                    if (!string.Equals(hex, expectedSha, StringComparison.Ordinal))
                        return "CHECKSUM MISMATCH — RETRY";
                }
            }

            if (File.Exists(apkPath)) File.Delete(apkPath);
            File.Move(partPath, apkPath);
            return string.Empty;
        }

        public void TryInstallDownloadedApk()
        {
            if (!File.Exists(_apkPath))
            {
                StartDownload();
                return;
            }

#if UNITY_ANDROID && !UNITY_EDITOR
            if (!CanRequestPackageInstalls())
            {
                State = UpdaterState.NeedsInstallPermission;
                _statusLine = "ALLOW INSTALLS ONCE, THEN RETURN";
                _waitingForPermReturn = true;
                OpenUnknownSourcesSettings();
                return;
            }
            LaunchAndroidInstaller();
#else
            _statusLine = "READY (ANDROID DEVICE ONLY)";
            State = UpdaterState.ReadyToInstall;
#endif
        }

        private bool CanRequestPackageInstalls()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (AndroidJavaClass version = new AndroidJavaClass("android.os.Build$VERSION"))
                {
                    int sdk = version.GetStatic<int>("SDK_INT");
                    if (sdk < 26) return true;
                }
                using (AndroidJavaClass up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject act = up.GetStatic<AndroidJavaObject>("currentActivity"))
                using (AndroidJavaObject pm = act.Call<AndroidJavaObject>("getPackageManager"))
                {
                    return pm.Call<bool>("canRequestPackageInstalls");
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Updater] canRequestPackageInstalls check failed: {ex.Message}");
                return true;
            }
#else
            return true;
#endif
        }

        private void OpenUnknownSourcesSettings()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (AndroidJavaClass up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject act = up.GetStatic<AndroidJavaObject>("currentActivity"))
                using (AndroidJavaClass uriClass = new AndroidJavaClass("android.net.Uri"))
                using (AndroidJavaObject pkgUri = uriClass.CallStatic<AndroidJavaObject>("parse", "package:" + Application.identifier))
                using (AndroidJavaObject intent = new AndroidJavaObject("android.content.Intent",
                    "android.settings.MANAGE_UNKNOWN_APP_SOURCES", pkgUri))
                {
                    intent.Call<AndroidJavaObject>("addFlags", 0x10000000); // FLAG_ACTIVITY_NEW_TASK
                    act.Call("startActivity", intent);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Updater] Failed to open install settings: {ex.Message}");
                _errorMsg = "ENABLE INSTALL UNKNOWN APPS";
                State = UpdaterState.Error;
            }
#endif
        }

        private void LaunchAndroidInstaller()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (AndroidJavaClass up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject act = up.GetStatic<AndroidJavaObject>("currentActivity"))
                using (AndroidJavaClass uriClass = new AndroidJavaClass("android.net.Uri"))
                using (AndroidJavaObject apkUri = uriClass.CallStatic<AndroidJavaObject>("parse", $"content://{ApkProviderAuthority}/update.apk"))
                using (AndroidJavaObject intent = new AndroidJavaObject("android.content.Intent", "android.intent.action.VIEW"))
                {
                    intent.Call<AndroidJavaObject>("setDataAndType", apkUri, "application/vnd.android.package-archive");
                    // FLAG_GRANT_READ_URI_PERMISSION (0x1) | FLAG_ACTIVITY_NEW_TASK (0x10000000)
                    intent.Call<AndroidJavaObject>("addFlags", 0x10000001);
                    act.Call("startActivity", intent);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Updater] Installer launch failed: {ex.Message}");
                _errorMsg = "INSTALLER ERROR — RETRY";
                State = UpdaterState.Error;
            }
#endif
        }

        private void ReadInstalledVersion()
        {
            InstalledVersionName = Application.version;
            InstalledVersionCode = 0;

#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (AndroidJavaClass up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject act = up.GetStatic<AndroidJavaObject>("currentActivity"))
                using (AndroidJavaObject pm = act.Call<AndroidJavaObject>("getPackageManager"))
                using (AndroidJavaObject pi = pm.Call<AndroidJavaObject>("getPackageInfo", Application.identifier, 0))
                using (AndroidJavaClass version = new AndroidJavaClass("android.os.Build$VERSION"))
                {
                    int sdk = version.GetStatic<int>("SDK_INT");
                    if (sdk >= 28)
                        InstalledVersionCode = (int)pi.Call<long>("getLongVersionCode");
                    else
                        InstalledVersionCode = pi.Get<int>("versionCode");

                    string vn = pi.Get<string>("versionName");
                    if (!string.IsNullOrEmpty(vn)) InstalledVersionName = vn;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Updater] ReadInstalledVersion fallback: {ex.Message}");
            }
#endif
        }

        private void CleanupOldUpdateFiles()
        {
            SafeDelete(_partPath);
            // Delete previous installer APK once updated or on fresh boot to keep phone storage tidy
            SafeDelete(_apkPath);
        }

        private void CancelActiveRequests()
        {
            if (_activeCheckReq != null)
            {
                UnityWebRequest r = _activeCheckReq;
                _activeCheckReq = null;
                try { r.Abort(); } catch { }
                try { r.Dispose(); } catch { }
            }
            if (_activeDlReq != null)
            {
                UnityWebRequest r = _activeDlReq;
                _activeDlReq = null;
                try { r.Abort(); } catch { }
                try { r.Dispose(); } catch { }
            }
        }

        private static void SafeDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    File.Delete(path);
            }
            catch { }
        }

        public void RenderMainMenuBanner()
        {
            if (State == UpdaterState.Idle || State == UpdaterState.Checking || State == UpdaterState.Dismissed)
                return;

            EnsureStyles();
            float w = Mathf.Max(1f, Screen.width);
            float h = Mathf.Max(1f, Screen.height);
            float sc = Mathf.Clamp(h / 720f, 1.0f, 2.2f);
            float dpi = Screen.dpi > 10f ? Screen.dpi / 160f : sc;
            float bh = Mathf.Max(46f * dpi, 48f * sc);
            float safeR = Mathf.Min(Screen.safeArea.xMax - 12f, w * 0.95f);
            float safeB = Mathf.Min((h - Screen.safeArea.yMin) - 12f, h * 0.95f);

            // Exact match to approved Main Menu bottom-right rounded amber-rimmed update card!
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            float bw = Mathf.Min(356f * sc, w * 0.36f);
            float cardH = 114f * sc;
            float bx = safeR - bw;
            float by = safeB - cardH;
            float btnH = Mathf.Max(40f * sc, 38f * dpi);

            ScaleFonts(sc);
            skin.ApplyScale(sc);
            GUI.Box(new Rect(bx, by, bw, cardH), GUIContent.none, skin.BoxGlassAmber);

            float pad = 16f * sc;
            if (State == UpdaterState.UpdateAvailable)
            {
                DrawShadowed(new Rect(bx + pad, by + 12f * sc, bw - pad * 2f, 28f * sc), _statusLine, _titleStyle, UnlistedUiSkin.ColAmberBright);
                float btnW = (bw - pad * 3f) * 0.5f;
                if (skin.ButtonGlowingAmber(new Rect(bx + pad, by + cardH - btnH - 14f * sc, btnW, btnH), "INSTALL", _subStyle))
                    StartDownload();
                if (GUI.Button(new Rect(bx + pad * 2f + btnW, by + cardH - btnH - 14f * sc, btnW, btnH), "LATER", skin.BtnDarkStyle))
                    State = UpdaterState.Dismissed;
            }
            else if (State == UpdaterState.Downloading)
            {
                int pct = Mathf.RoundToInt(_downloadProgress * 100f);
                float dlMb = _downloadedBytes / 1048576f;
                float totMb = (_pending != null && _pending.sizeBytes > 0) ? (_pending.sizeBytes / 1048576f) : 0f;
                string txt = totMb > 0.1f ? $"DOWNLOADING {pct}% ({dlMb:F1}/{totMb:F1} MB)" : $"DOWNLOADING {pct}% ({dlMb:F1} MB)";
                DrawShadowed(new Rect(bx + pad, by + 12f * sc, bw - pad * 2f, 24f * sc), txt, _subStyle, ColPhosphor);

                Rect bar = new Rect(bx + pad, by + 42f * sc, bw - pad * 2f, 8f * sc);
                Color prev = GUI.color;
                GUI.color = ColDimWhite;
                GUI.DrawTexture(bar, skin.White);
                GUI.color = UnlistedUiSkin.ColAmberBright;
                GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * _downloadProgress, bar.height), skin.White);
                GUI.color = prev;

                if (GUI.Button(new Rect(bx + pad, by + cardH - btnH - 12f * sc, 130f * sc, btnH), "CANCEL", skin.BtnDarkStyle))
                    CancelDownload();
            }
            else if (State == UpdaterState.Verifying)
            {
                DrawShadowed(new Rect(bx + pad, by + 38f * sc, bw - pad * 2f, 32f * sc), _statusLine, _titleStyle, UnlistedUiSkin.ColAmberBright);
            }
            else if (State == UpdaterState.NeedsInstallPermission || State == UpdaterState.ReadyToInstall)
            {
                DrawShadowed(new Rect(bx + pad, by + 12f * sc, bw - pad * 2f, 26f * sc), _statusLine, _subStyle, UnlistedUiSkin.ColAmberBright);
                float btnW = (bw - pad * 3f) * 0.5f;
                if (skin.ButtonGlowingAmber(new Rect(bx + pad, by + cardH - btnH - 14f * sc, btnW, btnH), "INSTALL NOW", _subStyle))
                    TryInstallDownloadedApk();
                if (GUI.Button(new Rect(bx + pad * 2f + btnW, by + cardH - btnH - 14f * sc, btnW, btnH), "LATER", skin.BtnDarkStyle))
                    State = UpdaterState.Dismissed;
            }
            else if (State == UpdaterState.Error)
            {
                DrawShadowed(new Rect(bx + pad, by + 12f * sc, bw - pad * 2f, 26f * sc), _errorMsg, _subStyle, UnlistedUiSkin.ColAmberBright);
                float btnW = (bw - pad * 3f) * 0.5f;
                if (skin.ButtonGlowingAmber(new Rect(bx + pad, by + cardH - btnH - 14f * sc, btnW, btnH), "RETRY", _subStyle))
                {
                    if (_pending != null) StartDownload();
                    else CheckForUpdates(silent: false);
                }
                if (GUI.Button(new Rect(bx + pad * 2f + btnW, by + cardH - btnH - 14f * sc, btnW, btnH), "CLOSE", skin.BtnDarkStyle))
                    State = UpdaterState.Dismissed;
            }
        }

        private void DrawShadowed(Rect r, string text, GUIStyle style, Color fg)
        {
            Color prev = style.normal.textColor;
            style.normal.textColor = ColOffBlack;
            GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), text, style);
            style.normal.textColor = fg;
            GUI.Label(r, text, style);
            style.normal.textColor = prev;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;
            _texWhite = new Texture2D(1, 1);
            _texWhite.SetPixel(0, 0, Color.white);
            _texWhite.Apply();

            _titleStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _subStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleLeft };
            _btnStyle = new GUIStyle(GUI.skin.box) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _btnStyle.normal.background = MakeSolid(new Color(0.14f, 0.14f, 0.12f, 0.90f));
            _btnStyle.normal.textColor = ColPhosphor;
            _btnActiveStyle = new GUIStyle(_btnStyle);
            _btnActiveStyle.normal.background = MakeSolid(new Color(ColAmber.r, ColAmber.g, ColAmber.b, 0.60f));
            _btnActiveStyle.normal.textColor = ColPhosphor;
        }

        private void ScaleFonts(float sc)
        {
            _titleStyle.fontSize = Mathf.RoundToInt(16f * sc);
            _subStyle.fontSize = Mathf.RoundToInt(12f * sc);
            _btnStyle.fontSize = Mathf.RoundToInt(15f * sc);
            _btnActiveStyle.fontSize = Mathf.RoundToInt(15f * sc);
        }

        private static Texture2D MakeSolid(Color c)
        {
            Texture2D t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }
    }
}
