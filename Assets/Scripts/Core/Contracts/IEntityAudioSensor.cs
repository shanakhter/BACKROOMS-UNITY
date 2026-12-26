using UnityEngine;

namespace Backrooms.Core.Contracts
{
    public enum AcousticEventKind : byte
    {
        Footstep = 0,
        SprintStep = 1,
        VoiceProximity = 2,
        RadioStatic = 3,
        BreakerClank = 4,
        DoorSlam = 5
    }

    public struct AcousticStimulus
    {
        public Vector3 WorldPosition;
        public float Loudness01;
        public float AudibleRadius;
        public AcousticEventKind Kind;
        public int SourcePlayerSlot;
    }

    public interface IEntityAudioSensor
    {
        void EmitStimulus(AcousticStimulus stimulus);
    }
}
