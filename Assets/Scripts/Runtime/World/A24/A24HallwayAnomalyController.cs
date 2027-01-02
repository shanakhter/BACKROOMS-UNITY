using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Backrooms.Core.Math;
using Backrooms.Runtime.Audio;

namespace Backrooms.Runtime.World.A24
{
    /// <summary>
    /// R3 Part C: Rare hallway anomalies during quiet exploration (zero runtime Instantiate, zero GC):
    /// 1) Distant fluorescent tube pop &amp; permanent death (5 pooled dark diffuser caps + RelayClick.ogg).
    /// 2) Fake behind-you footsteps (2-3 muffled Step_01..06.wav via pooled 3D AudioSource + occlusion).
    /// 3) Fleeting rolling dark silhouette across unobstructed ahead T-junctions.
    /// </summary>
    public sealed class A24HallwayAnomalyController : IDisposable
    {
        public const int CapPoolSize = 5;

        private enum ActiveAnomaly
        {
            None = 0,
            TubePop = 1,
            BehindFootsteps = 2,
            JunctionShadow = 3
        }

        private A24WorldPlan _plan;
        private List<A24LightSpec> _externalLights;
        private bool _usePhysicsFallback;
        private Transform _listenerTf;
        private AudioClip _relayClickClip;
        private AudioClip[] _footstepClips;

        private GameObject[] _capObjects;
        private MeshFilter[] _capFilters;
        private Mesh _capQuadMesh;
        private bool[] _deadLightFlags;
        private int _usedCapCount;

        private AudioSource _relaySource;
        private UnlistedAudioOcclusion _relayOcclusion;
        private AudioSource _footstepSource;
        private UnlistedAudioOcclusion _footstepOcclusion;

        private GameObject _shadowGo;
        private MeshFilter _shadowFilter;
        private Mesh _shadowMesh;
        private Material _shadowMat;
        private Texture2D _shadowTex;

        private readonly List<int> _lightCandidates = new List<int>(64);
        private readonly List<int> _cellCandidates = new List<int>(256);
        private readonly RaycastHit[] _losHits = new RaycastHit[8];
        private readonly int[] _availableTypes = new int[3];

        private bool _allowAnomalies;
        private float _threat01;
        private float _cooldown;
        private ActiveAnomaly _active;

        // Tube pop sequence state
        private int _activeCapIdx = -1;
        private int _tubeStep;
        private float _phaseTimer;

        // Behind footsteps sequence state
        private int _footstepsRemaining;

        // Rolling shadow sequence state
        private Vector3 _shadowStartPos;
        private Vector3 _shadowEndPos;
        private float _shadowElapsed;
        private float _shadowDuration;

        private bool _disposed;

