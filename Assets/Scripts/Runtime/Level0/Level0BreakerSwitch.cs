using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Individual handle switch for the Zone 4 8-breaker panel (B1..B8).
    /// B6 unlocks the Zone 4 mag-lock & fire door; B8 UNL runs an exact 8.0s snap-back trap.
    /// </summary>
    public sealed class Level0BreakerSwitch : Level0Interactable
    {
        [Header("Breaker Settings")]
        public int switchIndex = 1;
        public string displayedLabel = "B1";
        public Transform handlePivot;
        public float offAngleX = -28f;
        public float onAngleX = 28f;
        public bool isOn;
        public bool isSnapBackTrap;
        public float snapBackDelay = 8.0f;

        [Header("Indicator")]
        public Renderer statusIndicator;
        public UnityEngine.Material offIndicatorMat;
        public UnityEngine.Material onIndicatorMat;

        private float _currentAngle;
        private float _targetAngle;
        private float _snapTimer;
        private bool _settled = true;
        private Level0WorldDirector _directorRef;

        private void Awake()
        {
            if (handlePivot == null)
                handlePivot = transform;
            _currentAngle = isOn ? onAngleX : offAngleX;
            _targetAngle = _currentAngle;
            ApplyVisuals();
            _settled = true;
        }

        public override string GetPrompt(Level0WorldDirector director)
        {
            return isOn ? displayedLabel + " [ON]" : displayedLabel + " [OFF]";
        }

        public void SetSwitchState(bool on, bool silent, Level0WorldDirector director)
        {
            _directorRef = director;
            isOn = on;
            _targetAngle = isOn ? onAngleX : offAngleX;
            _snapTimer = (isOn && isSnapBackTrap) ? snapBackDelay : 0f;
            _settled = false;
            ApplyIndicator();

            if (!silent && director != null)
                director.OnBreakerToggled(switchIndex, isOn);
        }

        public override bool Interact(Level0WorldDirector director)
        {
            if (director == null)
                return false;

            _directorRef = director;
            isOn = !isOn;
            _targetAngle = isOn ? onAngleX : offAngleX;
            _snapTimer = (isOn && isSnapBackTrap) ? snapBackDelay : 0f;
            _settled = false;
            ApplyIndicator();

            director.OnBreakerToggled(switchIndex, isOn);
            return true;
        }

        private void ApplyIndicator()
        {
            if (statusIndicator == null)
                return;
            UnityEngine.Material target = isOn ? onIndicatorMat : offIndicatorMat;
            if (target != null)
                statusIndicator.sharedMaterial = target;
        }

        private void ApplyVisuals()
        {
            ApplyIndicator();
            if (handlePivot != null)
            {
                Vector3 e = handlePivot.localEulerAngles;
                e.x = _currentAngle;
                handlePivot.localEulerAngles = e;
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            if (isOn && isSnapBackTrap && _snapTimer > 0f)
            {
                _snapTimer -= dt;
                if (_snapTimer <= 0f)
                {
                    _snapTimer = 0f;
                    isOn = false;
                    _targetAngle = offAngleX;
                    _settled = false;
                    ApplyIndicator();
                    if (_directorRef != null)
                        _directorRef.OnBreakerSnapBack(switchIndex);
                }
            }

            if (_settled)
                return;

            float next = Mathf.MoveTowards(_currentAngle, _targetAngle, dt * 260f);
            if (Mathf.Abs(next - _currentAngle) <= 0.05f)
            {
                _currentAngle = _targetAngle;
                _settled = true;
            }
            else
            {
                _currentAngle = next;
            }

            if (handlePivot != null)
            {
                Vector3 e = handlePivot.localEulerAngles;
                e.x = _currentAngle;
                handlePivot.localEulerAngles = e;
            }
        }
    }
}
