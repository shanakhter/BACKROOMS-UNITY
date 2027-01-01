using System;
using System.Collections.Generic;
using Backrooms.Core.Math;
using UnityEngine;
using UnityEngine.AI;

namespace Backrooms.Runtime.AI
{
    /// <summary>
    /// Dynamic human-like Backrooms Stalker & Mimic AI (Phase 5 / T-109):
    /// - Variable speed curve: Lurk (1.4-1.9) -> Investigate (2.2-2.7) -> Chase Lunge (4.25 m/s burst!)
    ///   -> Sustained Pursuit (3.35 m/s) -> Fatigue/Corner Check (2.55 m/s) -> Give Up & Retreat!
    /// - True stealth & hiding window: crouching + torch OFF slashes sight & hearing drastically;
    ///   breaking LOS around a corner triggers realistic left/right sweep scan & alcove check instead
    ///   of magically tracking players through walls.
    /// - Multi-player squad targeting + host-driven MIMIC lure state (triggers muffled teammate voice clips).
    /// - Smooth, ominous slow head motion (zero frantic bobbing) over real bone rest poses.
    /// - Zero per-frame heap allocations, strict PathComplete validation, automatic unstuck recovery.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public sealed class UnlistedEntityAI : MonoBehaviour
    {
        public event Action OnPlayerCaught;
        public event Action<Transform> OnSquadPlayerCaught;
        public event Action OnPlayerSpotted;
        public event Action<Vector3, Transform> OnMimicLureTriggered;
        public event Action OnEntityRecoiled;

        [Header("Detection Tuning (Crouch + Torch OFF = Stealth!)")]
        public float sightRangeNormal = 17f;
        public float sightRangeTorchOn = 27f;
        public float sightRangeCrouchStealth = 9.5f;
        public float closeSenseRange = 3.2f;
        public float fieldOfViewDeg = 120f;
        public float catchRange = 1.35f;
        public float sightCheckInterval = 0.18f;

        [Header("Dynamic Human-Like Speeds (m/s)")]
        public float lurkSpeed = 1.55f;
        public float patrolSpeed = 1.95f;
        public float searchSpeed = 2.45f;
        public float chaseLungeSpeed = 4.25f;   // 0..3.5s terrifying lunge burst!
        public float chaseSustainSpeed = 3.35f; // 3.5..9s player sprint (4.8m/s) can outrun & hide!
        public float chaseFatigueSpeed = 2.55f; // >9s tired heavy search!
        public float turnSpeed = 4.5f;

        [Header("Search, Sweep Scan & Give-Up Timers")]
        public float searchDuration = 7.0f;
        public float soundSearchDuration = 5.0f;
        public float sweepPauseDuration = 2.0f;
        public float giveUpCooldownSeconds = 6.5f;
        public float idleDurationMin = 1.8f;
        public float idleDurationMax = 4.8f;

        [Header("Backrooms Signature Traits")]
        public bool torchCausesBriefHesitation = true;
        public float torchHesitationDuration = 0.65f;
        public float torchHesitationCooldown = 11.0f;
        public float peekHesitationMin = 0.75f;
        public float peekHesitationMax = 1.35f;
        public float peekCooldownSeconds = 10.0f;
        public float multiBeamHoldThreshold = 0.25f;
        public float recoilDurationSeconds = 1.65f;
        public float recoilStaggerDuration = 0.45f;
        public float recoilRetreatSpeed = 3.2f;
        public float recoilCooldownSeconds = 14.0f;
        public float recoilGiveUpSeconds = 4.5f;
        public float recoilMaxBeamDistance = 16.0f;
        public float recoilMaxHalfAngleDeg = 22.0f;
        public bool mimicModeEnabled;
        public bool isCoopMatch;
        public bool isNetworkReplica;
        public float mimicLureCooldown = 24f;
        public float mimicAmbushRange = 5.5f;

        [Header("Visual Rig")]
        public Transform headPivot;
        public Transform torsoPivot;
        public Transform legLPivot;
        public Transform legRPivot;
        public Transform armLPivot;
        public Transform armRPivot;
        public bool isFullModelGlb;

        public AiBlackboard Blackboard { get; } = new AiBlackboard();
        public Transform ActiveTarget { get; private set; }
        public float CurrentHorizontalSpeed => (_agent != null && _agent.enabled && _agent.isOnNavMesh) ? _agent.velocity.magnitude : 0f;
        public bool IsChasingVisible => Blackboard.playerVisibleNow;

        private NavMeshAgent _agent;
        private UnlistedHorrorDirector _director;
        private Transform _playerTf;
        private Camera _playerCam;
        private readonly List<Transform> _squadTargets = new List<Transform>(6);
        private readonly List<bool> _squadTorchOn = new List<bool>(6);
        private readonly List<bool> _squadCrouching = new List<bool>(6);
        private readonly List<Vector3> _squadAimOrigins = new List<Vector3>(6);
        private readonly List<Vector3> _squadAimForwards = new List<Vector3>(6);
        private readonly List<BeamSample> _beamScratch = new List<BeamSample>(6);
        private BTNode _tree;
        private NavMeshPath _pathCache;
        private readonly RaycastHit[] _losBuf = new RaycastHit[8];

        private bool _blackoutMode;
        private bool _roomOutageActive;
        private bool _playerTorchOn = true;
        private bool _playerCrouching;
        private float _sightTimer;
        private float _repathTimer;
        private float _idleTimer;
        private float _hesitationCd;
        private float _peekHesitationTimer;
        private float _peekCooldown;
        private float _multiBeamHoldTimer;
        private float _recoilTimer;
        private float _recoilCd;
        private Vector3 _recoilTargetPos;
        private bool _hasRecoilTarget;
        private float _chaseElapsed;
        private float _sweepTimer;
        private float _giveUpCd;
        private float _mimicCd = 14f;
        private float _mimicWaitTimer;
        private bool _mimicAmbushArmed;
        private bool _catchFired;
        private bool _wasVisible;
        private bool _replicaHasPose;
        private float _stridePhase;
        private float _headBreathPhase;
        private float _activeGraceTimer;
        private float _progressTimer;
        private float _totalStuckTimer;
        private Vector3 _lastProgressPos;
        private int _searchWaypointsChecked;
        private bool _needsSweepAtLastSeen;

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
            _agent.stoppingDistance = 0.65f;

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

            BTSequence recoilSeq = new BTSequence(
                new BTAction(CheckMultiBeamRecoil),
                new BTAction(DoBeamRecoilRetreat));

            BTSequence peekSeq = new BTSequence(
                new BTAction(CheckCornerPeekHesitation),
                new BTAction(DoCornerPeekStare));

            BTSequence hesitateSeq = new BTSequence(
                new BTAction(CheckTorchHesitation),
                new BTAction(DoPauseStare));

            BTSequence chaseSeq = new BTSequence(
                new BTAction((bb, dt) => bb.playerVisibleNow && _giveUpCd <= 0f ? BTStatus.Success : BTStatus.Failure),
                new BTAction(DoDynamicChasePlayer));

            BTSequence sweepSeq = new BTSequence(
                new BTAction((bb, dt) => _sweepTimer > 0f ? BTStatus.Success : BTStatus.Failure),
                new BTAction(DoSweepScan));

            BTSequence soundSeq = new BTSequence(
                new BTAction((bb, dt) => bb.hasRecentlyHeardSound && _giveUpCd <= 0f ? BTStatus.Success : BTStatus.Failure),
                new BTAction(DoInvestigateSound));

            BTSequence searchSeenSeq = new BTSequence(
                new BTAction((bb, dt) => bb.hasRecentlySeenPlayer && _giveUpCd <= 0f ? BTStatus.Success : BTStatus.Failure),
                new BTAction(DoSearchLastSeen));

            BTSequence mimicSeq = new BTSequence(
                new BTAction(CheckShouldMimicLure),
                new BTAction(DoMimicLureAmbush));

            BTAction patrolAct = new BTAction(DoStalkPatrol);

            _tree = new BTSelector(catchSeq, recoilSeq, peekSeq, hesitateSeq, chaseSeq, sweepSeq, soundSeq, searchSeenSeq, mimicSeq, patrolAct);
        }