        public void Initialize(
            A24WorldPlan plan,
            Transform worldRoot,
            Transform audioListener,
            Material diffuserDarkMat,
            AudioClip relayClickClip,
            AudioClip[] footstepClips)
        {
            Dispose();
            _disposed = false;

            _plan = plan;
            _listenerTf = audioListener;
            _relayClickClip = relayClickClip;
            _footstepClips = footstepClips;
            _active = ActiveAnomaly.None;
            _usedCapCount = 0;
            _activeCapIdx = -1;
            _cooldown = UnityEngine.Random.Range(18f, 28f);

            if (_plan == null || worldRoot == null)
                return;

            int lightCount = _plan.lights != null ? _plan.lights.Count : 0;
            _deadLightFlags = new bool[lightCount];

            // 1) Pre-allocate pool of 5 dark diffuser cap quads (1.22m x 1.22m)
            _capQuadMesh = CreateDownwardQuadMesh("A24_PopCapQuad_Mesh", 1.22f, 1.22f);
            _capObjects = new GameObject[CapPoolSize];
            _capFilters = new MeshFilter[CapPoolSize];
            for (int i = 0; i < CapPoolSize; i++)
            {
                GameObject cap = new GameObject($"Anomaly_PopCap_{i}");
                cap.transform.SetParent(worldRoot, false);
                MeshFilter mf = cap.AddComponent<MeshFilter>();
                mf.sharedMesh = _capQuadMesh;
                MeshRenderer mr = cap.AddComponent<MeshRenderer>();
                mr.sharedMaterial = diffuserDarkMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                cap.SetActive(false);
                _capObjects[i] = cap;
                _capFilters[i] = mf;
            }

            // 2) Pre-allocate pooled 3D AudioSources + UnlistedAudioOcclusion
            GameObject relayGo = new GameObject("Anomaly_TubePop3D");
            relayGo.transform.SetParent(worldRoot, false);
            _relaySource = relayGo.AddComponent<AudioSource>();
            _relaySource.playOnAwake = false;
            _relaySource.loop = false;
            _relaySource.spatialBlend = 1f;
            _relaySource.rolloffMode = AudioRolloffMode.Linear;
            _relaySource.minDistance = 2.5f;
            _relaySource.maxDistance = 32f;
            _relaySource.volume = 0.68f;
            _relayOcclusion = relayGo.AddComponent<UnlistedAudioOcclusion>();
            _relayOcclusion.SetBaseVolume(0.68f);
            _relayOcclusion.SetListener(audioListener);

            GameObject stepGo = new GameObject("Anomaly_BehindStep3D");
            stepGo.transform.SetParent(worldRoot, false);
            _footstepSource = stepGo.AddComponent<AudioSource>();
            _footstepSource.playOnAwake = false;
            _footstepSource.loop = false;
            _footstepSource.spatialBlend = 1f;
            _footstepSource.rolloffMode = AudioRolloffMode.Linear;
            _footstepSource.minDistance = 1.5f;
            _footstepSource.maxDistance = 18f;
            _footstepSource.volume = 0.34f;
            _footstepOcclusion = stepGo.AddComponent<UnlistedAudioOcclusion>();
            _footstepOcclusion.SetBaseVolume(0.34f);
            _footstepOcclusion.SetListener(audioListener);

            // 3) Pre-allocate single pooled 2.1m-tall dark matte soft-gradient silhouette quad
            _shadowTex = CreateSilhouetteGradientTexture();
            _shadowMat = CreateSilhouetteMaterial(_shadowTex);
            _shadowMesh = CreateVerticalSilhouetteMesh("A24_JunctionShadow_Mesh", 0.78f, 2.10f);
            _shadowGo = new GameObject("Anomaly_JunctionShadow");
            _shadowGo.transform.SetParent(worldRoot, false);
            _shadowFilter = _shadowGo.AddComponent<MeshFilter>();
            _shadowFilter.sharedMesh = _shadowMesh;
            MeshRenderer smr = _shadowGo.AddComponent<MeshRenderer>();
            smr.sharedMaterial = _shadowMat;
            smr.shadowCastingMode = ShadowCastingMode.Off;
            smr.receiveShadows = false;
            smr.lightProbeUsage = LightProbeUsage.Off;
            smr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _shadowGo.SetActive(false);
        }

        public void InitializeFromWorldPoints(
            IReadOnlyList<Vector3> lightPoints,
            Vector3 exitLonePos,
            Transform worldRoot,
            Transform audioListener,
            Material diffuserDarkMat,
            AudioClip relayClickClip,
            AudioClip[] footstepClips)
        {
            A24WorldPlan synth = new A24WorldPlan();
            if (lightPoints != null)
            {
                for (int i = 0; i < lightPoints.Count; i++)
                {
                    Vector3 lp = lightPoints[i];
                    float dx = lp.x - exitLonePos.x;
                    float dz = lp.z - exitLonePos.z;
                    synth.lights.Add(new A24LightSpec
                    {
                        position = lp,
                        color = new Color(1f, 0.9f, 0.66f),
                        intensity = 3f,
                        range = 8f,
                        isLit = true,
                        isExitLoneLight = (dx * dx + dz * dz) <= 16.0f
                    });
                }
            }
            _usePhysicsFallback = true;
            Initialize(synth, worldRoot, audioListener, diffuserDarkMat, relayClickClip, footstepClips);
            _externalLights = synth.lights;
        }

