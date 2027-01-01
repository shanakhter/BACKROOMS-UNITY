using System;
using UnityEngine;
using UnityEngine.AI;

namespace Backrooms.Runtime.AI
{
    /// <summary>
    /// Customized zero-GC Backrooms: Unlisted Horror Director (ported from Horror AI Toolkit's
    /// AIdirector.cs + ActivePlayerArea.cs + AIGroup.cs).
    /// - 4-state Alien-Isolation tension loop: Calm -> Escalating -> Peak -> Relief.
    /// - Dynamically shrinks ActivePlayerArea patrol radius as stress rises (42m -> 20m).
    /// - Spawns/relocates the entity out of camera frustum & behind walls on verified NavMesh paths.
    /// - Exposes Threat01 (0..1) so BackroomsLevel0Controller drives VHS panic + BodyCam breathing.
    /// </summary>
    public sealed class UnlistedHorrorDirector : MonoBehaviour
    {
        public enum TensionPhase
        {
            Calm = 0,
            Escalating = 1,
            Peak = 2,
            Relief = 3
        }

        [Header("Core References")]
        public UnlistedEntityAI primaryEntity;
        public Transform playerTransform;
        public Camera playerCamera;

        [Header("Tension FSM Tuning (Seconds & Multipliers)")]
        public float calmHoldSeconds = 12f;
        public float peakHoldSeconds = 14f;
        public float stressGainPerSec = 0.022f;
        public float stressFadePerSec = 0.032f;
        public float minPatrolRadius = 22f;
        public float maxPatrolRadius = 46f;
        public float minRelocateDistance = 26f;

        [Header("Live Readouts")]
        public TensionPhase Phase { get; private set; } = TensionPhase.Calm;
        public float Stress01 { get; private set; }
        public float ActivePatrolRadius { get; private set; } = 38f;
        public float SpeedMultiplier { get; private set; } = 1.0f;
        public float DetectionMultiplier { get; private set; } = 1.0f;
        public float Threat01 { get; private set; }
        public float DepthSpeedBonus { get; private set; } = 1.0f;
        public bool IsActiveMode { get; private set; }
        public bool IsBlackoutMode { get; private set; }
        public bool IsCoopMatch { get; set; }

        public event Action OnPlayerCaught;
        public event Action OnEntityRecoiled;

        private float _phaseTimer;
        private NavMeshPath _pathCache;
        private float _stuckRelocateTimer;
        private readonly RaycastHit[] _losBuf = new RaycastHit[8];