        public void SetTargets(UnlistedHorrorDirector director, Transform player, Camera cam, bool blackoutMode)
        {
            _director = director;
            _playerTf = player;
            ActiveTarget = player;
            _playerCam = cam;
            _blackoutMode = blackoutMode;
            _roomOutageActive = false;
            _catchFired = false;
            _squadTargets.Clear();
            _squadTorchOn.Clear();
            _squadCrouching.Clear();
            _squadAimOrigins.Clear();
            _squadAimForwards.Clear();
            if (player != null) _squadTargets.Add(player);
        }

        public void SetSquadTargets(
            IReadOnlyList<Transform> alivePlayers,
            IReadOnlyList<bool> torchStates = null,
            IReadOnlyList<bool> crouchStates = null,
            IReadOnlyList<Vector3> aimOrigins = null,
            IReadOnlyList<Vector3> aimForwards = null)
        {
            _squadTargets.Clear();
            _squadTorchOn.Clear();
            _squadCrouching.Clear();
            _squadAimOrigins.Clear();
            _squadAimForwards.Clear();
            if (alivePlayers == null) return;
            for (int i = 0; i < alivePlayers.Count && i < 6; i++)
            {
                Transform target = alivePlayers[i];
                if (target == null) continue;
                _squadTargets.Add(target);
                _squadTorchOn.Add(torchStates != null && i < torchStates.Count ? torchStates[i] : true);
                _squadCrouching.Add(crouchStates != null && i < crouchStates.Count ? crouchStates[i] : false);

                Vector3 defaultOrigin = (target == _playerTf && _playerCam != null)
                    ? _playerCam.transform.position
                    : target.position + Vector3.up * 0.65f;
                Vector3 defaultForward = (target == _playerTf && _playerCam != null)
                    ? _playerCam.transform.forward
                    : target.forward;

                _squadAimOrigins.Add(aimOrigins != null && i < aimOrigins.Count ? aimOrigins[i] : defaultOrigin);
                _squadAimForwards.Add(aimForwards != null && i < aimForwards.Count ? aimForwards[i] : defaultForward);
            }
            if (_squadTargets.Count == 0)
            {
                ActiveTarget = null;
                Blackboard.playerVisibleNow = false;
                Blackboard.hasRecentlySeenPlayer = false;
            }
            else if (ActiveTarget == null || !_squadTargets.Contains(ActiveTarget))
            {
                ActiveTarget = _squadTargets[0];
                Blackboard.playerVisibleNow = false;
            }
        }