        public void SetFootstepClips(AudioClip[] clips)
        {
            _footstepClips = clips;
        }

        public void SetContext(bool allowAnomalies, float threat01)
        {
            _allowAnomalies = allowAnomalies;
            _threat01 = threat01;
            if (!allowAnomalies && _active != ActiveAnomaly.None)
            {
                AbortActiveAnomalyCleanly();
            }
        }

        public void Tick(float dt, Vector3 playerWorldPos)
        {
            if (_disposed || _plan == null || dt <= 0f)
                return;

            if (_active != ActiveAnomaly.None)
            {
                TickActiveAnomaly(dt);
                return;
            }

            if (_allowAnomalies && _cooldown > 0f)
                _cooldown = Mathf.Max(0f, _cooldown - dt);

            if (!AnomalyCandidateEvaluator.CanTriggerAnomaly(_allowAnomalies, _threat01, _cooldown))
                return;

            Transform obsTf = _listenerTf != null ? _listenerTf : (Camera.main != null ? Camera.main.transform : null);
            Vector3 eyePos = obsTf != null ? obsTf.position : (playerWorldPos + new Vector3(0f, 0.86f, 0f));
            Vector3 obsFwdXZ = obsTf != null
                ? new Vector3(obsTf.forward.x, 0f, obsTf.forward.z)
                : Vector3.forward;
            if (obsFwdXZ.sqrMagnitude < 1e-6f) obsFwdXZ = Vector3.forward;

            TryTriggerRandomAnomaly(playerWorldPos, eyePos, obsFwdXZ);
        }

        private void TickActiveAnomaly(float dt)
        {
            if (_active == ActiveAnomaly.TubePop)
            {
                _phaseTimer -= dt;
                if (_phaseTimer <= 0f)
                {
                    if (_tubeStep == 0)
                    {
                        if (_activeCapIdx >= 0 && _capObjects != null && _capObjects[_activeCapIdx] != null)
                            _capObjects[_activeCapIdx].SetActive(false);
                        _tubeStep = 1;
                        _phaseTimer = 0.07f;
                    }
                    else
                    {
                        if (_activeCapIdx >= 0 && _capObjects != null && _capObjects[_activeCapIdx] != null)
                            _capObjects[_activeCapIdx].SetActive(true);
                        _activeCapIdx = -1;
                        _active = ActiveAnomaly.None;
                        _cooldown = UnityEngine.Random.Range(28f, 48f);
                    }
                }
            }
            else if (_active == ActiveAnomaly.BehindFootsteps)
            {
                _phaseTimer -= dt;
                if (_phaseTimer <= 0f)
                {
                    if (_footstepsRemaining > 0)
                    {
                        PlayNextBehindFootstep();
                        _footstepsRemaining--;
                        _phaseTimer = 0.36f;
                    }
                    else
                    {
                        _active = ActiveAnomaly.None;
                        _cooldown = UnityEngine.Random.Range(28f, 48f);
                    }
                }
            }
            else if (_active == ActiveAnomaly.JunctionShadow)
            {
                _shadowElapsed += dt;
                float u = _shadowDuration > 0.001f ? Mathf.Clamp01(_shadowElapsed / _shadowDuration) : 1f;
                if (_shadowGo != null)
                    _shadowGo.transform.position = Vector3.Lerp(_shadowStartPos, _shadowEndPos, u);

                if (u >= 1f)
                {
                    if (_shadowGo != null) _shadowGo.SetActive(false);
                    _active = ActiveAnomaly.None;
                    _cooldown = UnityEngine.Random.Range(28f, 48f);
                }
            }
        }