        private void Awake()
        {
            _pathCache = new NavMeshPath();
            if (primaryEntity != null)
            {
                primaryEntity.OnPlayerCaught += HandleEntityCaughtPlayer;
                primaryEntity.OnEntityRecoiled += HandleEntityRecoiled;
                primaryEntity.gameObject.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            if (primaryEntity != null)
            {
                primaryEntity.OnPlayerCaught -= HandleEntityCaughtPlayer;
                primaryEntity.OnEntityRecoiled -= HandleEntityRecoiled;
            }
        }

        private void HandleEntityCaughtPlayer()
        {
            // Double safety belt: NEVER kill Host locally during co-op match!
            if (IsActiveMode && !IsCoopMatch)
                OnPlayerCaught?.Invoke();
        }

        private void HandleEntityRecoiled()
        {
            if (IsActiveMode)
                OnEntityRecoiled?.Invoke();
        }

        public void ConfigureForMode(bool enableMonster, bool blackoutAggro, Transform player, Camera cam)
        {
            playerTransform = player;
            playerCamera = cam;
            IsActiveMode = enableMonster;
            IsBlackoutMode = blackoutAggro;
            Stress01 = 0.15f;
            Phase = TensionPhase.Calm;
            _phaseTimer = 0f;
            _stuckRelocateTimer = 0f;
            Threat01 = 0f;

            if (primaryEntity == null)
                return;

            if (!enableMonster)
            {
                primaryEntity.Deactivate();
                return;
            }

            primaryEntity.isCoopMatch = IsCoopMatch;
            primaryEntity.SetTargets(this, player, cam, blackoutAggro);

            Vector3 spawnPos;
            if (TryFindOutOfSightNavPoint(minRelocateDistance, maxPatrolRadius, out spawnPos))
            {
                primaryEntity.ActivateAt(spawnPos);
            }
            else if (player != null && NavMesh.SamplePosition(player.position + player.forward * -20f, out NavMeshHit hit, 12f, NavMesh.AllAreas))
            {
                primaryEntity.ActivateAt(hit.position);
            }
            else
            {
                primaryEntity.ActivateAt(transform.position);
            }
        }

        public void ReportPlayerNoise(Vector3 worldPos, float loudnessMeters)
        {
            if (!IsActiveMode || primaryEntity == null || !primaryEntity.gameObject.activeInHierarchy)
                return;
            if (float.IsNaN(loudnessMeters) || float.IsInfinity(loudnessMeters) || loudnessMeters <= 0.5f)
                return;
            primaryEntity.NotifySoundHeard(worldPos, loudnessMeters);
        }

        public void ReportPlayerTorchState(bool torchOn)
        {
            if (!IsActiveMode || primaryEntity == null || !primaryEntity.gameObject.activeInHierarchy)
                return;
            primaryEntity.SetPlayerTorchActive(torchOn);
        }

        public void SetDepthScaling(int depth)
        {
            DepthSpeedBonus = Mathf.Clamp(1.0f + (Mathf.Max(1, depth) - 1) * 0.06f, 1.0f, 1.55f);
        }

        public void AlertEntityToPosition(Vector3 worldPos)
        {
            if (!IsActiveMode || primaryEntity == null || !primaryEntity.gameObject.activeInHierarchy)
                return;
            primaryEntity.ForceInvestigatePosition(worldPos);
            AddExternalStress(0.28f);
        }

        public void SetOutageActive(bool outage)
        {
            if (!IsActiveMode || primaryEntity == null)
                return;
            primaryEntity.SetRoomOutageActive(outage);
        }

        public void AddExternalStress(float delta)
        {
            Stress01 = Mathf.Clamp01(Stress01 + delta);
        }

        public bool TrySamplePointInPatrolRing(out Vector3 pos, float radiusScale = 1f)
        {
            pos = Vector3.zero;
            if (playerTransform == null)
                return false;

            float r = Mathf.Max(10f, ActivePatrolRadius * radiusScale);
            for (int attempt = 0; attempt < 16; attempt++)
            {
                Vector2 rnd = UnityEngine.Random.insideUnitCircle * r;
                Vector3 candidate = playerTransform.position + new Vector3(rnd.x, 0f, rnd.y);
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 6.0f, NavMesh.AllAreas))
                    continue;
                // Require clean wall clearance so entity stalks through open halls instead of hugging walls!
                if (NavMesh.FindClosestEdge(hit.position, out NavMeshHit edgeHit, NavMesh.AllAreas) && edgeHit.distance < 0.72f)
                    continue;
                // Verify entity can actually walk a COMPLETE path there (never dead-end behind solid wall!)
                if (primaryEntity != null && primaryEntity.gameObject.activeInHierarchy)
                {
                    if (_pathCache == null) _pathCache = new NavMeshPath();
                    if (!NavMesh.CalculatePath(primaryEntity.transform.position, hit.position, NavMesh.AllAreas, _pathCache) ||
                        _pathCache.status != NavMeshPathStatus.PathComplete)
                        continue;
                }
                pos = hit.position;
                return true;
            }
            return false;
        }

        public bool TryFindOutOfSightNavPoint(float minDist, float maxDist, out Vector3 result)
        {
            result = Vector3.zero;
            if (playerTransform == null)
                return false;

            Vector3 pPos = playerTransform.position;
            Vector3 pFwd = playerCamera != null ? playerCamera.transform.forward : playerTransform.forward;

            for (int attempt = 0; attempt < 28; attempt++)
            {
                float ang = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                float dist = UnityEngine.Random.Range(minDist, maxDist);
                Vector3 sample = pPos + new Vector3(Mathf.Cos(ang) * dist, 0f, Mathf.Sin(ang) * dist);

                if (!NavMesh.SamplePosition(sample, out NavMeshHit hit, 6.0f, NavMesh.AllAreas))
                    continue;

                // Strictly reject wall-hugging spawn spots so Bacteria never spawns sticking through a wall!
                if (NavMesh.FindClosestEdge(hit.position, out NavMeshHit edgeHit, NavMesh.AllAreas) && edgeHit.distance < 0.90f)
                    continue;

                Vector3 toCandidate = hit.position - pPos;
                float flatDist = new Vector2(toCandidate.x, toCandidate.z).magnitude;
                if (flatDist < minDist)
                    continue;

                // Prefer behind camera OR obstructed by solid wall (skip player CharacterController capsules!)
                bool behind = Vector3.Dot(pFwd, toCandidate.normalized) < 0.25f;
                bool occluded = HasSolidWallBetween(pPos + Vector3.up * 1.4f, hit.position + Vector3.up * 1.4f);
                if (!behind && !occluded)
                    continue;

                if (_pathCache == null) _pathCache = new NavMeshPath();
                if (NavMesh.CalculatePath(hit.position, pPos, NavMesh.AllAreas, _pathCache) &&
                    _pathCache.status == NavMeshPathStatus.PathComplete)
                {
                    result = hit.position;
                    return true;
                }
            }
            return false;
        }

