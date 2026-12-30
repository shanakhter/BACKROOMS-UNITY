using System;
using UnityEngine;
using UnityEngine.AI;

namespace Backrooms.Runtime.AI
{
    /// <summary>
    /// Customized zero-GC Backrooms: Unlisted Stalker AI (ported from Horror AI Toolkit's
    /// AI.cs + AIactions.cs + soundEmitter.cs):
    /// - Priority Behaviour Tree: Catch -> Torch Hesitation -> Chase -> Hear Sound -> Search -> Stalk Patrol.
    /// - Real NavMesh path-length acoustic hearing (footsteps follow corridors, NOT magically through walls!).
    /// - Torch-beam detection bonus + optional weeping-angel hesitation when first lit directly.
    /// - Zero dynamic shadows, zero per-frame allocations, cleanly swapped for any future FBX mesh.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public sealed class UnlistedEntityAI : MonoBehaviour
    {
        public event Action OnPlayerCaught;
        public event Action OnPlayerSpotted;

        [Header("Detection Tuning")]
        public float sightRangeNormal = 19f;
        public float sightRangeTorchOn = 27f;
        public float closeSenseRange = 3.2f;
        public float fieldOfViewDeg = 128f;
        public float catchRange = 1.35f;
        public float sightCheckInterval = 0.20f;

        [Header("Movement Speeds (m/s)")]
        public float patrolSpeed = 1.85f;
        public float searchSpeed = 2.50f;
        public float chaseSpeed = 3.55f; // Slower than player sprint (4.8m/s) so escaping feels fair!
        public float turnSpeed = 5.0f;

        [Header("Search & Stalk Timers")]
        public float searchDuration = 7.5f;
        public float soundSearchDuration = 5.0f;
        public float idleDurationMin = 1.5f;
        public float idleDurationMax = 4.0f;

        [Header("Backrooms Signature Traits")]
        public bool torchCausesBriefHesitation = true;
        public float torchHesitationDuration = 0.55f;
        public float torchHesitationCooldown = 9.0f;

        [Header("Visual Rig")]
        public Transform headPivot;
        public Transform torsoPivot;
        public Transform legLPivot;
        public Transform legRPivot;
        public Transform armLPivot;
        public Transform armRPivot;
        public bool isFullModelGlb;

        public AiBlackboard Blackboard { get; } = new AiBlackboard();

        private NavMeshAgent _agent;
        private UnlistedHorrorDirector _director;
        private Transform _playerTf;
        private Camera _playerCam;
        private BTNode _tree;
        private NavMeshPath _pathCache;

        private bool _blackoutMode;
        private bool _roomOutageActive;
        private bool _playerTorchOn = true;
        private float _sightTimer;
        private float _repathTimer;
        private float _idleTimer;
        private float _hesitationCd;
        private bool _catchFired;
        private bool _wasVisible;
        private float _swayPhase;
        private float _activeGraceTimer;
        private float _progressTimer;
        private float _totalStuckTimer;
        private Vector3 _lastProgressPos;

        private Quaternion _headRestRot = Quaternion.identity;
        private Quaternion _torsoRestRot = Quaternion.identity;
        private Quaternion _legLRestRot = Quaternion.identity;
        private Quaternion _legRRestRot = Quaternion.identity;
        private Quaternion _armLRestRot = Quaternion.identity;
        private Quaternion _armRRestRot = Quaternion.identity;

        private void Awake()
        {
            _pathCache = new NavMeshPath();
            _agent = GetComponent<NavMeshAgent>();
            _agent.autoTraverseOffMeshLink = false;
            _agent.updatePosition = true;
            _agent.updateRotation = false;
            _agent.stoppingDistance = 0.6f;

            if (headPivot != null) _headRestRot = headPivot.localRotation;
            if (torsoPivot != null) _torsoRestRot = torsoPivot.localRotation;
            if (legLPivot != null) _legLRestRot = legLPivot.localRotation;
            if (legRPivot != null) _legRRestRot = legRPivot.localRotation;
            if (armLPivot != null) _armLRestRot = armLPivot.localRotation;
            if (armRPivot != null) _armRRestRot = armRPivot.localRotation;

            BuildTree();
        }

        private void BuildTree()
        {
            BTSequence catchSeq = new BTSequence(
                new BTAction(CheckCanCatchPlayer),
                new BTAction(DoCatchPlayer));

            BTSequence hesitateSeq = new BTSequence(
                new BTAction(CheckTorchHesitation),
                new BTAction(DoPauseStare));

            BTSequence chaseSeq = new BTSequence(
                new BTAction((bb, dt) => bb.playerVisibleNow ? BTStatus.Success : BTStatus.Failure),
                new BTAction(DoChasePlayer));

            BTSequence soundSeq = new BTSequence(
                new BTAction((bb, dt) => bb.hasRecentlyHeardSound ? BTStatus.Success : BTStatus.Failure),
                new BTAction(DoInvestigateSound));

            BTSequence searchSeenSeq = new BTSequence(
                new BTAction((bb, dt) => bb.hasRecentlySeenPlayer ? BTStatus.Success : BTStatus.Failure),
                new BTAction(DoSearchLastSeen));

            BTAction patrolAct = new BTAction(DoStalkPatrol);

            _tree = new BTSelector(catchSeq, hesitateSeq, chaseSeq, soundSeq, searchSeenSeq, patrolAct);
        }

        public void SetTargets(UnlistedHorrorDirector director, Transform player, Camera cam, bool blackoutMode)
        {
            _director = director;
            _playerTf = player;
            _playerCam = cam;
            _blackoutMode = blackoutMode;
            _roomOutageActive = false;
            _catchFired = false;
        }

        public void ActivateAt(Vector3 worldPos)
        {
            Blackboard.Reset();
            _tree?.Reset();
            _catchFired = false;
            _idleTimer = 0f;
            _repathTimer = 0f;
            _hesitationCd = 0f;
            _progressTimer = 0f;
            _totalStuckTimer = 0f;
            _activeGraceTimer = 4.0f; // Fair spawn grace so player never gets instant-killed!
            gameObject.SetActive(true);

            if (_agent != null)
            {
                if (NavMesh.SamplePosition(worldPos, out NavMeshHit hit, 6f, NavMesh.AllAreas))
                    transform.position = hit.position;
                else
                    transform.position = worldPos;
                _agent.Warp(transform.position);
                _agent.isStopped = false;
                _lastProgressPos = transform.position;
            }
            else
            {
                transform.position = worldPos;
            }
        }

        public void TeleportTo(Vector3 worldPos)
        {
            if (_agent != null && _agent.isOnNavMesh)
                _agent.Warp(worldPos);
            else
                transform.position = worldPos;
            Blackboard.hasTargetPos = false;
        }

        public void Deactivate()
        {
            Blackboard.Reset();
            _catchFired = false;
            if (_agent != null && _agent.isOnNavMesh)
                _agent.isStopped = true;
            gameObject.SetActive(false);
        }

        public void ForceInvestigatePosition(Vector3 worldPos)
        {
            Blackboard.lastHeardSoundPos = worldPos;
            Blackboard.lastHeardLoudness = 100f;
            Blackboard.hasRecentlyHeardSound = true;
            Blackboard.timeSinceLastHeard = 0f;
        }

        public void SetPlayerTorchActive(bool on)
        {
            _playerTorchOn = on;
        }

        public void SetRoomOutageActive(bool outage)
        {
            _roomOutageActive = outage;
        }

        /// <summary>
        /// Real NavMesh corridor path-length hearing check (ported from AIactions.CalculatePathLength).
        /// Footsteps only alert the entity if the walking path distance is <= loudnessMeters!
        /// </summary>
        public void NotifySoundHeard(Vector3 soundPos, float loudnessMeters)
        {
            if (!gameObject.activeInHierarchy || _agent == null || !_agent.isOnNavMesh || loudnessMeters <= 0.5f)
                return;

            float directDist = Vector3.Distance(transform.position, soundPos);
            if (directDist > loudnessMeters * 1.15f)
                return;

            float pathLen = CalculatePathLength(soundPos);
            if (pathLen <= loudnessMeters)
            {
                Blackboard.lastHeardSoundPos = soundPos;
                Blackboard.lastHeardLoudness = loudnessMeters;
                Blackboard.hasRecentlyHeardSound = true;
                Blackboard.timeSinceLastHeard = 0f;
            }
        }

        private float CalculatePathLength(Vector3 targetPos)
        {
            if (_pathCache == null) _pathCache = new NavMeshPath();
            if (!_agent.CalculatePath(targetPos, _pathCache) || _pathCache.status == NavMeshPathStatus.PathInvalid)
                return 9999f;

            Vector3[] corners = _pathCache.corners;
            if (corners == null || corners.Length == 0)
                return Vector3.Distance(transform.position, targetPos);

            float len = 0f;
            Vector3 prev = transform.position;
            for (int i = 0; i < corners.Length; i++)
            {
                len += Vector3.Distance(prev, corners[i]);
                prev = corners[i];
            }
            return len;
        }

        private void Update()
        {
            if (_playerTf == null || _agent == null || _catchFired)
                return;

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f)
                return;

            Blackboard.timeSinceLastSeen += dt;
            Blackboard.timeSinceLastHeard += dt;
            if (_activeGraceTimer > 0f) _activeGraceTimer -= dt;
            if (_hesitationCd > 0f) _hesitationCd = Mathf.Max(0f, _hesitationCd - dt);
            if (_repathTimer > 0f) _repathTimer -= dt;

            if (Blackboard.timeSinceLastSeen > searchDuration)
                Blackboard.hasRecentlySeenPlayer = false;
            if (Blackboard.timeSinceLastHeard > soundSearchDuration)
                Blackboard.hasRecentlyHeardSound = false;

            Blackboard.distanceToPlayer = Vector3.Distance(transform.position, _playerTf.position);

            _sightTimer += dt;
            if (_sightTimer >= sightCheckInterval)
            {
                _sightTimer = 0f;
                EvaluateSightAndTorch();
            }

            _tree?.Tick(Blackboard, dt);
            CheckAndRecoverIfStuck(dt);
            UpdateFacingAndEerieSway(dt);
        }

