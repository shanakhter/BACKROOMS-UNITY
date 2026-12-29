using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Base class for all interactive world objects in Level 0 (doors, breaker switches,
    /// micro-detail evidence items, chalk checkpoints, and found cassettes).
    /// </summary>
    public class Level0Interactable : MonoBehaviour
    {
        [Header("Prompt & Interaction")]
        public string promptLabel = "INSPECT";
        public bool consumeOnInteract;

        [Header("Evidence Box Entry")]
        public bool isEvidence;
        public string evidenceId = "";
        public string evidenceTitle = "";
        public int evidenceZone = 1;
        [TextArea(1, 3)]
        public string evidenceNote = "";

        [Header("Chalk Checkpoint")]
        public bool isChalkCheckpoint;
        public int checkpointIndex;

        [Header("Found Tape Log")]
        public bool isFoundTape;
        public int tapeLogIndex;

        [Header("Subtitle Feedback")]
        public string inspectSubtitle = "";
        public float inspectSubtitleDuration = 4.0f;

        protected bool interactedOnce;

        public virtual bool CanInteract(Level0WorldDirector director)
        {
            return !consumeOnInteract || !interactedOnce;
        }

        public virtual string GetPrompt(Level0WorldDirector director)
        {
            return promptLabel;
        }

        public virtual bool Interact(Level0WorldDirector director)
        {
            if (director == null)
                return false;

            if (!CanInteract(director))
                return false;

            interactedOnce = true;

            if (isEvidence && !string.IsNullOrEmpty(evidenceId))
                director.RegisterEvidence(evidenceId, evidenceTitle, evidenceZone, evidenceNote);

            if (isChalkCheckpoint && checkpointIndex >= 1 && checkpointIndex <= 5)
                director.ActivateCheckpoint(checkpointIndex, transform.position);

            if (isFoundTape && tapeLogIndex >= 1 && tapeLogIndex <= 3)
                director.TriggerFoundTapeLog(tapeLogIndex);

            if (!string.IsNullOrEmpty(inspectSubtitle))
                director.RequestSubtitle(inspectSubtitle, inspectSubtitleDuration);

            return true;
        }
    }
}