        public void SetMimicMode(bool enabled)
        {
            mimicModeEnabled = enabled;
            _mimicCd = enabled ? 12f : 999f;
            _mimicAmbushArmed = false;
        }

        public void SetPlayerStealthState(bool torchOn, bool crouching)
        {
            _playerTorchOn = torchOn;
            _playerCrouching = crouching;
        }

        public void ActivateAt(Vector3 worldPos)
        {
            Blackboard.Reset();
            _tree?.Reset();
            _catchFired = false;
            _wasVisible = false;
            _idleTimer = 0f;
            _repathTimer = 0f;
            _hesitationCd = 0f;
            _peekHesitationTimer = 0f;
            _peekCooldown = 0f;
            _multiBeamHoldTimer = 0f;
            _recoilTimer = 0f;
            _recoilCd = 0f;
            _hasRecoilTarget = false;
            _chaseElapsed = 0f;
            _sweepTimer = 0f;
            _giveUpCd = 0f;
            _mimicWaitTimer = 0f;
            _mimicAmbushArmed = false;
            _searchWaypointsChecked = 0;
            _needsSweepAtLastSeen = false;
            _progressTimer = 0f;
            _totalStuckTimer = 0f;
            _activeGraceTimer = 4.0f;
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
            _mimicAmbushArmed = false;
        }

        public void Deactivate()
        {
            Blackboard.Reset();
            _catchFired = false;
            _wasVisible = false;
            _peekHesitationTimer = 0f;
            _peekCooldown = 0f;
            _multiBeamHoldTimer = 0f;
            _recoilTimer = 0f;
            _recoilCd = 0f;
            _hasRecoilTarget = false;
            _mimicAmbushArmed = false;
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

        public void SetPlayerTorchActive(bool on) => _playerTorchOn = on;
        public void SetRoomOutageActive(bool outage) => _roomOutageActive = outage;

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
            if (isNetworkReplica || _agent == null || _catchFired)
                return;
            if (ActiveTarget == null)
            {
                if (!isCoopMatch && _playerTf != null) ActiveTarget = _playerTf;
                else if (_squadTargets.Count > 0) ActiveTarget = _squadTargets[0];
                else return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f)
                return;

            Blackboard.timeSinceLastSeen += dt;
            Blackboard.timeSinceLastHeard += dt;
            if (_activeGraceTimer > 0f) _activeGraceTimer -= dt;
            if (_hesitationCd > 0f) _hesitationCd = Mathf.Max(0f, _hesitationCd - dt);
            if (_peekCooldown > 0f) _peekCooldown = Mathf.Max(0f, _peekCooldown - dt);
            if (_recoilCd > 0f) _recoilCd = Mathf.Max(0f, _recoilCd - dt);
            if (_repathTimer > 0f) _repathTimer -= dt;
            if (_giveUpCd > 0f) _giveUpCd = Mathf.Max(0f, _giveUpCd - dt);
            if (_mimicCd > 0f) _mimicCd = Mathf.Max(0f, _mimicCd - dt);

            if (Blackboard.timeSinceLastSeen > searchDuration)
            {
                Blackboard.hasRecentlySeenPlayer = false;
                _searchWaypointsChecked = 0;
            }
            if (Blackboard.timeSinceLastHeard > soundSearchDuration)
                Blackboard.hasRecentlyHeardSound = false;

            if (Blackboard.playerVisibleNow)
                _chaseElapsed += dt;
            else
                _chaseElapsed = Mathf.Max(0f, _chaseElapsed - dt * 1.6f);

            Vector3 ad = ActiveTarget.position - transform.position;
            Blackboard.distanceToPlayer = Mathf.Sqrt(ad.x * ad.x + ad.z * ad.z); // True horizontal XZ distance!

            _sightTimer += dt;
            if (_sightTimer >= sightCheckInterval)
            {
                _sightTimer = 0f;
                EvaluateSightAcrossSquad();
            }

            if (_peekHesitationTimer > 0f && (Blackboard.distanceToPlayer < 3.5f || !Blackboard.playerVisibleNow))
                _peekHesitationTimer = 0f;

            _tree?.Tick(Blackboard, dt);
            CheckAndRecoverIfStuck(dt);
            UpdateFacingAndOminousMotion(dt);
        }