        private bool HasSolidWallBetween(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            float dist = d.magnitude;
            if (dist < 0.1f) return false;
            int hits = Physics.RaycastNonAlloc(from, d / dist, _losBuf, dist, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                Collider col = _losBuf[i].collider;
                if (col == null || col is CharacterController) continue;
                return true;
            }
            return false;
        }

        private void Update()
        {
            if (!IsActiveMode || playerTransform == null)
            {
                Threat01 = 0f;
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f)
                return;

            StepTensionFsm(dt);

            if (primaryEntity != null && primaryEntity.gameObject.activeInHierarchy)
            {
                float dist = Vector3.Distance(playerTransform.position, primaryEntity.transform.position);
                if (dist < 11f)
                    AddExternalStress(dt * 0.055f);
                else if (dist > 26f)
                    AddExternalStress(-dt * 0.025f);

                if (primaryEntity.Blackboard.playerVisibleNow)
                    AddExternalStress(dt * 0.14f);

                float distThreat = Mathf.Clamp01(1f - Mathf.InverseLerp(3.0f, 22.0f, dist));
                float sightBonus = primaryEntity.Blackboard.playerVisibleNow ? 0.35f : 0f;
                Threat01 = Mathf.Clamp01(Mathf.Lerp(Threat01, distThreat * 0.78f + sightBonus, 1f - Mathf.Exp(-3.5f * dt)));

                // Gentle rubber-band relocate during Relief/Calm if entity wandered > 48m away
                if ((Phase == TensionPhase.Calm || Phase == TensionPhase.Relief) && dist > 48f && !primaryEntity.Blackboard.playerVisibleNow)
                {
                    _stuckRelocateTimer += dt;
                    if (_stuckRelocateTimer >= 8f)
                    {
                        _stuckRelocateTimer = 0f;
                        if (TryFindOutOfSightNavPoint(20f, 34f, out Vector3 reloc))
                            primaryEntity.TeleportTo(reloc);
                    }
                }
                else
                {
                    _stuckRelocateTimer = 0f;
                }
            }
        }

        private void StepTensionFsm(float dt)
        {
            float blackoutBoost = IsBlackoutMode ? 1.25f : 1.0f;

            switch (Phase)
            {
                case TensionPhase.Calm:
                    _phaseTimer += dt;
                    SpeedMultiplier = 0.96f * blackoutBoost * DepthSpeedBonus;
                    DetectionMultiplier = 0.90f;
                    if (_phaseTimer >= calmHoldSeconds)
                    {
                        _phaseTimer = 0f;
                        Phase = TensionPhase.Escalating;
                    }
                    break;

                case TensionPhase.Escalating:
                    Stress01 = Mathf.Clamp01(Stress01 + stressGainPerSec * blackoutBoost * dt);
                    SpeedMultiplier = Mathf.Lerp(1.0f, 1.28f, Stress01) * blackoutBoost * DepthSpeedBonus;
                    DetectionMultiplier = Mathf.Lerp(1.0f, 1.35f, Stress01);
                    if (Stress01 >= 0.98f)
                    {
                        _phaseTimer = 0f;
                        Phase = TensionPhase.Peak;
                    }
                    break;

                case TensionPhase.Peak:
                    _phaseTimer += dt;
                    SpeedMultiplier = 1.34f * blackoutBoost * DepthSpeedBonus;
                    DetectionMultiplier = 1.45f;
                    if (_phaseTimer >= peakHoldSeconds)
                    {
                        _phaseTimer = 0f;
                        Phase = TensionPhase.Relief;
                    }
                    break;

                case TensionPhase.Relief:
                    Stress01 = Mathf.Clamp01(Stress01 - stressFadePerSec * dt);
                    SpeedMultiplier = Mathf.Lerp(0.88f, 1.05f, Stress01) * DepthSpeedBonus;
                    DetectionMultiplier = 0.85f;
                    if (Stress01 <= 0.12f)
                    {
                        _phaseTimer = 0f;
                        Phase = TensionPhase.Calm;
                    }
                    break;
            }

            ActivePatrolRadius = Mathf.Lerp(maxPatrolRadius, minPatrolRadius, Stress01);
        }
    }
}
