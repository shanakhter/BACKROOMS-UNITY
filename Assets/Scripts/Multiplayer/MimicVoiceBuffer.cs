using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using Backrooms.Runtime.Audio;

namespace Backrooms.Unlisted.Multiplayer
{
    /// <summary>
    /// 100% EPHEMERAL RAM-ONLY MIMIC VOICE BAIT BUFFER (Phase 5 / T-109):
    /// - ZERO disk writes, ZERO file persistence, ZERO cloud uploads.
    /// - Fixed 16 kHz mono 4.0s circular float[] ring buffer (64,000 floats = 256 KB RAM total).
    /// - RMS VAD every 0.1s (threshold 0.035f, slice clamped 2.0-4.0s with 60ms cosine fade).
    /// - Downsamples to 8 kHz 8-bit G.711 mu-law (16-32 KB), max 1 upload / 18s per client.
    /// - Host caches up to 6 recent clips strictly in RAM, plays cross-player lure with 25s cooldown
    ///   through UnlistedAudioOcclusion + Hi8 bandpass (350 Hz HPF / 2900 Hz LPF / +/-2% pitch drift).
    /// - Immediately wipes all float[] and byte[] arrays via Array.Clear on stop/disconnect/pause/quit.
    /// </summary>
    public sealed class MimicVoiceBuffer : MonoBehaviour
    {
        public const int CaptureSampleRate = 16000;
        public const int TransmitSampleRate = 8000;
        public const int RingBufferSeconds = 4;
        public const int RingBufferSamples = CaptureSampleRate * RingBufferSeconds; // 64,000 floats = 256,000 bytes
        public const int MaxRingBufferBytes = RingBufferSamples * sizeof(float);
        public const float VadRmsThreshold = 0.035f;
        public const float MinUtteranceSeconds = 1.8f;
        public const float MaxUtteranceSeconds = 3.6f;
        public const float UploadCooldownSeconds = 18.0f;
        public const float HostRepeatCooldownSeconds = 25.0f;
        public const string CustomMsgChannel = "Unlisted_MimicClip";

        private struct CachedClip
        {
            public ulong ownerClientId;
            public byte ownerSlot;
            public byte[] ulawData;
            public float lastPlayedTime;
        }

        public bool IsCapturing { get; private set; }
        public int CachedHostClipCount => _hostCache.Count;

        // Strictly RAM-only pre-allocated buffers (zero GC after init!)
        private readonly float[] _ring = new float[RingBufferSamples];
        private readonly float[] _workChunk = new float[CaptureSampleRate]; // max 1s pull buffer
        private readonly List<byte[]> _localCandidates = new List<byte[]>(3);
        private readonly List<CachedClip> _hostCache = new List<CachedClip>(6);
        private readonly Dictionary<ulong, float> _hostLastUploadByClient = new Dictionary<ulong, float>(6);

        private string _micDevice;
        private AudioClip _micClip;
        private AudioClip _playbackClip;
        private AudioSource _lureSource;
        private AudioLowPassFilter _lureLpf;
        private AudioHighPassFilter _lureHpf;

        private int _ringWritePos;
        private int _lastMicSamplePos;
        private float _vadTimer;
        private bool _inSpeech;
        private float _speechDuration;
        private float _silenceHangover;
        private float _uploadCooldown;
        private bool _msgRegistered;

        private void Awake()
        {
            GameObject lureGo = new GameObject("MimicLure3D");
            lureGo.transform.SetParent(transform, false);
            _lureSource = lureGo.AddComponent<AudioSource>();
            _lureSource.spatialBlend = 1f;
            _lureSource.rolloffMode = AudioRolloffMode.Linear;
            _lureSource.minDistance = 2.5f;
            _lureSource.maxDistance = 26f;
            _lureSource.playOnAwake = false;

            _lureHpf = lureGo.AddComponent<AudioHighPassFilter>();
            _lureHpf.cutoffFrequency = 350f;
            _lureLpf = lureGo.AddComponent<AudioLowPassFilter>();
            _lureLpf.cutoffFrequency = 2900f;

            UnlistedAudioOcclusion occ = lureGo.AddComponent<UnlistedAudioOcclusion>();
            occ.SetBaseVolume(0.72f);
        }

