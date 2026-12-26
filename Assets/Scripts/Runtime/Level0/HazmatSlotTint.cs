using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Applies per-player co-op tint slots (0-5) onto the shared Class A NBC Hazmat
    /// suit material via MaterialPropertyBlock (zero extra material instances or draw-state splits).
    /// </summary>
    public sealed class HazmatSlotTint : MonoBehaviour
    {
        public static readonly Color[] SlotTints =
        {
            new Color(1.00f, 0.96f, 0.88f, 1f), // 0: Classic A-Sync yellow (albedo native)
            new Color(0.92f, 0.86f, 0.72f, 1f), // 1: Faded mustard-ochre
            new Color(0.82f, 0.88f, 0.76f, 1f), // 2: Muted industrial olive-yellow
            new Color(0.95f, 0.82f, 0.72f, 1f), // 3: Dusty safety amber
            new Color(0.80f, 0.84f, 0.90f, 1f), // 4: Survey slate-tint
            new Color(0.88f, 0.80f, 0.80f, 1f), // 5: Weathered clay-warning
        };

        [SerializeField] private int slotIndex;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private MaterialPropertyBlock _mpb;

        private void Awake()
        {
            ApplySlot(slotIndex);
        }

        public void ApplySlot(int slot)
        {
            slotIndex = Mathf.Clamp(slot, 0, SlotTints.Length - 1);
            if (_mpb == null) _mpb = new MaterialPropertyBlock();

            SkinnedMeshRenderer[] smrs = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (SkinnedMeshRenderer smr in smrs)
            {
                if (smr.name.ToLowerInvariant().Contains("mask") || smr.name.ToLowerInvariant().Contains("visor"))
                {
                    continue;
                }
                smr.GetPropertyBlock(_mpb);
                _mpb.SetColor(BaseColorId, SlotTints[slotIndex]);
                smr.SetPropertyBlock(_mpb);
            }
        }
    }
}
