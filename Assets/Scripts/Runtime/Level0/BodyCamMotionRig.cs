using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Clean-room Phase 1 body-camera motion rig modeled on verified Backrooms: Liminality
    /// BodyCamEffect inspector specs and ARM64 control flow, plus optional legacy CameraBobbing mode.
    /// Owns ONLY the assigned BodyCamPivot Transform so it never fights eye height or look pitch.
    /// </summary>
    public sealed class BodyCamMotionRig : MonoBehaviour
    {
        [Header("Verified BodyCam Parameters")]
        public float idleBreathAmount = 0.025f;
        public float walkShakeAmount = 0.05f;
        public float breathSpeed = 0.69f;
        public float walkShakeSpeed = 5f;
        public float accelerationTime = 0.4f;
        public float decelerationTime = 0.2f;
        public float referenceMoveSpeed = 7f;
        public float sideLagAmount = 0.05f;
        public float forwardLagAmount = 0.05f;
        public float movementRollAmount = 2f;
        public float movementPitchAmount = 2f;
        public float noisePositionAmount = 0.006f;
        public float noiseRotationAmount = 1f;
        public float noiseSpeedMultiplier = 1.25f;
        public float positionSmooth = 10f;
        public float rotationSmooth = 5f;

        [Header("Speed-Based Turn Tilt")]
        public float turnTiltAmount = 55f;
        public float turnPitchAmount = 1.5f;
        public float turnTiltSensitivity = 0.15f;
        public float turnTiltInstantResponse = 8f;
        public float turnTiltReturnSpeed = 5f;
        public bool invertTurnTilt = true;
        public float rightTurnSpeedDeadzone = 30f;
        public float rightTurnSpeedMax = 160f;
        public float turnSpeedCurve = 1.55f;
        public float turnInputSmoothing = 14f;
        public float turnPitchMultiplier = 0.1f;

        [Header("Mobile Throttling")]
        public float heavyUpdateRate = 20f;
        public float idleHeavyUpdateRate = 15f;
        public float movementSpeedThreshold = 0.08f;

        [Header("Integration & Optional Modes")]
        [Tooltip("Scales internal walk shake when an external stride-locked spring bob is supplied so motion never double-stacks.")]
        public float pairedWalkShakeWeight = 0.28f;
        [Tooltip("Optional simple sine vertical bob mode (clean-room CameraBobbing equivalent).")]
        public bool legacyBobMode = false;
        public float legacyBobSpeed = 14f;
        public float legacyBobAmount = 0.05f;

        private Transform _pivot;
        private Transform _yawSource;
        private Transform _pitchSource;
        private CharacterController _fallbackController;

        private Vector3 _worldVelocity;
        private Vector2 _externalSpringOffset;
        private bool _hasExternalState;
        private bool _hasMoveIntent;
        private bool _isGrounded = true;

        private float _heavyTimer;
        private float _moveBlend;
        private float _stepCycle;
        private float _legacyBobTimer;

        private Vector3 _targetPosOffset;
        private Vector3 _targetBaseRotEuler;
        private Vector3 _currentPosOffset;
        private Vector3 _currentBaseRotEuler;

        private float _lastYaw;
        private float _lastPitch;
        private bool _turnInitialized;
        private float _smoothedYawSpeed;
        private float _smoothedPitchSpeed;
        private float _currentTurnRoll;
        private float _currentTurnPitch;

        private float _seedPosX;
        private float _seedPosY;
        private float _seedPosZ;
        private float _seedRotX;
        private float _seedRotY;
        private float _seedRotZ;

        // Phase 4 panic override blending (e.g. stalker chase / supermarket panic)
        private float _panicBlend;
        private float _panicBlendTarget;
        private float _panicBlendSpeed = 2f;
        private float _panicIdleBreath = 0.05f;
        private float _panicWalkShake = 0.15f;
        private float _panicBreathSpeed = 2f;
        private float _panicWalkShakeSpeed = 7.5f;

        public bool IsEnabled { get; set; } = true;

        public void Initialize(Transform pivot, Transform yawSource, Transform pitchSource, CharacterController fallbackController = null)
        {
            _pivot = pivot;
            _yawSource = yawSource;
            _pitchSource = pitchSource;
            _fallbackController = fallbackController;

            _seedPosX = 11.3f;
            _seedPosY = 27.9f;
            _seedPosZ = 43.7f;
            _seedRotX = 59.1f;
            _seedRotY = 73.5f;
            _seedRotZ = 91.2f;

            if (_yawSource != null && _pitchSource != null)
            {
                _lastYaw = _yawSource.eulerAngles.y;
                _lastPitch = _pitchSource.localEulerAngles.x;
                _turnInitialized = true;
            }
        }

        public void SetMotionState(Vector3 worldVelocity, bool hasMoveIntent, bool isGrounded, Vector2 externalSpringOffset)
        {
            _hasExternalState = true;
            _worldVelocity = worldVelocity;
            _hasMoveIntent = hasMoveIntent;
            _isGrounded = isGrounded;
            _externalSpringOffset = externalSpringOffset;
        }

        public void SetPanicOverride(
            float idleBreath,
            float walkShake,
            float pBreathSpeed,
            float pWalkShakeSpeed,
            float blendTime)
        {
            _panicIdleBreath = idleBreath;
            _panicWalkShake = walkShake;
            _panicBreathSpeed = pBreathSpeed;
            _panicWalkShakeSpeed = pWalkShakeSpeed;
            _panicBlendSpeed = blendTime > 0.01f ? 1f / blendTime : 25f;
            _panicBlendTarget = 1f;
        }

        public void ClearPanicOverride(float blendTime)
        {
            _panicBlendSpeed = blendTime > 0.01f ? 1f / blendTime : 25f;
            _panicBlendTarget = 0f;
        }

        private void LateUpdate()
        {
            if (_pivot == null) return;

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0.0001f) return;

            if (!IsEnabled)
            {
                _pivot.localPosition = new Vector3(_externalSpringOffset.x, _externalSpringOffset.y, 0f);
                _pivot.localRotation = Quaternion.identity;
                return;
            }

            _panicBlend = Mathf.MoveTowards(_panicBlend, _panicBlendTarget, _panicBlendSpeed * dt);

            UpdateTurnTracking(dt);

            if (legacyBobMode)
            {
                UpdateLegacyBob(dt);
                return;
            }

            float targetRate = _hasMoveIntent ? Mathf.Max(1f, heavyUpdateRate) : Mathf.Max(1f, idleHeavyUpdateRate);
            float interval = 1f / targetRate;
            _heavyTimer += dt;
            if (_heavyTimer >= interval)
            {
                float stepDt = Mathf.Min(_heavyTimer, 0.1f);
                _heavyTimer = 0f;
                StepHeavyUpdate(stepDt);
            }

            float posAlpha = 1f - Mathf.Exp(-positionSmooth * dt);
            float rotAlpha = 1f - Mathf.Exp(-rotationSmooth * dt);
            _currentPosOffset = Vector3.Lerp(_currentPosOffset, _targetPosOffset, posAlpha);
            _currentBaseRotEuler = Vector3.Lerp(_currentBaseRotEuler, _targetBaseRotEuler, rotAlpha);

            Vector2 turnTilt = GetTurnTiltOffset(dt);
            _pivot.localPosition = _currentPosOffset + new Vector3(_externalSpringOffset.x, _externalSpringOffset.y, 0f);
            _pivot.localRotation = Quaternion.Euler(
                _currentBaseRotEuler.x + turnTilt.x,
                _currentBaseRotEuler.y,
                _currentBaseRotEuler.z + turnTilt.y);
        }

        private void UpdateLegacyBob(float dt)
        {
            Vector3 vel = GetVelocity();
            float horizSpeed = new Vector2(vel.x, vel.z).magnitude;
            if (_isGrounded && horizSpeed > movementSpeedThreshold)
            {
                _legacyBobTimer += dt * legacyBobSpeed;
                float yOffset = Mathf.Sin(_legacyBobTimer) * legacyBobAmount;
                _pivot.localPosition = new Vector3(0f, yOffset, 0f);
            }
            else
            {
                _legacyBobTimer = 0f;
                _pivot.localPosition = Vector3.Lerp(_pivot.localPosition, Vector3.zero, 1f - Mathf.Exp(-10f * dt));
            }
            _pivot.localRotation = Quaternion.Slerp(_pivot.localRotation, Quaternion.identity, 1f - Mathf.Exp(-8f * dt));
        }

        private void UpdateTurnTracking(float dt)
        {
            if (_yawSource == null || _pitchSource == null) return;

            float yaw = _yawSource.eulerAngles.y;
            float pitch = _pitchSource.localEulerAngles.x;

            if (!_turnInitialized)
            {
                _lastYaw = yaw;
                _lastPitch = pitch;
                _turnInitialized = true;
                return;
            }

            float rawYawSpeed = Mathf.DeltaAngle(_lastYaw, yaw) / dt;
            float rawPitchSpeed = Mathf.DeltaAngle(_lastPitch, pitch) / dt;
            _lastYaw = yaw;
            _lastPitch = pitch;

            float alpha = 1f - Mathf.Exp(-turnInputSmoothing * dt);
            _smoothedYawSpeed = Mathf.Lerp(_smoothedYawSpeed, rawYawSpeed, alpha);
            _smoothedPitchSpeed = Mathf.Lerp(_smoothedPitchSpeed, rawPitchSpeed, alpha);
        }

        private void StepHeavyUpdate(float stepDt)
        {
            Vector3 worldVel = GetVelocity();
            Vector3 localVel = _yawSource != null ? _yawSource.InverseTransformDirection(worldVel) : worldVel;
            localVel.y = 0f;

            float horizSpeed = localVel.magnitude;
            bool isMoving = _isGrounded && (_hasMoveIntent || horizSpeed > movementSpeedThreshold);

            float refSpeed = Mathf.Max(0.1f, referenceMoveSpeed);
            Vector3 localVel01 = Vector3.ClampMagnitude(localVel / refSpeed, 1f);

            float targetBlend = isMoving ? Mathf.Clamp01(horizSpeed / Mathf.Max(0.1f, 3.05f)) : 0f;
            float rampDuration = targetBlend > _moveBlend ? Mathf.Max(0.05f, accelerationTime) : Mathf.Max(0.05f, decelerationTime);
            _moveBlend = Mathf.MoveTowards(_moveBlend, targetBlend, stepDt / rampDuration);

            float activeIdleBreath = Mathf.Lerp(idleBreathAmount, _panicIdleBreath, _panicBlend);
            float activeWalkShake = Mathf.Lerp(walkShakeAmount, _panicWalkShake, _panicBlend);
            float activeBreathSpeed = Mathf.Lerp(breathSpeed, _panicBreathSpeed, _panicBlend);
            float activeWalkSpeed = Mathf.Lerp(walkShakeSpeed, _panicWalkShakeSpeed, _panicBlend);

            _stepCycle += stepDt * activeWalkSpeed * Mathf.Lerp(0.4f, 1f, _moveBlend);

            Vector3 idleOffset = GetIdleBreathOffset(activeIdleBreath, activeBreathSpeed);
            float shakeWeight = _hasExternalState ? pairedWalkShakeWeight : 1f;
            Vector3 walkOffset = GetWalkShakeOffset(activeWalkShake * shakeWeight, _moveBlend);
            Vector3 lagOffset = GetMovementLagOffset(localVel01, _moveBlend);
            Vector3 chaosPos = GetChaosPositionOffset(_moveBlend);
            _targetPosOffset = idleOffset + walkOffset + lagOffset + chaosPos;

            Vector3 moveRot = GetMovementRotationOffset(localVel01, _moveBlend);
            Vector3 chaosRot = GetChaosRotationOffset(_moveBlend);
            _targetBaseRotEuler = moveRot + chaosRot;
        }

        private Vector3 GetVelocity()
        {
            if (_hasExternalState) return _worldVelocity;
            if (_fallbackController != null) return _fallbackController.velocity;
            return Vector3.zero;
        }

        private Vector3 GetIdleBreathOffset(float amount, float speed)
        {
            float bt = Time.time * speed;
            float weight = 1f - (_moveBlend * 0.5f);
            return new Vector3(
                Mathf.Sin(bt * 0.5f) * amount * 0.22f * weight,
                Mathf.Sin(bt) * amount * 0.45f * weight,
                0f);
        }

        private Vector3 GetWalkShakeOffset(float amount, float progress)
        {
            float amp = Mathf.Clamp01(progress) * amount;
            return new Vector3(
                Mathf.Sin(_stepCycle) * amp * 0.48f,
                Mathf.Abs(Mathf.Cos(_stepCycle)) * amp,
                Mathf.Abs(Mathf.Sin(_stepCycle)) * amp * 0.22f);
        }

        private Vector3 GetMovementLagOffset(Vector3 localVel01, float blend)
        {
            return new Vector3(
                -sideLagAmount * localVel01.x * blend,
                0f,
                -forwardLagAmount * localVel01.z * blend);
        }

        private Vector3 GetMovementRotationOffset(Vector3 localVel01, float blend)
        {
            // Secondary subtle pitch bob & forward/strafe inertial tilt
            float bobPitch = Mathf.Abs(Mathf.Cos(_stepCycle)) * 0.55f;
            float bobRoll = Mathf.Sin(_stepCycle) * 0.65f;
            return new Vector3(
                (bobPitch - movementPitchAmount * localVel01.z) * blend,
                0f,
                (bobRoll - movementRollAmount * localVel01.x) * blend);
        }

        private Vector3 GetChaosPositionOffset(float blend)
        {
            float t = Time.time * noiseSpeedMultiplier * Mathf.Lerp(0.45f, 1f, blend);
            float scale = noisePositionAmount * Mathf.Lerp(0.65f, 1.15f, blend);
            return new Vector3(
                SignedPerlin(_seedPosX, t) * scale,
                SignedPerlin(_seedPosY, t) * scale,
                SignedPerlin(_seedPosZ, t) * scale * 0.6f);
        }

        private Vector3 GetChaosRotationOffset(float blend)
        {
            float t = Time.time * noiseSpeedMultiplier * 0.55f * Mathf.Lerp(0.5f, 1.0f, blend);
            float scale = noiseRotationAmount * Mathf.Lerp(0.55f, 1.15f, blend);
            return new Vector3(
                SignedPerlin(_seedRotX, t) * scale * 0.55f,
                SignedPerlin(_seedRotY, t) * scale * 0.45f,
                SignedPerlin(_seedRotZ, t) * scale * 0.50f);
        }

        private Vector2 GetTurnTiltOffset(float dt)
        {
            float dead = Mathf.Max(0f, rightTurnSpeedDeadzone);
            float maxSpd = Mathf.Max(dead + 1f, rightTurnSpeedMax);
            float curvePow = Mathf.Max(0.01f, turnSpeedCurve);

            float yawMag = Mathf.Abs(_smoothedYawSpeed);
            float yawNorm = Mathf.Clamp01((yawMag - dead) / (maxSpd - dead));
            float yawSmooth = yawNorm * yawNorm * (3f - 2f * yawNorm);
            float yawCurve = Mathf.Pow(yawSmooth, curvePow);
            float rollTarget = Mathf.Sign(_smoothedYawSpeed) * turnTiltAmount * turnTiltSensitivity * yawCurve;
            if (invertTurnTilt) rollTarget = -rollTarget;

            float pitchMag = Mathf.Abs(_smoothedPitchSpeed);
            float pitchNorm = Mathf.Clamp01((pitchMag - dead) / (maxSpd - dead));
            float pitchSmooth = pitchNorm * pitchNorm * (3f - 2f * pitchNorm);
            float pitchCurve = Mathf.Pow(pitchSmooth, curvePow);
            float pitchTarget = -Mathf.Sign(_smoothedPitchSpeed) * turnPitchAmount * turnTiltSensitivity * turnPitchMultiplier * pitchCurve;

            float rollRate = Mathf.Abs(rollTarget) > 0.05f ? turnTiltInstantResponse : turnTiltReturnSpeed;
            float pitchRate = Mathf.Abs(pitchTarget) > 0.05f ? turnTiltInstantResponse : turnTiltReturnSpeed;
            _currentTurnRoll = Mathf.Lerp(_currentTurnRoll, rollTarget, 1f - Mathf.Exp(-rollRate * dt));
            _currentTurnPitch = Mathf.Lerp(_currentTurnPitch, pitchTarget, 1f - Mathf.Exp(-pitchRate * dt));

            return new Vector2(_currentTurnPitch, _currentTurnRoll);
        }

        private static float SignedPerlin(float seed, float time)
        {
            return Mathf.PerlinNoise(seed, time) * 2f - 1f;
        }
    }
}
