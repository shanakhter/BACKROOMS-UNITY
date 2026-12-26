using System;

namespace Backrooms.Core.Contracts
{
    /// <summary>
    /// Plays CEO custom Blender-rendered 4:3 archival VHS cutscenes & recovered tapes
    /// natively via Unity VideoPlayer with crisp 4:3 pillarboxes.
    /// </summary>
    public interface ICutsceneDirector
    {
        bool IsPlaying { get; }
        bool IsPillarbox4x3Active { get; }

        event Action<string> OnCutsceneCompleted;

        void PlayArchivalVideo(string resourcesVideoKey);
        void SkipActiveSequence();
    }
}