        private void EvaluateSightAcrossSquad()
        {
            Vector3 eye = transform.position + Vector3.up * 2.1f;
            float detMult = _director != null ? _director.DetectionMultiplier : 1f;

            Transform bestVisible = null;
            float bestDist = float.MaxValue;

            int count = isCoopMatch ? _squadTargets.Count : (_squadTargets.Count > 0 ? _squadTargets.Count : 1);
            for (int i = 0; i < count; i++)
            {
                Transform cand = _squadTargets.Count > 0 ? _squadTargets[i] : _playerTf;
                if (cand == null) continue;

                // Per-player stealth in co-op (never leak Host's torch/crouch onto teammates!)
                bool candTorch = (i < _squadTorchOn.Count) ? _squadTorchOn[i] : _playerTorchOn;
                bool candCrouch = (i < _squadCrouching.Count) ? _squadCrouching[i] : _playerCrouching;

                float maxRange = (candTorch ? sightRangeTorchOn : (candCrouch ? sightRangeCrouchStealth : sightRangeNormal)) * detMult;
                if (_roomOutageActive && !candTorch)
                    maxRange *= 0.65f;

                Vector3 target = cand.position + Vector3.up * 0.55f;
                Vector3 toPlayer = target - eye;
                float flatDist = Mathf.Sqrt(toPlayer.x * toPlayer.x + toPlayer.z * toPlayer.z);
                float dist = toPlayer.magnitude;
                Vector3 dir = dist > 0.001f ? toPlayer / dist : Vector3.forward;

                float effClose = candCrouch && !candTorch ? 2.2f : closeSenseRange;
                bool inAngle = Vector3.Angle(transform.forward, new Vector3(dir.x, 0f, dir.z)) <= fieldOfViewDeg * 0.5f;

                if (flatDist <= effClose || (flatDist <= maxRange && inAngle))
                {
                    if (HasClearLineOfSight(eye, target, cand))
                    {
                        if (flatDist < bestDist)
                        {
                            bestDist = flatDist;
                            bestVisible = cand;
                        }
                    }
                }
            }

            bool visible = bestVisible != null;
            if (visible)
            {
                ActiveTarget = bestVisible;
                Blackboard.distanceToPlayer = bestDist;
                _needsSweepAtLastSeen = true;
                _mimicAmbushArmed = false;
            }
            else if (_wasVisible && _needsSweepAtLastSeen)
            {
                // Player just broke LOS! Sprint to corner & do realistic head sweep scan instead of cheating!
                _needsSweepAtLastSeen = false;
                _searchWaypointsChecked = 0;
            }

            Blackboard.playerVisibleNow = visible;
            if (visible && !_wasVisible)
            {
                OnPlayerSpotted?.Invoke();
                if (bestDist >= 4.2f && _chaseElapsed < 0.25f && _peekCooldown <= 0f && _giveUpCd <= 0f && _recoilTimer <= 0f)
                {
                    _peekHesitationTimer = UnityEngine.Random.Range(peekHesitationMin, peekHesitationMax);
                    _peekCooldown = peekCooldownSeconds;
                }
            }
            _wasVisible = visible;

            if (visible && ActiveTarget != null && _recoilTimer <= 0f && _giveUpCd <= 0f)
            {
                Blackboard.lastSeenPlayerPos = ActiveTarget.position;
                Blackboard.lastSeenPlayerDir = (ActiveTarget.position - transform.position).normalized;
                Blackboard.hasRecentlySeenPlayer = true;
                Blackboard.timeSinceLastSeen = 0f;
            }

            // Detect flashlight beams hitting the entity across the whole squad (with single-player fallback)
            _beamScratch.Clear();
            for (int i = 0; i < count; i++)
            {
                Transform cand = _squadTargets.Count > 0 ? _squadTargets[i] : _playerTf;
                if (cand == null) continue;

                bool candTorch = (i < _squadTorchOn.Count) ? _squadTorchOn[i] : _playerTorchOn;
                if (!candTorch) continue;

                Vector3 beamOrigin;
                Vector3 beamForward;
                if (cand == _playerTf && _playerCam != null)
                {
                    beamOrigin = _playerCam.transform.position;
                    beamForward = _playerCam.transform.forward;
                }
                else if (i < _squadAimOrigins.Count && i < _squadAimForwards.Count)
                {
                    beamOrigin = _squadAimOrigins[i];
                    beamForward = _squadAimForwards[i];
                }
                else
                {
                    beamOrigin = cand.position + Vector3.up * 0.65f;
                    beamForward = cand.forward;
                }

                float bx = eye.x - beamOrigin.x;
                float bz = eye.z - beamOrigin.z;
                float beamFlatDist = Mathf.Sqrt(bx * bx + bz * bz);
                if (beamFlatDist <= recoilMaxBeamDistance && HasClearLineOfSight(beamOrigin, eye, cand))
                {
                    _beamScratch.Add(new BeamSample
                    {
                        Origin = beamOrigin,
                        Forward = beamForward,
                        TorchOn = true
                    });
                }
            }

            int beamCount = FlashlightBeamEvaluator.CountFocusedBeams(_beamScratch, eye, recoilMaxBeamDistance, recoilMaxHalfAngleDeg);
            if (beamCount >= 2 && _recoilCd <= 0f)
            {
                _multiBeamHoldTimer += sightCheckInterval;
                if (_multiBeamHoldTimer >= multiBeamHoldThreshold)
                {
                    TriggerMultiBeamRecoil(eye);
                }
            }
            else
            {
                _multiBeamHoldTimer = Mathf.Max(0f, _multiBeamHoldTimer - sightCheckInterval * 0.5f);
            }

            bool beamOnMe = beamCount >= 1;
            if (beamCount == 1 && !Blackboard.playerShiningTorchOnMe && torchCausesBriefHesitation && _hesitationCd <= 0f && _recoilTimer <= 0f)
            {
                Blackboard.torchHesitationTimer = torchHesitationDuration;
                _hesitationCd = torchHesitationCooldown;
            }
            Blackboard.playerShiningTorchOnMe = beamOnMe;
        }