        private void CheckAndRecoverIfStuck(float dt)
        {
            if (_agent == null || !_agent.isOnNavMesh || _agent.isStopped)
            {
                _progressTimer = 0f;
                return;
            }

            // Detect partial/invalid path hugging a wall OR stalled progress < 0.35m over 1.2s
            _progressTimer += dt;
            if (_progressTimer < 1.2f) return;
            _progressTimer = 0f;

            float moved = Vector3.Distance(transform.position, _lastProgressPos);
            _lastProgressPos = transform.position;

            bool badPath = _agent.hasPath && (_agent.pathStatus == NavMeshPathStatus.PathInvalid ||
                           (_agent.pathStatus == NavMeshPathStatus.PathPartial && _agent.remainingDistance < 1.8f));

            if (moved < 0.35f || badPath)
            {
                _totalStuckTimer += 1.2f;
                // First recovery: drop blocked target & immediately pick a clean center-hall waypoint!
                Blackboard.hasTargetPos = false;
                Blackboard.hasRecentlyHeardSound = false;
                _idleTimer = 0f;
                _repathTimer = 0f;
                if (_director != null && _director.TrySamplePointInPatrolRing(out Vector3 escapePt, 1f))
                {
                    Blackboard.currentTargetPos = escapePt;
                    Blackboard.hasTargetPos = true;
                    _agent.SetDestination(escapePt);
                }

                // Hard failsafe: if somehow wedged >= 3.6s out of player's direct view, relocate cleanly!
                if (_totalStuckTimer >= 3.6f && !Blackboard.playerVisibleNow && _director != null)
                {
                    _totalStuckTimer = 0f;
                    if (_director.TryFindOutOfSightNavPoint(24f, 40f, out Vector3 reloc))
                    {
                        TeleportTo(reloc);
                        _lastProgressPos = reloc;
                    }
                }
            }
            else
            {
                _totalStuckTimer = 0f;
            }
        }