        public void BindListener(Transform listener)
        {
            UnlistedAudioOcclusion occ = _lureSource != null ? _lureSource.GetComponent<UnlistedAudioOcclusion>() : null;
            occ?.SetListener(listener);
        }

        public void RegisterMessaging()
        {
            if (_msgRegistered || NetworkManager.Singleton == null || NetworkManager.Singleton.CustomMessagingManager == null)
                return;
            NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(CustomMsgChannel, OnHostReceivedClipMessage);
            _msgRegistered = true;
        }

        public void UnregisterMessaging()
        {
            if (!_msgRegistered || NetworkManager.Singleton == null || NetworkManager.Singleton.CustomMessagingManager == null)
                return;
            try
            {
                NetworkManager.Singleton.CustomMessagingManager.UnregisterNamedMessageHandler(CustomMsgChannel);
            }
            catch { }
            _msgRegistered = false;
        }

        public void BeginCaptureIfPermitted(bool micGranted)
        {
            if (IsCapturing || !micGranted) return;
            if (Microphone.devices == null || Microphone.devices.Length == 0) return;

            RegisterMessaging();
            _micDevice = Microphone.devices[0];
            _micClip = Microphone.Start(_micDevice, true, RingBufferSeconds, CaptureSampleRate);
            _lastMicSamplePos = 0;
            _ringWritePos = 0;
            _inSpeech = false;
            _speechDuration = 0f;
            _silenceHangover = 0f;
            _uploadCooldown = 4f;
            IsCapturing = _micClip != null;
        }

        public void StopCaptureOnly()
        {
            if (!IsCapturing) return;
            try
            {
                if (!string.IsNullOrEmpty(_micDevice))
                    Microphone.End(_micDevice);
            }
            catch { }
            _micClip = null;
            IsCapturing = false;
        }

        public void WipeAllBuffers()
        {
            StopCaptureOnly();
            UnregisterMessaging();

            Array.Clear(_ring, 0, _ring.Length);
            Array.Clear(_workChunk, 0, _workChunk.Length);
            _hostLastUploadByClient.Clear();

            for (int i = 0; i < _localCandidates.Count; i++)
                if (_localCandidates[i] != null) Array.Clear(_localCandidates[i], 0, _localCandidates[i].Length);
            _localCandidates.Clear();

            for (int i = 0; i < _hostCache.Count; i++)
                if (_hostCache[i].ulawData != null) Array.Clear(_hostCache[i].ulawData, 0, _hostCache[i].ulawData.Length);
            _hostCache.Clear();

            if (_lureSource != null) _lureSource.Stop();
            if (_playbackClip != null)
            {
                Destroy(_playbackClip);
                _playbackClip = null;
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) WipeAllBuffers();
        }

        private void OnApplicationQuit()
        {
            WipeAllBuffers();
        }

        private void OnDestroy()
        {
            WipeAllBuffers();
        }

        private void Update()
        {
            if (!IsCapturing || _micClip == null) return;

            float dt = Time.deltaTime;
            if (_uploadCooldown > 0f) _uploadCooldown -= dt;

            _vadTimer += dt;
            if (_vadTimer < 0.10f) return;
            _vadTimer = 0f;

            PullNewMicSamplesAndRunVad();
        }