        private void TriggerMultiBeamRecoil(Vector3 eyePos)
        {
            _recoilTimer = recoilDurationSeconds;
            _recoilCd = recoilCooldownSeconds;
            _giveUpCd = recoilGiveUpSeconds;
            _peekHesitationTimer = 0f;
            _multiBeamHoldTimer = 0f;
            _sweepTimer = 0f;
            _idleTimer = 0f;
            _searchWaypointsChecked = 0;
            Blackboard.torchHesitationTimer = 0f;
            Blackboard.hasRecentlySeenPlayer = false;
            Blackboard.hasRecentlyHeardSound = false;
            Blackboard.hasTargetPos = false;

            Vector3 avgOrigin = Vector3.zero;
            int focusedCount = 0;
            float minDot = Mathf.Cos(Mathf.Min(recoilMaxHalfAngleDeg, 180f) * Mathf.Deg2Rad);
            float maxDistSqr = recoilMaxBeamDistance * recoilMaxBeamDistance;

            for (int i = 0; i < _beamScratch.Count; i++)
            {
                BeamSample s = _beamScratch[i];
                if (!s.TorchOn) continue;
                Vector3 toEntity = eyePos - s.Origin;
                float distSqr = toEntity.sqrMagnitude;
                if (distSqr <= 1e-8f || distSqr > maxDistSqr) continue;
                float fwdSqr = s.Forward.sqrMagnitude;
                if (fwdSqr <= 1e-8f) continue;
                if (Vector3.Dot(s.Forward / Mathf.Sqrt(fwdSqr), toEntity / Mathf.Sqrt(distSqr)) >= minDot)
                {
                    avgOrigin += s.Origin;
                    focusedCount++;
                }
            }

            if (focusedCount > 0)
                avgOrigin /= focusedCount;
            else
                avgOrigin = ActiveTarget != null ? ActiveTarget.position : transform.position + transform.forward;

            Vector3 awayDirXZ = transform.position - avgOrigin;
            awayDirXZ.y = 0f;
            if (awayDirXZ.sqrMagnitude < 0.0001f)
                awayDirXZ = -transform.forward;
            awayDirXZ.y = 0f;
            awayDirXZ = awayDirXZ.sqrMagnitude > 0.0001f ? awayDirXZ.normalized : -Vector3.forward;

            _hasRecoilTarget = false;
            Vector3 directCandidate = transform.position + awayDirXZ * 14f;
            if (_pathCache == null) _pathCache = new NavMeshPath();
            if (NavMesh.SamplePosition(directCandidate, out NavMeshHit hit, 5f, NavMesh.AllAreas) &&
                NavMesh.CalculatePath(transform.position, hit.position, NavMesh.AllAreas, _pathCache) &&
                _pathCache.status == NavMeshPathStatus.PathComplete)
            {
                _recoilTargetPos = hit.position;
                _hasRecoilTarget = true;
            }
            else if (_director != null && _director.TryFindOutOfSightNavPoint(18f, 30f, out Vector3 fallbackPos))
            {
                _recoilTargetPos = fallbackPos;
                _hasRecoilTarget = true;
            }

            if (_hasRecoilTarget)
            {
                Blackboard.currentTargetPos = _recoilTargetPos;
                Blackboard.hasTargetPos = true;
            }

            OnEntityRecoiled?.Invoke();
        }

        private bool HasClearLineOfSight(Vector3 from, Vector3 to, Transform target)
        {
            Vector3 delta = to - from;
            float dist = delta.magnitude;
            if (dist < 0.05f) return true;
            int hits = Physics.RaycastNonAlloc(from, delta / dist, _losBuf, dist, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                Collider col = _losBuf[i].collider;
                if (col == null) continue;
                // CRITICAL CO-OP FIX: NEVER let any player's CharacterController capsule block LOS or catch
                // against NetworkedHazmatRig (which has no collider of its own)!
                if (col is CharacterController) continue;
                Transform ht = col.transform;
                if (ht == transform || ht.IsChildOf(transform)) continue;
                if (target != null && (ht == target || ht.IsChildOf(target))) continue;
                return false;
            }
            return true;
        }

        private BTStatus CheckCanCatchPlayer(AiBlackboard bb, float dt)
        {
            if (_activeGraceTimer > 0f || _giveUpCd > 0f) return BTStatus.Failure;
            if (ActiveTarget == null)
                return BTStatus.Failure;

            // Strict horizontal XZ catch check (monster y=0 vs player y=1 no longer inflates distance!)
            float dx = ActiveTarget.position.x - transform.position.x;
            float dz = ActiveTarget.position.z - transform.position.z;
            float effCatch = Mathf.Max(catchRange, 1.65f);
            if ((dx * dx + dz * dz) > effCatch * effCatch)
                return BTStatus.Failure;

            Vector3 myChest = transform.position + Vector3.up * 1.45f;
            Vector3 playerChest = ActiveTarget.position + Vector3.up * 0.6f;
            if (!HasClearLineOfSight(myChest, playerChest, ActiveTarget))
                return BTStatus.Failure;

            return BTStatus.Success;
        }

