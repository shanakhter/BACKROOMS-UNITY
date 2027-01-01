using UnityEngine;

namespace Backrooms.Runtime.Audio
{
    /// <summary>
    /// CI-safe, zero-dependency, zero-GC 3D wall occlusion filter for Android ARM64.
    /// Uses throttled 10 Hz RaycastNonAlloc between each active AudioSource and the
    /// AudioListener to smoothly drive AudioLowPassFilter (22 kHz open -> 650-1150 Hz occluded)
    /// and subtle volume attenuation through pillars and concrete walls (< 0.1 ms/frame).
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    [RequireComponent(typeof(AudioLowPassFilter))]
    public sealed class UnlistedAudioOcclusion : MonoBehaviour
    {
        public float baseVolume = 0.35f;
        public float openCutoffHz = 22000f;
        public float oneWallCutoffHz = 1150f;
        public float multiWallCutoffHz = 650f;
        public float oneWallVolumeMult = 0.62f;
        public float multiWallVolumeMult = 0.36f;
        public float maxRaycastDistance = 32f;
        public float smoothSpeed = 8f;

        private AudioSource _source;
        private AudioLowPassFilter _lpf;
        private Transform _listenerTf;
        private float _checkTimer;
        private float _targetCutoff = 22000f;
        private float _targetVolume = 0.35f;
        private readonly RaycastHit[] _hitBuffer = new RaycastHit[4];

        private void Awake()
        {
            _source = GetComponent<AudioSource>();
            _lpf = GetComponent<AudioLowPassFilter>();
            _lpf.cutoffFrequency = openCutoffHz;
            _targetCutoff = openCutoffHz;
            _targetVolume = baseVolume;
            // Stagger checks so multiple sources never raycast on the same frame
            _checkTimer = UnityEngine.Random.Range(0f, 0.10f);
        }

        public void SetBaseVolume(float vol)
        {
            baseVolume = Mathf.Clamp01(vol);
        }

        public void SetListener(Transform listener)
        {
            _listenerTf = listener;
        }

        private void Update()
        {
            if (_source == null || _lpf == null)
                return;

            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            if (_listenerTf == null)
            {
                Camera mainCam = Camera.main;
                if (mainCam != null) _listenerTf = mainCam.transform;
                else return;
            }

            _checkTimer -= dt;
            if (_checkTimer <= 0f)
            {
                _checkTimer = 0.10f; // 10 Hz throttled occlusion check
                EvaluateOcclusion();
            }

            float alpha = 1f - Mathf.Exp(-smoothSpeed * dt);
            _lpf.cutoffFrequency = Mathf.Lerp(_lpf.cutoffFrequency, _targetCutoff, alpha);
            _source.volume = Mathf.Lerp(_source.volume, _targetVolume, alpha);
        }

        private void EvaluateOcclusion()
        {
            Vector3 start = transform.position;
            Vector3 end = _listenerTf.position;
            Vector3 delta = end - start;
            float dist = delta.magnitude;

            if (dist < 0.4f || dist > maxRaycastDistance || !_source.isPlaying)
            {
                _targetCutoff = openCutoffHz;
                _targetVolume = baseVolume;
                return;
            }

            int hits = Physics.RaycastNonAlloc(start, delta / dist, _hitBuffer, dist - 0.25f, ~0, QueryTriggerInteraction.Ignore);
            int wallCount = 0;
            for (int i = 0; i < hits; i++)
            {
                Collider col = _hitBuffer[i].collider;
                if (col == null || col is CharacterController) continue;
                Transform ht = col.transform;
                if (ht == _listenerTf || ht.IsChildOf(_listenerTf) || _listenerTf.IsChildOf(ht))
                    continue;
                if (ht == transform || ht.IsChildOf(transform))
                    continue;
                wallCount++;
            }

            if (wallCount <= 0)
            {
                _targetCutoff = openCutoffHz;
                _targetVolume = baseVolume;
            }
            else if (wallCount == 1)
            {
                _targetCutoff = oneWallCutoffHz;
                _targetVolume = baseVolume * oneWallVolumeMult;
            }
            else
            {
                _targetCutoff = multiWallCutoffHz;
                _targetVolume = baseVolume * multiWallVolumeMult;
            }
        }
    }
}
