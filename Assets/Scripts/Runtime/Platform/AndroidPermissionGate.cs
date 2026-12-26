using System;
using System.Collections;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace Backrooms.Runtime.Platform
{
    public struct VoicePermissionResult
    {
        public bool MicrophoneGranted;
        public bool BluetoothConnectGranted;
        public bool ListenOnlyFallback => !MicrophoneGranted;
    }

    public sealed class AndroidPermissionGate : MonoBehaviour
    {
        private const string BluetoothConnectPermission = "android.permission.BLUETOOTH_CONNECT";
        private const float PermissionWaitTimeoutSec = 15f;

        public Coroutine RequestVoicePermissions(Action<VoicePermissionResult> onCompleted)
        {
            return StartCoroutine(RequestRoutine(onCompleted));
        }

        private IEnumerator RequestRoutine(Action<VoicePermissionResult> onCompleted)
        {
            var result = new VoicePermissionResult
            {
                MicrophoneGranted = true,
                BluetoothConnectGranted = true
            };

#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Microphone))
            {
                Permission.RequestUserPermission(Permission.Microphone);
                float elapsed = 0f;
                while (!Permission.HasUserAuthorizedPermission(Permission.Microphone) && elapsed < PermissionWaitTimeoutSec)
                {
                    elapsed += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            result.MicrophoneGranted = Permission.HasUserAuthorizedPermission(Permission.Microphone);

            int apiLevel = GetAndroidApiLevel();
            if (apiLevel >= 31 && !Permission.HasUserAuthorizedPermission(BluetoothConnectPermission))
            {
                Permission.RequestUserPermission(BluetoothConnectPermission);
                float elapsed = 0f;
                while (!Permission.HasUserAuthorizedPermission(BluetoothConnectPermission) && elapsed < 6f)
                {
                    elapsed += Time.unscaledDeltaTime;
                    yield return null;
                }
                result.BluetoothConnectGranted = Permission.HasUserAuthorizedPermission(BluetoothConnectPermission);
            }
#else
            yield return null;
#endif
            onCompleted?.Invoke(result);
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static int GetAndroidApiLevel()
        {
            try
            {
                using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                {
                    return version.GetStatic<int>("SDK_INT");
                }
            }
            catch
            {
                return 0;
            }
        }
#endif
    }
}