        private BTStatus DoCatchPlayer(AiBlackboard bb, float dt)
        {
            if (_agent.isOnNavMesh) _agent.isStopped = true;

            if (isCoopMatch)
            {
                // CRITICAL CO-OP FIX: NEVER invoke local OnPlayerCaught on Host when a remote Client is caught!
                // Short 0.85s grace (no 3.5s give-up lockout!) so remaining survivors stay lethal targets!
                Transform caughtTarget = ActiveTarget;
                Blackboard.playerVisibleNow = false;
                Blackboard.hasRecentlySeenPlayer = false;
                ActiveTarget = null;
                _activeGraceTimer = 0.85f;
                _giveUpCd = 0f;
                OnSquadPlayerCaught?.Invoke(caughtTarget);
                return BTStatus.Success;
            }

            // Single-player: end run immediately
            _catchFired = true;
            OnSquadPlayerCaught?.Invoke(ActiveTarget);
            OnPlayerCaught?.Invoke();
            return BTStatus.Success;
        }

        private BTStatus CheckMultiBeamRecoil(AiBlackboard bb, float dt)
        {
            if (_recoilTimer > 0f)
            {
                _recoilTimer = Mathf.Max(0f, _recoilTimer - dt);
                return BTStatus.Success;
            }
            return BTStatus.Failure;
        }

        private BTStatus DoBeamRecoilRetreat(AiBlackboard bb, float dt)
        {
            float elapsed = recoilDurationSeconds - _recoilTimer;
            if (elapsed < recoilStaggerDuration || !_hasRecoilTarget)
            {
                if (_agent.isOnNavMesh) _agent.isStopped = true;
                return BTStatus.Running;
            }

            MoveToward(_recoilTargetPos, recoilRetreatSpeed, 0.35f);
            return BTStatus.Running;
        }

        private BTStatus CheckCornerPeekHesitation(AiBlackboard bb, float dt)
        {
            if (_peekHesitationTimer > 0f)
            {
                if (bb.distanceToPlayer < 3.5f || !bb.playerVisibleNow)
                {
                    _peekHesitationTimer = 0f;
                    return BTStatus.Failure;
                }
                _peekHesitationTimer = Mathf.Max(0f, _peekHesitationTimer - dt);
                return BTStatus.Success;
            }
            return BTStatus.Failure;
        }

        private BTStatus DoCornerPeekStare(AiBlackboard bb, float dt)
        {
            if (_agent.isOnNavMesh) _agent.isStopped = true;
            return BTStatus.Running;
        }

        private BTStatus CheckTorchHesitation(AiBlackboard bb, float dt)
        {
            if (bb.torchHesitationTimer > 0f && bb.distanceToPlayer > 2.4f)
            {
                bb.torchHesitationTimer -= dt;
                return BTStatus.Success;
            }
            return BTStatus.Failure;
        }

        private BTStatus DoPauseStare(AiBlackboard bb, float dt)
        {
            if (_agent.isOnNavMesh) _agent.isStopped = true;
            return BTStatus.Running;
        }

        private BTStatus DoDynamicChasePlayer(AiBlackboard bb, float dt)
        {
            if (ActiveTarget == null) return BTStatus.Failure;
            // Human-like variable speed: brief burst lunge -> steady run -> tired drop!
            float baseSpeed;
            if (_chaseElapsed < 3.4f)
                baseSpeed = chaseLungeSpeed;
            else if (_chaseElapsed < 9.0f)
                baseSpeed = Mathf.Lerp(chaseLungeSpeed, chaseSustainSpeed, (_chaseElapsed - 3.4f) / 5.6f);
            else
                baseSpeed = chaseFatigueSpeed;

            float mult = _director != null ? _director.SpeedMultiplier : 1f;
            if (_blackoutMode && _roomOutageActive) mult *= 1.08f;
            float finalSpeed = Mathf.Clamp(baseSpeed * mult, 2.0f, 4.45f); // Always escapable by sprint (4.8m/s)!
            MoveToward(ActiveTarget.position, finalSpeed, 0.22f);
            return BTStatus.Running;
        }

        private BTStatus DoSweepScan(AiBlackboard bb, float dt)
        {
            _sweepTimer -= dt;
            if (_agent.isOnNavMesh) _agent.isStopped = true;
            // Slow ominous left-right gaze scan searching for hiding player
            float scanYaw = Mathf.Sin(_sweepTimer * 2.1f) * 32f * dt;
            transform.Rotate(0f, scanYaw, 0f);
            return BTStatus.Running;
        }

        private static float FlatDistSq(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz;
        }

        private BTStatus DoInvestigateSound(AiBlackboard bb, float dt)
        {
            float mult = _director != null ? _director.SpeedMultiplier : 1f;
            MoveToward(bb.lastHeardSoundPos, searchSpeed * mult, 0.55f);
            if (FlatDistSq(transform.position, bb.lastHeardSoundPos) < 1.8f * 1.8f)
            {
                _sweepTimer = sweepPauseDuration * 0.85f;
                bb.hasRecentlyHeardSound = false;
            }
            return BTStatus.Running;
        }