        private void EvaluateSightAndTorch()
        {
            Vector3 eye = transform.position + Vector3.up * 1.75f;
            Vector3 target = _playerTf.position + Vector3.up * 0.55f;
            Vector3 toPlayer = target - eye;
            float dist = toPlayer.magnitude;
            Vector3 dir = dist > 0.001f ? toPlayer / dist : Vector3.forward;

            float detMult = _director != null ? _director.DetectionMultiplier : 1f;
            float maxRange = (_playerTorchOn ? sightRangeTorchOn : sightRangeNormal) * detMult;
            if (_roomOutageActive && !_playerTorchOn)
                maxRange *= 0.65f;

            bool inAngle = Vector3.Angle(transform.forward, new Vector3(dir.x, 0f, dir.z)) <= fieldOfViewDeg * 0.5f;
            bool visible = false;

            if (dist <= closeSenseRange || (dist <= maxRange && inAngle))
            {
                if (!Physics.Linecast(eye, target, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore) ||
                    hit.transform == _playerTf || hit.transform.IsChildOf(_playerTf))
                {
                    visible = true;
                }
            }

            Blackboard.playerVisibleNow = visible;
            if (visible && !_wasVisible)
                OnPlayerSpotted?.Invoke();
            _wasVisible = visible;
            if (visible)
            {
                Blackboard.lastSeenPlayerPos = _playerTf.position;
                Blackboard.lastSeenPlayerDir = (_playerTf.position - transform.position).normalized;
                Blackboard.hasRecentlySeenPlayer = true;
                Blackboard.timeSinceLastSeen = 0f;
            }

            // Detect direct flashlight beam hitting the entity
            bool beamOnMe = false;
            if (visible && _playerTorchOn && _playerCam != null && dist <= 13f)
            {
                Vector3 toMe = (eye - _playerCam.transform.position).normalized;
                if (Vector3.Angle(_playerCam.transform.forward, toMe) <= 22f)
                    beamOnMe = true;
            }
            if (beamOnMe && !Blackboard.playerShiningTorchOnMe && torchCausesBriefHesitation && _hesitationCd <= 0f)
            {
                Blackboard.torchHesitationTimer = torchHesitationDuration;
                _hesitationCd = torchHesitationCooldown;
            }
            Blackboard.playerShiningTorchOnMe = beamOnMe;
        }