        private void AbortActiveAnomalyCleanly()
        {
            if (_active == ActiveAnomaly.TubePop && _activeCapIdx >= 0 && _capObjects != null && _capObjects[_activeCapIdx] != null)
            {
                // Leave popped tube permanently dead
                _capObjects[_activeCapIdx].SetActive(true);
                _activeCapIdx = -1;
            }
            if (_shadowGo != null)
                _shadowGo.SetActive(false);
            _footstepsRemaining = 0;
            _active = ActiveAnomaly.None;
        }

        private void TryTriggerRandomAnomaly(Vector3 playerWorldPos, Vector3 eyePos, Vector3 obsFwdXZ)
        {
            int typeCount = 0;
            if (_usedCapCount < CapPoolSize && _relayClickClip != null && _plan.lights != null && _plan.lights.Count > 0)
                _availableTypes[typeCount++] = 1;
            if (_footstepClips != null && _footstepClips.Length > 0)
                _availableTypes[typeCount++] = 2;
            if (_shadowGo != null)
                _availableTypes[typeCount++] = 3;

            if (typeCount == 0)
            {
                _cooldown = 12f;
                return;
            }

            // Shuffle available types in-place (Fisher-Yates, 0 alloc) so we fall back cleanly if one has no candidates
            for (int i = typeCount - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                int tmp = _availableTypes[i];
                _availableTypes[i] = _availableTypes[j];
                _availableTypes[j] = tmp;
            }

            for (int i = 0; i < typeCount; i++)
            {
                int t = _availableTypes[i];
                if (t == 1 && TryStartTubePop(playerWorldPos)) return;
                if (t == 2 && TryStartBehindFootsteps(playerWorldPos, obsFwdXZ)) return;
                if (t == 3 && TryStartJunctionShadow(playerWorldPos, eyePos, obsFwdXZ)) return;
            }

            // No geometry candidate matched this instant; retry quietly soon
            _cooldown = UnityEngine.Random.Range(6f, 11f);
        }

        private bool TryStartTubePop(Vector3 playerWorldPos)
        {
            if (_usedCapCount >= CapPoolSize || _plan.lights == null || _deadLightFlags == null)
                return false;

            _lightCandidates.Clear();
            for (int i = 0; i < _plan.lights.Count; i++)
            {
                A24LightSpec lt = _plan.lights[i];
                if (!lt.isLit || lt.isExitLoneLight || _deadLightFlags[i])
                    continue;

                float dx = lt.position.x - playerWorldPos.x;
                float dz = lt.position.z - playerWorldPos.z;
                float distSq = dx * dx + dz * dz;
                if (distSq >= 12f * 12f && distSq <= 28f * 28f)
                    _lightCandidates.Add(i);
            }

            if (_lightCandidates.Count == 0)
                return false;

            int lightIdx = _lightCandidates[UnityEngine.Random.Range(0, _lightCandidates.Count)];
            A24LightSpec targetLight = _plan.lights[lightIdx];
            _deadLightFlags[lightIdx] = true;

            _activeCapIdx = _usedCapCount++;
            GameObject cap = _capObjects[_activeCapIdx];
            if (cap != null)
            {
                cap.transform.position = new Vector3(targetLight.position.x, targetLight.position.y - 0.014f, targetLight.position.z);
                cap.SetActive(true);
            }

            if (_relaySource != null && _relayClickClip != null)
            {
                _relaySource.transform.position = new Vector3(targetLight.position.x, targetLight.position.y - 0.15f, targetLight.position.z);
                _relaySource.pitch = UnityEngine.Random.Range(0.90f, 1.04f);
                _relaySource.volume = 0.68f;
                if (_relayOcclusion != null) _relayOcclusion.SetBaseVolume(0.68f);
                _relaySource.PlayOneShot(_relayClickClip, 1.0f);
            }

            _active = ActiveAnomaly.TubePop;
            _tubeStep = 0;
            _phaseTimer = 0.10f;
            return true;
        }