        private BTStatus DoSearchLastSeen(AiBlackboard bb, float dt)
        {
            float mult = _director != null ? _director.SpeedMultiplier : 1f;
            if (!bb.hasTargetPos || FlatDistSq(transform.position, bb.currentTargetPos) < 1.9f * 1.9f)
            {
                if (_searchWaypointsChecked == 0)
                {
                    bb.currentTargetPos = bb.lastSeenPlayerPos;
                    bb.hasTargetPos = true;
                    _searchWaypointsChecked = 1;
                }
                else if (_searchWaypointsChecked <= 2)
                {
                    _sweepTimer = sweepPauseDuration;
                    _searchWaypointsChecked++;
                    Vector3 candidate = bb.lastSeenPlayerPos + new Vector3(UnityEngine.Random.Range(-7.5f, 7.5f), 0f, UnityEngine.Random.Range(-7.5f, 7.5f));
                    if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 5f, NavMesh.AllAreas))
                    {
                        bb.currentTargetPos = hit.position;
                        bb.hasTargetPos = true;
                    }
                    else
                    {
                        bb.hasTargetPos = false;
                    }
                }
                else
                {
                    // Realistic give-up & retreat: reward smart hiding behind pillars/dark corners!
                    bb.hasRecentlySeenPlayer = false;
                    bb.hasTargetPos = false;
                    _searchWaypointsChecked = 0;
                    _giveUpCd = giveUpCooldownSeconds;
                    if (_director != null && _director.TryFindOutOfSightNavPoint(22f, 38f, out Vector3 retreatPos))
                    {
                        bb.currentTargetPos = retreatPos;
                        bb.hasTargetPos = true;
                    }
                    return BTStatus.Failure;
                }
            }

            MoveToward(bb.currentTargetPos, searchSpeed * mult, 0.60f);
            return BTStatus.Running;
        }

        private BTStatus CheckShouldMimicLure(AiBlackboard bb, float dt)
        {
            if (!mimicModeEnabled || _giveUpCd > 0f) return BTStatus.Failure;
            if (_mimicAmbushArmed) return BTStatus.Success;
            if (_mimicCd > 0f || bb.playerVisibleNow || ActiveTarget == null) return BTStatus.Failure;
            return (bb.distanceToPlayer >= 10f && bb.distanceToPlayer <= 26f) ? BTStatus.Success : BTStatus.Failure;
        }

        private BTStatus DoMimicLureAmbush(AiBlackboard bb, float dt)
        {
            if (!_mimicAmbushArmed)
            {
                _mimicAmbushArmed = true;
                _mimicCd = mimicLureCooldown;
                _mimicWaitTimer = 9.0f;
                if (_agent.isOnNavMesh) _agent.isStopped = true;
                OnMimicLureTriggered?.Invoke(transform.position, ActiveTarget);
                return BTStatus.Running;
            }

            _mimicWaitTimer -= dt;
            if (_mimicWaitTimer <= 0f || bb.distanceToPlayer <= mimicAmbushRange || bb.playerShiningTorchOnMe)
            {
                _mimicAmbushArmed = false;
                if (bb.distanceToPlayer <= mimicAmbushRange || bb.playerShiningTorchOnMe)
                {
                    bb.lastSeenPlayerPos = ActiveTarget.position;
                    bb.hasRecentlySeenPlayer = true;
                    bb.timeSinceLastSeen = 0f;
                }
                return BTStatus.Failure;
            }
            if (_agent.isOnNavMesh) _agent.isStopped = true;
            return BTStatus.Running;
        }

        private BTStatus DoStalkPatrol(AiBlackboard bb, float dt)
        {
            if (_idleTimer > 0f)
            {
                _idleTimer -= dt;
                if (_agent.isOnNavMesh) _agent.isStopped = true;
                return BTStatus.Running;
            }

            if (!bb.hasTargetPos || FlatDistSq(transform.position, bb.currentTargetPos) < 2.0f * 2.0f)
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
            float sp = (_director != null && _director.Phase == UnlistedHorrorDirector.TensionPhase.Calm) ? lurkSpeed : patrolSpeed;
            MoveToward(bb.currentTargetPos, sp * mult, 0.9f);
            return BTStatus.Running;
        }

        private void MoveToward(Vector3 destination, float speed, float repathInterval)
        {
            if (!_agent.isOnNavMesh) return;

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
                else if (NavMesh.SamplePosition(destination, out NavMeshHit hit, 5.0f, NavMesh.AllAreas) &&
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

        private void CheckAndRecoverIfStuck(float dt)
        {
            if (_agent == null || !_agent.isOnNavMesh || _agent.isStopped)
            {
                _progressTimer = 0f;
                return;
            }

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

        private void UpdateFacingAndOminousMotion(float dt)
        {
            bool isPeeking = _peekHesitationTimer > 0f;
            bool isRecoiling = _recoilTimer > 0f;

            Vector3 desired = _agent.desiredVelocity;
            desired.y = 0f;
            if (desired.sqrMagnitude > 0.04f)
            {
                Quaternion targetRot = Quaternion.LookRotation(desired.normalized);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-turnSpeed * dt));
            }
            else if ((isPeeking || isRecoiling || Blackboard.playerVisibleNow) && ActiveTarget != null)
            {
                Vector3 toP = ActiveTarget.position - transform.position;
                toP.y = 0f;
                if (toP.sqrMagnitude > 0.01f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(toP.normalized);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-turnSpeed * 1.2f * dt));
                }
            }

            float speedRatio = (_agent != null && _agent.isOnNavMesh) ? Mathf.Clamp01(_agent.velocity.magnitude / Mathf.Max(0.5f, patrolSpeed)) : 0f;
            UpdateOminousBoneMotion(speedRatio, Blackboard.playerVisibleNow, Blackboard.playerShiningTorchOnMe, dt, isPeeking, isRecoiling);
        }

        public void ApplyNetworkReplicaPose(bool active, Vector3 worldPos, float yawDeg, float speed, bool chasing, float dt)
        {
            isNetworkReplica = true;
            if (_agent == null) _agent = GetComponent<NavMeshAgent>();
            if (_agent != null && _agent.enabled) _agent.enabled = false;

            if (!active)
            {
                _replicaHasPose = false;
                if (gameObject.activeSelf) gameObject.SetActive(false);
                return;
            }

            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
                _replicaHasPose = false;
            }

            Quaternion targetRot = Quaternion.Euler(0f, yawDeg, 0f);
            // Snap cleanly on first frame or director relocate (>8m jump) instead of sliding across walls!
            if (!_replicaHasPose || (transform.position - worldPos).sqrMagnitude > 64f)
            {
                transform.position = worldPos;
                transform.rotation = targetRot;
                _replicaHasPose = true;
            }
            else
            {
                float t = 1f - Mathf.Exp(-14f * Mathf.Max(0.001f, dt));
                transform.position = Vector3.Lerp(transform.position, worldPos, t);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, t);
            }

            float speedRatio = Mathf.Clamp01(speed / Mathf.Max(0.5f, patrolSpeed));
            UpdateOminousBoneMotion(speedRatio, chasing, false, Mathf.Min(dt, 0.05f));
        }

        public void ClearNetworkReplicaMode()
        {
            isNetworkReplica = false;
            _replicaHasPose = false;
            if (_agent == null) _agent = GetComponent<NavMeshAgent>();
            if (_agent != null) _agent.enabled = true;
            if (gameObject.activeSelf) gameObject.SetActive(false);
        }

        private void UpdateOminousBoneMotion(float speedRatio, bool visibleNow, bool torchOnMe, float dt, bool isPeeking = false, bool isRecoiling = false)
        {
            _stridePhase += dt * (speedRatio > 0.1f ? (1.8f + speedRatio * 1.9f) : 0.7f);
            // Decoupled slow eerie head rhythm (zero frantic up/down vibration!)
            _headBreathPhase += dt * (visibleNow ? 1.45f : 0.82f);

            if (torsoPivot != null)
            {
                float leanFwd;
                float tilt = Mathf.Sin(_headBreathPhase * 0.65f) * (isFullModelGlb ? 2.2f : 3.5f);
                if (isRecoiling)
                {
                    leanFwd = -10f;
                }
                else if (isPeeking)
                {
                    leanFwd = isFullModelGlb ? 6.5f : 16f;
                    tilt += 5.5f;
                }
                else
                {
                    leanFwd = isFullModelGlb ? (visibleNow ? 4.5f : 2.0f) : (visibleNow ? 14f : 8f);
                }
                float breathe = Mathf.Sin(_headBreathPhase) * (isFullModelGlb ? 1.6f : 2.5f);
                torsoPivot.localRotation = _torsoRestRot * Quaternion.Euler(leanFwd + breathe, 0f, tilt);
            }

            if (legLPivot != null && legRPivot != null)
            {
                float stride = speedRatio * (isFullModelGlb ? 12f : 20f);
                legLPivot.localRotation = _legLRestRot * Quaternion.Euler(Mathf.Sin(_stridePhase) * stride, 0f, 0f);
                legRPivot.localRotation = _legRRestRot * Quaternion.Euler(-Mathf.Sin(_stridePhase) * stride * 0.85f, 0f, 0f);
            }

            if (armLPivot != null && armRPivot != null)
            {
                float swing = speedRatio * (isFullModelGlb ? 6f : 14f);
                armLPivot.localRotation = _armLRestRot * Quaternion.Euler(-Mathf.Sin(_stridePhase) * swing, 0f, Mathf.Cos(_headBreathPhase * 0.8f) * 2.5f);
                armRPivot.localRotation = _armRRestRot * Quaternion.Euler(Mathf.Sin(_stridePhase) * swing * 0.9f, 0f, -Mathf.Cos(_headBreathPhase * 0.7f) * 2.5f);
            }

            if (headPivot != null)
            {
                // Slow heavy creepy tilt instead of fast bobbing!
                float slowPitch = Mathf.Sin(_headBreathPhase * 0.6f) * 2.0f + (isRecoiling ? -6.0f : 0f);
                float slowYaw = Mathf.Sin(_headBreathPhase * 0.45f) * (visibleNow ? 4.0f : 2.5f);
                float eerieTilt = isPeeking
                    ? 16.0f + Mathf.Cos(_headBreathPhase * 0.55f) * 2.0f
                    : Mathf.Cos(_headBreathPhase * 0.55f) * (torchOnMe ? 7.5f : 3.8f);
                headPivot.localRotation = _headRestRot * Quaternion.Euler(slowPitch, slowYaw, eerieTilt);
            }
        }
    }
}