        private void PullNewMicSamplesAndRunVad()
        {
            int micPos = Microphone.GetPosition(_micDevice);
            if (micPos < 0 || micPos == _lastMicSamplePos) return;

            int avail = micPos - _lastMicSamplePos;
            if (avail < 0) avail += RingBufferSamples;
            int toRead = Mathf.Min(avail, _workChunk.Length);

            _micClip.GetData(_workChunk, _lastMicSamplePos);
            _lastMicSamplePos = (_lastMicSamplePos + toRead) % RingBufferSamples;

            double sqSum = 0.0;
            for (int i = 0; i < toRead; i++)
            {
                float s = _workChunk[i];
                _ring[_ringWritePos] = s;
                _ringWritePos = (_ringWritePos + 1) % RingBufferSamples;
                sqSum += s * s;
            }

            float rms = toRead > 0 ? Mathf.Sqrt((float)(sqSum / toRead)) : 0f;
            bool loud = rms >= VadRmsThreshold;

            if (loud)
            {
                _inSpeech = true;
                _speechDuration += 0.10f;
                _silenceHangover = 0.35f;
            }
            else if (_inSpeech)
            {
                _silenceHangover -= 0.10f;
                if (_silenceHangover <= 0f || _speechDuration >= MaxUtteranceSeconds)
                {
                    if (_speechDuration >= MinUtteranceSeconds && _uploadCooldown <= 0f)
                    {
                        byte[] encoded = SliceAndEncodeRecentUlaw(Mathf.Clamp(_speechDuration, 2.0f, 3.6f));
                        StoreLocalCandidateAndSend(encoded);
                        _uploadCooldown = UploadCooldownSeconds;
                    }
                    _inSpeech = false;
                    _speechDuration = 0f;
                }
            }
        }

        private byte[] SliceAndEncodeRecentUlaw(float seconds)
        {
            int capCount = Mathf.Clamp(Mathf.RoundToInt(seconds * CaptureSampleRate), CaptureSampleRate * 2, RingBufferSamples);
            int outCount = capCount / 2; // 16 kHz -> 8 kHz
            int startPos = (_ringWritePos - capCount + RingBufferSamples) % RingBufferSamples;
            int fadeSamples = Mathf.RoundToInt(0.06f * TransmitSampleRate); // 60 ms cosine fade

            byte[] ulaw = new byte[outCount];
            for (int i = 0; i < outCount; i++)
            {
                int i0 = (startPos + i * 2) % RingBufferSamples;
                int i1 = (i0 + 1) % RingBufferSamples;
                float s = (_ring[i0] + _ring[i1]) * 0.5f;

                if (i < fadeSamples)
                    s *= 0.5f - 0.5f * Mathf.Cos(Mathf.PI * i / fadeSamples);
                else if (i > outCount - fadeSamples)
                    s *= 0.5f - 0.5f * Mathf.Cos(Mathf.PI * (outCount - i) / fadeSamples);

                ulaw[i] = EncodeMuLaw(Mathf.Clamp(s, -1f, 1f));
            }
            return ulaw;
        }

        private void StoreLocalCandidateAndSend(byte[] ulaw)
        {
            if (ulaw == null || ulaw.Length == 0) return;
            if (_localCandidates.Count >= 3)
            {
                Array.Clear(_localCandidates[0], 0, _localCandidates[0].Length);
                _localCandidates.RemoveAt(0);
            }
            _localCandidates.Add(ulaw);

            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening)
                return;

            if (NetworkManager.Singleton.IsServer)
            {
                byte slot = 1;
                if (UnlistedMatchNetworkState.Instance != null)
                    UnlistedMatchNetworkState.Instance.GetLocalSlot(out slot);
                HostCacheClip(NetworkManager.Singleton.LocalClientId, slot, ulaw);
            }
            else
            {
                byte slot = 1;
                if (UnlistedMatchNetworkState.Instance != null)
                    UnlistedMatchNetworkState.Instance.GetLocalSlot(out slot);

                using (FastBufferWriter writer = new FastBufferWriter(ulaw.Length + 8, Allocator.Temp))
                {
                    writer.WriteValueSafe(slot);
                    writer.WriteValueSafe(ulaw.Length);
                    writer.WriteBytesSafe(ulaw, ulaw.Length);
                    NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(
                        CustomMsgChannel,
                        NetworkManager.ServerClientId,
                        writer,
                        NetworkDelivery.ReliableFragmentedSequenced);
                }
            }
        }