        private bool TryStartBehindFootsteps(Vector3 playerWorldPos, Vector3 obsFwdXZ)
        {
            if (_footstepSource == null || _footstepClips == null || _footstepClips.Length == 0)
                return false;

            if (_usePhysicsFallback)
            {
                Vector3 fwdNorm = obsFwdXZ.normalized;
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    float ang = UnityEngine.Random.Range(-0.45f, 0.45f);
                    Vector3 backDir = -(Quaternion.Euler(0f, ang * Mathf.Rad2Deg, 0f) * fwdNorm);
                    float dist = UnityEngine.Random.Range(3.5f, 5.5f);
                    Vector3 cand = new Vector3(playerWorldPos.x, 0.85f, playerWorldPos.z) + backDir * dist;
                    if (!HasClearWorldLineOfSight(new Vector3(playerWorldPos.x, 0.85f, playerWorldPos.z), cand))
                        continue;
                    if (!Physics.Raycast(cand, Vector3.down, 1.5f, ~0, QueryTriggerInteraction.Ignore))
                        continue;
                    _footstepSource.transform.position = new Vector3(cand.x, 0.15f, cand.z);
                    _footstepsRemaining = UnityEngine.Random.Range(2, 4);
                    PlayNextBehindFootstep();
                    _footstepsRemaining--;
                    _active = ActiveAnomaly.BehindFootsteps;
                    _phaseTimer = 0.36f;
                    return true;
                }
                return false;
            }

            A24WorldPlan.WorldToCell(playerWorldPos.x, playerWorldPos.z, out int px, out int pz);
            int minX = Mathf.Max(2, px - 3);
            int maxX = Mathf.Min(A24WorldPlan.GridSize - 3, px + 3);
            int minZ = Mathf.Max(2, pz - 3);
            int maxZ = Mathf.Min(A24WorldPlan.GridSize - 3, pz + 3);

            _cellCandidates.Clear();
            for (int gz = minZ; gz <= maxZ; gz++)
            {
                for (int gx = minX; gx <= maxX; gx++)
                {
                    if (!_plan.IsOpen(gx, gz)) continue;
                    Vector3 cellCenter = A24WorldPlan.CellCenterToWorld(gx, gz);
                    if (!AnomalyCandidateEvaluator.IsBehindObserver(playerWorldPos, obsFwdXZ, cellCenter, 3.5f, 5.5f))
                        continue;
                    if (!HasGridOpenLine(_plan, px, pz, gx, gz))
                        continue;
                    _cellCandidates.Add(A24WorldPlan.Idx(gx, gz));
                }
            }

            if (_cellCandidates.Count == 0)
                return false;

            int cellIdx = _cellCandidates[UnityEngine.Random.Range(0, _cellCandidates.Count)];
            int cx = cellIdx % A24WorldPlan.GridSize;
            int cz = cellIdx / A24WorldPlan.GridSize;
            Vector3 footPos = A24WorldPlan.CellCenterToWorld(cx, cz);
            footPos.y = 0.15f;

            _footstepSource.transform.position = footPos;
            _footstepsRemaining = UnityEngine.Random.Range(2, 4); // 2 or 3 steps
            PlayNextBehindFootstep();
            _footstepsRemaining--;

            _active = ActiveAnomaly.BehindFootsteps;
            _phaseTimer = 0.36f;
            return true;
        }

        private void PlayNextBehindFootstep()
        {
            if (_footstepSource == null || _footstepClips == null || _footstepClips.Length == 0)
                return;

            AudioClip clip = _footstepClips[UnityEngine.Random.Range(0, _footstepClips.Length)];
            if (clip == null) return;

            _footstepSource.pitch = UnityEngine.Random.Range(0.86f, 0.96f);
            _footstepSource.volume = 0.34f;
            if (_footstepOcclusion != null) _footstepOcclusion.SetBaseVolume(0.34f);
            _footstepSource.PlayOneShot(clip, 1.0f);
        }