        private BTStatus CheckCanCatchPlayer(AiBlackboard bb, float dt)
        {
            if (_activeGraceTimer > 0f) return BTStatus.Failure;
            if (bb.distanceToPlayer > catchRange || !bb.playerVisibleNow || _playerTf == null)
                return BTStatus.Failure;

            // Extra torso-to-torso linecast prevents unfair kills through walls/pillars!
            Vector3 myChest = transform.position + Vector3.up * 1.25f;
            Vector3 playerChest = _playerTf.position + Vector3.up * 0.6f;
            if (Physics.Linecast(myChest, playerChest, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore) &&
                hit.transform != _playerTf && !hit.transform.IsChildOf(_playerTf))
                return BTStatus.Failure;

            return BTStatus.Success;
        }

        private BTStatus DoCatchPlayer(AiBlackboard bb, float dt)
        {
            _catchFired = true;
            if (_agent.isOnNavMesh)
                _agent.isStopped = true;
            OnPlayerCaught?.Invoke();
            return BTStatus.Success;
        }

        private BTStatus CheckTorchHesitation(AiBlackboard bb, float dt)
        {
            if (bb.torchHesitationTimer > 0f && bb.distanceToPlayer > 2.2f)
            {
                bb.torchHesitationTimer -= dt;
                return BTStatus.Success;
            }
            return BTStatus.Failure;
        }

        private BTStatus DoPauseStare(AiBlackboard bb, float dt)
        {
            if (_agent.isOnNavMesh)
                _agent.isStopped = true;
            return BTStatus.Running;
        }

