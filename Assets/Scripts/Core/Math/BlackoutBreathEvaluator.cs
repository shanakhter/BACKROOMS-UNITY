namespace Backrooms.Core.Math
{
    public static class BlackoutBreathEvaluator
    {
        public static bool ShouldEmitBlackoutBreath(bool isBlackoutMode, int waveIndex, bool isAliveAndPlaying)
        {
            return isBlackoutMode && waveIndex >= 4 && isAliveAndPlaying;
        }
    }
}