        private bool TryStartJunctionShadow(Vector3 playerWorldPos, Vector3 eyePos, Vector3 obsFwdXZ)
        {
            if (_shadowGo == null)
                return false;

            if (_usePhysicsFallback)
            {
                Vector3 fNorm = obsFwdXZ.normalized;
                Vector3 pXZ = new Vector3(-fNorm.z, 0f, fNorm.x);
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    float dist = UnityEngine.Random.Range(11f, 22f);
                    float lat = UnityEngine.Random.Range(-2.5f, 2.5f);
                    Vector3 center = new Vector3(playerWorldPos.x, 0f, playerWorldPos.z) + fNorm * dist + pXZ * lat;
                    Vector3 targetEye = new Vector3(center.x, 1.35f, center.z);
                    if (!HasClearWorldLineOfSight(eyePos, targetEye)) continue;
                    if (!Physics.Raycast(targetEye, Vector3.down, 2.2f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    float dirSign = UnityEngine.Random.Range(0, 2) == 0 ? 1f : -1f;
                    Vector3 moveAxis = pXZ * dirSign;
                    _shadowStartPos = center - moveAxis * 2.0f;
                    _shadowEndPos = center + moveAxis * 2.0f;
                    _shadowDuration = 4.0f / 5.2f;
                    _shadowElapsed = 0f;
                    Vector3 fDir = new Vector3(eyePos.x - center.x, 0f, eyePos.z - center.z);
                    if (fDir.sqrMagnitude > 0.001f)
                        _shadowGo.transform.rotation = Quaternion.LookRotation(fDir.normalized, Vector3.up);
                    _shadowGo.transform.position = _shadowStartPos;
                    _shadowGo.SetActive(true);
                    _active = ActiveAnomaly.JunctionShadow;
                    return true;
                }
                return false;
            }

            Vector3 fwdNorm = obsFwdXZ.normalized;
            Vector3 perpXZ = new Vector3(-fwdNorm.z, 0f, fwdNorm.x);
            int latX = Mathf.Abs(perpXZ.x) >= Mathf.Abs(perpXZ.z) ? 1 : 0;
            int latZ = latX == 1 ? 0 : 1;

            if (_usePhysicsFallback)
            {
                Vector3 fwdNorm = obsFwdXZ.normalized;
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    float ang = UnityEngine.Random.Range(-0.45f, 0.45f);
                    Vector3 backDir = -(Quaternion.Euler(0f, ang * Mathf.Rad2Deg, 0f) * fwdNorm);
                    float dist = UnityEngine.Random.Range(3.5f, 5.5f);
                    Vector3 cand = new Vector3(playerWorldPos.x, 0.85f, playerWorldPos.z) + backDir * dist;
                    if (!HasClearWorldLineOfSight(new Vector3(playerWorldPos.x, 0.85f, playerWorldPos.z), cand))
                        continue;
                    if (!Physics.Raycast(cand, Vector3.down, 1.5f, ~0, QueryTriggerInteraction.Ignore))
                        continue;
                    _footstepSource.transform.position = new Vector3(cand.x, 0.15f, cand.z);
                    _footstepsRemaining = UnityEngine.Random.Range(2, 4);
                    PlayNextBehindFootstep();
                    _footstepsRemaining--;
                    _active = ActiveAnomaly.BehindFootsteps;
                    _phaseTimer = 0.36f;
                    return true;
                }
                return false;
            }

            A24WorldPlan.WorldToCell(playerWorldPos.x, playerWorldPos.z, out int px, out int pz);
            int minX = Mathf.Max(2, px - 12);
            int maxX = Mathf.Min(A24WorldPlan.GridSize - 3, px + 12);
            int minZ = Mathf.Max(2, pz - 12);
            int maxZ = Mathf.Min(A24WorldPlan.GridSize - 3, pz + 12);

            _cellCandidates.Clear();
            for (int gz = minZ; gz <= maxZ; gz++)
            {
                for (int gx = minX; gx <= maxX; gx++)
                {
                    if (!_plan.IsOpen(gx, gz)) continue;
                    if (!_plan.IsOpen(gx + latX, gz + latZ) || !_plan.IsOpen(gx - latX, gz - latZ))
                        continue;

                    Vector3 center = A24WorldPlan.CellCenterToWorld(gx, gz);
                    if (!AnomalyCandidateEvaluator.IsAheadInJunctionRange(playerWorldPos, fwdNorm, center, 11f, 22f))
                        continue;

                    _cellCandidates.Add(A24WorldPlan.Idx(gx, gz));
                }
            }

            if (_cellCandidates.Count == 0)
                return false;

            // Shuffle up to a few candidates to check unobstructed line-of-sight
            int checks = Mathf.Min(12, _cellCandidates.Count);
            for (int attempt = 0; attempt < checks; attempt++)
            {
                int pick = UnityEngine.Random.Range(attempt, _cellCandidates.Count);
                int cellIdx = _cellCandidates[pick];
                _cellCandidates[pick] = _cellCandidates[attempt];
                _cellCandidates[attempt] = cellIdx;

                int cx = cellIdx % A24WorldPlan.GridSize;
                int cz = cellIdx / A24WorldPlan.GridSize;
                Vector3 center = A24WorldPlan.CellCenterToWorld(cx, cz);
                Vector3 targetEye = new Vector3(center.x, 1.35f, center.z);

                if (!HasClearWorldLineOfSight(eyePos, targetEye))
                    continue;

                float dirSign = UnityEngine.Random.Range(0, 2) == 0 ? 1f : -1f;
                Vector3 moveAxis = new Vector3(latX, 0f, latZ) * dirSign;

                _shadowStartPos = center - moveAxis * 2.0f;
                _shadowEndPos = center + moveAxis * 2.0f;
                _shadowDuration = 4.0f / 5.2f;
                _shadowElapsed = 0f;

                Vector3 faceDir = new Vector3(eyePos.x - center.x, 0f, eyePos.z - center.z);
                if (faceDir.sqrMagnitude > 0.001f)
                    _shadowGo.transform.rotation = Quaternion.LookRotation(faceDir.normalized, Vector3.up);
                _shadowGo.transform.position = _shadowStartPos;
                _shadowGo.SetActive(true);

                _active = ActiveAnomaly.JunctionShadow;
                return true;
            }

            return false;
        }

