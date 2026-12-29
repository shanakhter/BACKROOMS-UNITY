using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Interactive door/barrier controller for Level 0:
    /// wallpapered swing door (#14), fire door D (08,12), mag-lock M (03,14),
    /// solo bypass shutter b (08,16), patched wall P (23,07), and Level 1 exit X (02,16).
    /// Zero per-frame GC allocations; settles cleanly when idle.
    /// </summary>
    public sealed class Level0DoorInteractable : Level0Interactable
    {
        public enum DoorKind
        {
            SwingWallpaper = 0,
            FireDoorD = 1,
            MagLockM = 2,
            ExitSteelX = 3,
            PatchedWallP = 4,
            SoloBypassShutter = 5
        }

        [Header("Door Setup")]
        public DoorKind doorKind = DoorKind.SwingWallpaper;
        public Transform pivotTransform;
        public float openYaw = 92f;
        public float swingSpeed = 4.5f;
        public bool isLocked;
        public bool isOpen;
        public bool slideInsteadOfSwing;
        public Vector3 openLocalOffset = new Vector3(0f, 1.95f, 0f);
        public Collider doorCollider;

        [Header("Prompts & Subtitles")]
        public string openPrompt = "OPEN";
        public string closePrompt = "CLOSE";
        public string lockedPrompt = "LOCKED";
        public string lockedSubtitle = "Mag-locked. Find the panel in the west hall.";

        [Header("Mag-Lock LED")]
        public Renderer ledRenderer;
        public UnityEngine.Material lockedLedMaterial;
        public UnityEngine.Material unlockedLedMaterial;

        private float _closedYaw;
        private float _currentYaw;
        private float _targetYaw;
        private Vector3 _closedLocalPos;
        private float _currentSlide;
        private float _targetSlide;
        private float _nudgeTimer;
        private float _nudgeYaw;
        private bool _settled = true;

        private void Awake()
        {
            if (pivotTransform == null)
                pivotTransform = transform;

            _closedYaw = pivotTransform.localEulerAngles.y;
            _currentYaw = 0f;
            _targetYaw = isOpen ? openYaw : 0f;
            _closedLocalPos = pivotTransform.localPosition;
            _currentSlide = isOpen ? 1f : 0f;
            _targetSlide = _currentSlide;
            ApplyLedMaterial();
            ApplyDoorColliderState();
            _settled = true;
        }

        public void SetLocked(bool locked)
        {
            isLocked = locked;
            ApplyLedMaterial();
        }

        public void TriggerAirHandlerNudge()
        {
            // ~1.7 deg on a 0.85m door leaf equals ~2.5 cm lateral edge shift.
            _nudgeTimer = 0.70f;
            _settled = false;
        }

        public void ForceOpen(bool instant)
        {
            isLocked = false;
            isOpen = true;
            _targetYaw = openYaw;
            _targetSlide = 1f;
            ApplyLedMaterial();
            ApplyDoorColliderState();

            if (instant)
            {
                _currentYaw = _targetYaw;
                _currentSlide = _targetSlide;
                ApplyTransformImmediate();
                _settled = true;
            }
            else
            {
                _settled = false;
            }
        }

        public void SetOpenImmediate(bool open)
        {
            isOpen = open;
            _currentYaw = open ? openYaw : 0f;
            _targetYaw = _currentYaw;
            _currentSlide = open ? 1f : 0f;
            _targetSlide = _currentSlide;
            ApplyDoorColliderState();
            ApplyTransformImmediate();
            _settled = true;
        }

        public override bool CanInteract(Level0WorldDirector director)
        {
            if (doorKind == DoorKind.PatchedWallP && isOpen)
                return false;
            return true;
        }

        public override string GetPrompt(Level0WorldDirector director)
        {
            if (doorKind == DoorKind.SoloBypassShutter && director != null && director.isCoopSplitActive)
                return "SEALED (CO-OP)";
            if (isLocked)
                return lockedPrompt;
            if (doorKind == DoorKind.ExitSteelX)
                return "DESCEND TO FLOOR 1";
            if (doorKind == DoorKind.PatchedWallP)
                return isOpen ? "" : "REMOVE PATCH";
            return isOpen ? closePrompt : openPrompt;
        }

        public override bool Interact(Level0WorldDirector director)
        {
            if (director == null)
                return false;

            if (isEvidence && !string.IsNullOrEmpty(evidenceId))
                director.RegisterEvidence(evidenceId, evidenceTitle, evidenceZone, evidenceNote);

            if (doorKind == DoorKind.SoloBypassShutter && director.isCoopSplitActive)
            {
                director.RequestSubtitle("Shutter bolted down during multi-crew split.", 3.5f);
                TriggerAirHandlerNudge();
                return false;
            }

            if (isLocked)
            {
                if (!string.IsNullOrEmpty(lockedSubtitle))
                    director.RequestSubtitle(lockedSubtitle, 3.8f);
                TriggerAirHandlerNudge();
                return false;
            }

            if (doorKind == DoorKind.PatchedWallP)
            {
                if (!isOpen)
                {
                    ForceOpen(false);
                    if (!string.IsNullOrEmpty(inspectSubtitle))
                        director.RequestSubtitle(inspectSubtitle, inspectSubtitleDuration);
                    else
                        director.RequestSubtitle("Drywall patch gives way behind the seam.", 3.5f);
                }
                return true;
            }

            if (doorKind == DoorKind.ExitSteelX)
            {
                ForceOpen(false);
                director.TriggerLevel1ExitReached();
                return true;
            }

            isOpen = !isOpen;
            _targetYaw = isOpen ? openYaw : 0f;
            _targetSlide = isOpen ? 1f : 0f;
            ApplyDoorColliderState();
            _settled = false;

            if (isOpen && !string.IsNullOrEmpty(inspectSubtitle))
                director.RequestSubtitle(inspectSubtitle, inspectSubtitleDuration);

            return true;
        }

        private void ApplyLedMaterial()
        {
            if (ledRenderer == null)
                return;
            UnityEngine.Material target = isLocked ? lockedLedMaterial : unlockedLedMaterial;
            if (target != null)
                ledRenderer.sharedMaterial = target;
        }

        private void ApplyDoorColliderState()
        {
            if (doorCollider != null)
                doorCollider.enabled = !isOpen;
        }

        private void ApplyTransformImmediate()
        {
            if (pivotTransform == null)
                return;

            if (slideInsteadOfSwing)
            {
                float nudgeMeters = _nudgeTimer > 0f ? 0.025f * Mathf.Sin((_nudgeTimer / 0.70f) * Mathf.PI) : 0f;
                pivotTransform.localPosition = _closedLocalPos + openLocalOffset * _currentSlide + new Vector3(0f, nudgeMeters, 0f);
            }
            else
            {
                Vector3 e = pivotTransform.localEulerAngles;
                e.y = _closedYaw + _currentYaw + _nudgeYaw;
                pivotTransform.localEulerAngles = e;
            }
        }

        private void Update()
        {
            if (_settled || pivotTransform == null)
                return;

            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            bool moving = false;

            if (_nudgeTimer > 0f)
            {
                _nudgeTimer = Mathf.Max(0f, _nudgeTimer - dt);
                float phase = 1f - (_nudgeTimer / 0.70f);
                _nudgeYaw = Mathf.Sin(phase * Mathf.PI * 2f) * 1.75f * (1f - phase);
                if (_nudgeTimer <= 0f)
                    _nudgeYaw = 0f;
                moving = true;
            }

            if (slideInsteadOfSwing)
            {
                float next = Mathf.MoveTowards(_currentSlide, _targetSlide, dt * swingSpeed * 0.45f);
                if (Mathf.Abs(next - _currentSlide) > 0.0001f)
                {
                    _currentSlide = next;
                    moving = true;
                }
            }
            else
            {
                float next = Mathf.MoveTowards(_currentYaw, _targetYaw, dt * swingSpeed * 28f);
                if (Mathf.Abs(next - _currentYaw) > 0.001f)
                {
                    _currentYaw = next;
                    moving = true;
                }
            }

            ApplyTransformImmediate();

            if (!moving && Mathf.Abs(_currentYaw - _targetYaw) <= 0.01f && Mathf.Abs(_currentSlide - _targetSlide) <= 0.001f && _nudgeTimer <= 0f)
            {
                _currentYaw = _targetYaw;
                _currentSlide = _targetSlide;
                _nudgeYaw = 0f;
                ApplyTransformImmediate();
                _settled = true;
            }
        }
    }
}
