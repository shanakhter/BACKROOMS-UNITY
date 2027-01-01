using System.Collections.Generic;

namespace Backrooms.Core.Math
{
    public struct SpectatorCandidate
    {
        public ulong ClientId;
        public byte SlotIndex;
        public bool IsAlive;
        public bool IsEscaped;
        public bool HasActiveRig;
    }

    public static class SpectatorSelector
    {
        public static bool IsSpectatable(SpectatorCandidate c)
        {
            return c.IsAlive && !c.IsEscaped && c.HasActiveRig;
        }

        public static int BuildOrderedSpectatableSlots(
            IReadOnlyList<SpectatorCandidate> roster,
            ulong localClientId,
            List<SpectatorCandidate> outSorted)
        {
            if (outSorted == null)
            {
                return 0;
            }

            outSorted.Clear();

            if (roster == null)
            {
                return 0;
            }

            for (int i = 0; i < roster.Count; i++)
            {
                SpectatorCandidate candidate = roster[i];
                if (candidate.ClientId == localClientId || !IsSpectatable(candidate))
                {
                    continue;
                }

                int insertAt = outSorted.Count;
                while (insertAt > 0 && outSorted[insertAt - 1].SlotIndex > candidate.SlotIndex)
                {
                    insertAt--;
                }

                outSorted.Insert(insertAt, candidate);
            }

            return outSorted.Count;
        }

        public static int ResolveCurrentIndex(IReadOnlyList<SpectatorCandidate> sorted, ulong currentTargetClientId)
        {
            if (sorted == null || sorted.Count == 0)
            {
                return -1;
            }

            for (int i = 0; i < sorted.Count; i++)
            {
                if (sorted[i].ClientId == currentTargetClientId)
                {
                    return i;
                }
            }

            return 0;
        }

        public static int StepIndex(int currentIndex, int count, int delta)
        {
            if (count <= 0)
            {
                return -1;
            }

            return ((currentIndex + delta) % count + count) % count;
        }
    }
}