        private BTStatus DoChasePlayer(AiBlackboard bb, float dt)
        {
            float mult = _director != null ? _director.SpeedMultiplier : 1f;
            if (_blackoutMode && _roomOutageActive)
                mult *= 1.15f;
            MoveToward(_playerTf.position, chaseSpeed * mult, 0.25f);
            return BTStatus.Running;
        }

        private BTStatus DoInvestigateSound(AiBlackboard bb, float dt)
        {
            float mult = _director != null ? _director.SpeedMultiplier : 1f;
            MoveToward(bb.lastHeardSoundPos, searchSpeed * mult, 0.55f);
            if (Vector3.Distance(transform.position, bb.lastHeardSoundPos) < 1.6f)
            {
                bb.timeSinceLastHeard = Mathf.Max(bb.timeSinceLastHeard, soundSearchDuration - 1.5f);
            }
            return BTStatus.Running;
        }

        private BTStatus DoSearchLastSeen(AiBlackboard bb, float dt)
        {
            float mult = _director != null ? _director.SpeedMultiplier : 1f;
            if (!bb.hasTargetPos || Vector3.Distance(transform.position, bb.currentTargetPos) < 1.7f)
            {
                Vector3 candidate = bb.lastSeenPlayerPos + new Vector3(UnityEngine.Random.Range(-6f, 6f), 0f, UnityEngine.Random.Range(-6f, 6f));
                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 5f, NavMesh.AllAreas))
                {
                    bb.currentTargetPos = hit.position;
                    bb.hasTargetPos = true;
                }
                else
                {
                    bb.currentTargetPos = bb.lastSeenPlayerPos;
                    bb.hasTargetPos = true;
                }
            }
            MoveToward(bb.currentTargetPos, searchSpeed * mult, 0.65f);
            return BTStatus.Running;
        }

        private BTStatus DoStalkPatrol(AiBlackboard bb, float dt)
        {
            if (_idleTimer > 0f)
            {
                _idleTimer -= dt;
                if (_agent.isOnNavMesh)
                    _agent.isStopped = true;
                return BTStatus.Running;
            }

            if (!bb.hasTargetPos || Vector3.Distance(transform.position, bb.currentTargetPos) < 1.8f)
            {
                if (_director != null && _director.TrySamplePointInPatrolRing(out Vector3 nextPos, 1f))
                {
                    bb.currentTargetPos = nextPos;
                    bb.hasTargetPos = true;
                    _idleTimer = UnityEngine.Random.Range(idleDurationMin, idleDurationMax);
                    return BTStatus.Running;
                }
            }

            float mult = _director != null ? _director.SpeedMultiplier : 1f;
            MoveToward(bb.currentTargetPos, patrolSpeed * mult, 0.9f);
            return BTStatus.Running;
        }

        private void MoveToward(Vector3 destination, float speed, float repathInterval)
        {
            if (!_agent.isOnNavMesh)
                return;

            _agent.isStopped = false;
            _agent.speed = speed;
            if (_repathTimer <= 0f)
            {
                _repathTimer = repathInterval;
                if (_pathCache == null) _pathCache = new NavMeshPath();
                if (NavMesh.CalculatePath(transform.position, destination, NavMesh.AllAreas, _pathCache) &&
                    _pathCache.status == NavMeshPathStatus.PathComplete)
                {
                    _agent.SetPath(_pathCache);
                }
                else
                {
                    // Never push nose straight into a wall for an unreachable/partial goal!
                    if (NavMesh.SamplePosition(destination, out NavMeshHit hit, 5.0f, NavMesh.AllAreas) &&
                        NavMesh.CalculatePath(transform.position, hit.position, NavMesh.AllAreas, _pathCache) &&
                        _pathCache.status == NavMeshPathStatus.PathComplete)
                    {
                        _agent.SetPath(_pathCache);
                    }
                    else
                    {
                        Blackboard.hasTargetPos = false;
                        Blackboard.hasRecentlyHeardSound = false;
                    }
                }
            }
        }

        private void UpdateFacingAndEerieSway(float dt)
        {
            Vector3 desired = _agent.desiredVelocity;
            desired.y = 0f;
            if (desired.sqrMagnitude > 0.04f)
            {
                Quaternion targetRot = Quaternion.LookRotation(desired.normalized);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-turnSpeed * dt));
            }
            else if (Blackboard.playerVisibleNow && _playerTf != null)
            {
                Vector3 toP = _playerTf.position - transform.position;
                toP.y = 0f;
                if (toP.sqrMagnitude > 0.01f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(toP.normalized);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-turnSpeed * 1.4f * dt));
                }
            }

            float speedRatio = (_agent != null && _agent.isOnNavMesh) ? Mathf.Clamp01(_agent.velocity.magnitude / Mathf.Max(0.5f, patrolSpeed)) : 0f;
            float animRate = Blackboard.playerVisibleNow ? 8.2f : (speedRatio > 0.1f ? 4.4f : 1.4f);
            _swayPhase += dt * animRate;

            if (torsoPivot != null)
            {
                // Uncanny crooked stop-motion lean + jerky breathing twitch (additive over bone rest pose!)
                float leanFwd = isFullModelGlb ? (Blackboard.playerVisibleNow ? 6f : 2.5f) : (Blackboard.playerVisibleNow ? 18f : 11f);
                float lunge = Mathf.Sin(_swayPhase * 2.0f) * (speedRatio * (isFullModelGlb ? 3.5f : 4.5f));
                float tilt = Mathf.Sin(_swayPhase * 0.9f) * (isFullModelGlb ? (Blackboard.playerShiningTorchOnMe ? 5f : 3f) : (Blackboard.playerShiningTorchOnMe ? 9f : 5.5f));
                torsoPivot.localRotation = _torsoRestRot * Quaternion.Euler(leanFwd + lunge, 0f, tilt);
            }

            if (legLPivot != null && legRPivot != null)
            {
                float stride = speedRatio * (isFullModelGlb ? 14f : 24f);
                legLPivot.localRotation = _legLRestRot * Quaternion.Euler(Mathf.Sin(_swayPhase) * stride, 0f, isFullModelGlb ? 0f : -4f);
                legRPivot.localRotation = _legRRestRot * Quaternion.Euler(-Mathf.Sin(_swayPhase) * stride * 0.85f, 0f, isFullModelGlb ? 0f : 5f);
            }

            if (armLPivot != null && armRPivot != null)
            {
                float swing = speedRatio * (isFullModelGlb ? 8f : 18f) + (Blackboard.playerVisibleNow ? 6f : 0f);
                armLPivot.localRotation = _armLRestRot * Quaternion.Euler(-Mathf.Sin(_swayPhase) * swing, 0f, Mathf.Cos(_swayPhase * 1.7f) * (isFullModelGlb ? 4f : 6f));
                armRPivot.localRotation = _armRRestRot * Quaternion.Euler(Mathf.Sin(_swayPhase) * swing * 0.9f, 0f, -Mathf.Cos(_swayPhase * 1.3f) * (isFullModelGlb ? 4f : 6f));
            }

            if (headPivot != null)
            {
                if (isFullModelGlb)
                {
                    float sway = Mathf.Sin(_swayPhase * 0.95f) * (Blackboard.playerVisibleNow ? 6.5f : 3.0f);
                    float twitch = Blackboard.playerShiningTorchOnMe ? Mathf.Sin(_swayPhase * 7.0f) * 10f : 0f;
                    headPivot.localRotation = _headRestRot * Quaternion.Euler(Mathf.Cos(_swayPhase * 0.7f) * 3.0f, sway, twitch + Mathf.Cos(_swayPhase * 1.1f) * 2.5f);
                }
                else
                {
                    float twitch = Blackboard.playerShiningTorchOnMe
                        ? Mathf.Sin(_swayPhase * 6.5f) * 14f
                        : Mathf.Sin(_swayPhase * 1.3f) * (Blackboard.playerVisibleNow ? 9f : 5f);
                    headPivot.localRotation = _headRestRot * Quaternion.Euler(Mathf.Cos(_swayPhase * 0.7f) * 4.5f, twitch * 0.6f, twitch);
                }
            }
        }
    }
}