        private bool HasClearWorldLineOfSight(Vector3 origin, Vector3 target)
        {
            Vector3 delta = target - origin;
            float dist = delta.magnitude;
            if (dist <= 0.25f) return true;

            int hits = Physics.RaycastNonAlloc(origin, delta / dist, _losHits, dist - 0.25f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                Collider col = _losHits[i].collider;
                if (col == null || col is CharacterController) continue;
                return false;
            }
            return true;
        }

        private static bool HasGridOpenLine(A24WorldPlan plan, int x0, int z0, int x1, int z1)
        {
            int dx = Mathf.Abs(x1 - x0);
            int dz = Mathf.Abs(z1 - z0);
            int sx = x0 < x1 ? 1 : -1;
            int sz = z0 < z1 ? 1 : -1;
            int err = dx - dz;
            int cx = x0, cz = z0;
            while (true)
            {
                if (!plan.IsOpen(cx, cz)) return false;
                if (cx == x1 && cz == z1) return true;
                int e2 = err * 2;
                if (e2 > -dz) { err -= dz; cx += sx; }
                if (e2 < dx) { err += dx; cz += sz; }
            }
        }

        private static Mesh CreateDownwardQuadMesh(string meshName, float width, float depth)
        {
            float hx = width * 0.5f;
            float hz = depth * 0.5f;
            Mesh m = new Mesh { name = meshName };
            m.SetVertices(new[]
            {
                new Vector3(-hx, 0f, -hz),
                new Vector3( hx, 0f, -hz),
                new Vector3( hx, 0f,  hz),
                new Vector3(-hx, 0f,  hz)
            });
            m.SetNormals(new[] { Vector3.down, Vector3.down, Vector3.down, Vector3.down });
            m.SetUVs(0, new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up });
            m.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0, true);
            m.RecalculateBounds();
            return m;
        }

        private static Mesh CreateVerticalSilhouetteMesh(string meshName, float width, float height)
        {
            float hx = width * 0.5f;
            Mesh m = new Mesh { name = meshName };
            m.SetVertices(new[]
            {
                new Vector3(-hx, 0f, 0f),
                new Vector3( hx, 0f, 0f),
                new Vector3( hx, height, 0f),
                new Vector3(-hx, height, 0f)
            });
            m.SetNormals(new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward });
            m.SetUVs(0, new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up });
            m.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0, true);
            m.RecalculateBounds();
            return m;
        }

        private static Texture2D CreateSilhouetteGradientTexture()
        {
            const int w = 32;
            const int h = 64;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "T_A24_JunctionShadow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color32[] px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                // Tall humanoid-like profile: soft fade at feet and crown, slightly narrower shoulders/head
                float vFade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(v / 0.14f))
                            * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - v) / 0.22f));
                float widthProfile = v > 0.78f ? 0.56f : (v > 0.55f ? 0.92f : 0.78f);

                for (int x = 0; x < w; x++)
                {
                    float u = ((x + 0.5f) / w) * 2f - 1f;
                    float dist = Mathf.Abs(u) / widthProfile;
                    float hFade = Mathf.SmoothStep(1f, 0f, Mathf.Clamp01((dist - 0.15f) / 0.85f));
                    float a = Mathf.Clamp01(vFade * hFade);
                    byte ab = (byte)Mathf.RoundToInt(a * 255f);
                    px[y * w + x] = new Color32(255, 255, 255, ab);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static Material CreateSilhouetteMaterial(Texture2D gradTex)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
            Material mat = new Material(sh) { name = "M_A24_JunctionShadow_Runtime" };
            mat.SetTexture("_BaseMap", gradTex);
            mat.SetColor("_BaseColor", new Color(6f / 255f, 6f / 255f, 5f / 255f, 0.62f));
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_AlphaClip", 0f);
            mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = 3005;
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.DisableKeyword("_ALPHATEST_ON");
            return mat;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _active = ActiveAnomaly.None;

            if (_capFilters != null)
            {
                for (int i = 0; i < _capFilters.Length; i++)
                {
                    if (_capFilters[i] != null) _capFilters[i].sharedMesh = null;
                }
                _capFilters = null;
            }
            if (_shadowFilter != null)
            {
                _shadowFilter.sharedMesh = null;
                _shadowFilter = null;
            }

            if (_capQuadMesh != null)
            {
                UnityEngine.Object.Destroy(_capQuadMesh);
                _capQuadMesh = null;
            }
            if (_shadowMesh != null)
            {
                UnityEngine.Object.Destroy(_shadowMesh);
                _shadowMesh = null;
            }
            if (_shadowMat != null)
            {
                UnityEngine.Object.Destroy(_shadowMat);
                _shadowMat = null;
            }
            if (_shadowTex != null)
            {
                UnityEngine.Object.Destroy(_shadowTex);
                _shadowTex = null;
            }

            _capObjects = null;
            _shadowGo = null;
            _relaySource = null;
            _relayOcclusion = null;
            _footstepSource = null;
            _footstepOcclusion = null;
            _deadLightFlags = null;
            _externalLights = null;
            _usePhysicsFallback = false;
            _plan = null;
        }
    }
}