        private void OnHostReceivedClipMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return;
            float now = Time.unscaledTime;
            if (_hostLastUploadByClient.TryGetValue(senderClientId, out float lastAt) && (now - lastAt) < 10.0f)
                return;
            if (!reader.TryBeginRead(5)) return;

            reader.ReadValueSafe(out byte slot);
            reader.ReadValueSafe(out int len);
            if (len <= 0 || len > 40000 || !reader.TryBeginRead(len)) return;

            _hostLastUploadByClient[senderClientId] = now;
            byte[] payload = new byte[len];
            reader.ReadBytesSafe(ref payload, len);
            HostCacheClip(senderClientId, slot, payload);
        }

        private void HostCacheClip(ulong clientId, byte slot, byte[] ulaw)
        {
            if (_hostCache.Count >= 6)
            {
                if (_hostCache[0].ulawData != null)
                    Array.Clear(_hostCache[0].ulawData, 0, _hostCache[0].ulawData.Length);
                _hostCache.RemoveAt(0);
            }
            _hostCache.Add(new CachedClip
            {
                ownerClientId = clientId,
                ownerSlot = slot,
                ulawData = ulaw,
                lastPlayedTime = -999f
            });
        }

        public bool TrySelectCrossPlayerClip(ulong excludeClientId, out byte[] payload)
        {
            payload = null;
            float now = Time.unscaledTime;
            for (int i = _hostCache.Count - 1; i >= 0; i--)
            {
                CachedClip c = _hostCache[i];
                if (c.ownerClientId == excludeClientId && _hostCache.Count > 1) continue;
                if (now - c.lastPlayedTime < HostRepeatCooldownSeconds) continue;
                c.lastPlayedTime = now;
                _hostCache[i] = c;
                payload = c.ulawData;
                return true;
            }
            return false;
        }

        public void PlayMimicAtWorldPos(Vector3 worldPos, byte[] ulawPayload, float pitchJitter)
        {
            if (_lureSource == null) return;
            _lureSource.transform.position = worldPos;
            _lureSource.pitch = Mathf.Clamp(1.0f + pitchJitter, 0.94f, 1.06f);

            if (_playbackClip != null)
            {
                Destroy(_playbackClip);
                _playbackClip = null;
            }

            if (ulawPayload != null && ulawPayload.Length > 100)
            {
                float[] decoded = new float[ulawPayload.Length];
                for (int i = 0; i < ulawPayload.Length; i++)
                {
                    float s = DecodeMuLaw(ulawPayload[i]);
                    // Subtle tape soft-clip grit
                    decoded[i] = Mathf.Clamp(s * 1.18f - 0.14f * s * s * s, -0.95f, 0.95f);
                }
                _playbackClip = AudioClip.Create("MimicEcho_RAM", decoded.Length, 1, TransmitSampleRate, false);
                _playbackClip.SetData(decoded, 0);
                Array.Clear(decoded, 0, decoded.Length);
            }
            else
            {
                // Seamless fallback distress cue if squad mic denied or silent
                _playbackClip = UnlistedProceduralAudioSynth.CreateRelayClickClip();
            }

            _lureSource.clip = _playbackClip;
            _lureSource.Play();
        }

        public static byte EncodeMuLaw(float sample)
        {
            const float mu = 255f;
            float clamped = Mathf.Clamp(sample, -1f, 1f);
            int sign = clamped < 0f ? 0x80 : 0x00;
            float mag = Mathf.Abs(clamped);
            float comp = Mathf.Log(1f + mu * mag) / Mathf.Log(1f + mu);
            int q = Mathf.Clamp(Mathf.RoundToInt(comp * 127f), 0, 127);
            return (byte)(sign | (~q & 0x7F));
        }

        public static float DecodeMuLaw(byte ulaw)
        {
            const float mu = 255f;
            int sign = (ulaw & 0x80) != 0 ? -1 : 1;
            int mag = (~ulaw) & 0x7F;
            float norm = mag / 127f;
            return sign * (Mathf.Pow(1f + mu, norm) - 1f) / mu;
        }
    }
}
