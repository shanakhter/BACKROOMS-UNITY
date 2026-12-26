using UnityEngine;

namespace Backrooms.Core.Contracts
{
    public interface IAnomalyDirector
    {
        void TickAnomalies(float deltaTime, Camera[] activeObserverCameras);
        bool TryTriggerCorridorSwap(int anomalyNodeId, Camera[] activeObserverCameras);
    }
}
