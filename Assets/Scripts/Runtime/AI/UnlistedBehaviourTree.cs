using System.Collections.Generic;
using UnityEngine;

namespace Backrooms.Runtime.AI
{
    /// <summary>
    /// Zero-GC, zero-UGUI port of Horror AI Toolkit's Behaviour Tree core
    /// (baseClass.cs, Selector.cs, Sequence.cs, Inverter.cs, Repeater.cs).
    /// </summary>
    public enum BTStatus
    {
        Failure = 0,
        Success = 1,
        Running = 2
    }

    public sealed class AiBlackboard
    {
        public Vector3 lastSeenPlayerPos;
        public Vector3 lastSeenPlayerDir;
        public bool hasRecentlySeenPlayer;
        public float timeSinceLastSeen = 999f;

        public Vector3 lastHeardSoundPos;
        public float lastHeardLoudness;
        public bool hasRecentlyHeardSound;
        public float timeSinceLastHeard = 999f;

        public Vector3 currentTargetPos;
        public bool hasTargetPos;
        public bool playerVisibleNow;
        public bool playerShiningTorchOnMe;
        public float distanceToPlayer = 999f;
        public float torchHesitationTimer;

        public void Reset()
        {
            hasRecentlySeenPlayer = false;
            timeSinceLastSeen = 999f;
            hasRecentlyHeardSound = false;
            timeSinceLastHeard = 999f;
            hasTargetPos = false;
            playerVisibleNow = false;
            playerShiningTorchOnMe = false;
            distanceToPlayer = 999f;
            torchHesitationTimer = 0f;
        }
    }

    public abstract class BTNode
    {
        public abstract BTStatus Tick(AiBlackboard bb, float dt);
        public virtual void Reset() { }
    }

    public sealed class BTInverter : BTNode
    {
        private readonly BTNode _child;

        public BTInverter(BTNode child)
        {
            _child = child;
        }

        public override BTStatus Tick(AiBlackboard bb, float dt)
        {
            BTStatus st = _child.Tick(bb, dt);
            if (st == BTStatus.Success) return BTStatus.Failure;
            if (st == BTStatus.Failure) return BTStatus.Success;
            return BTStatus.Running;
        }

        public override void Reset() => _child.Reset();
    }

    public sealed class BTSequence : BTNode
    {
        private readonly BTNode[] _children;

        public BTSequence(params BTNode[] children)
        {
            _children = children;
        }

        public override BTStatus Tick(AiBlackboard bb, float dt)
        {
            for (int i = 0; i < _children.Length; i++)
            {
                BTStatus st = _children[i].Tick(bb, dt);
                if (st != BTStatus.Success)
                    return st;
            }
            return BTStatus.Success;
        }

        public override void Reset()
        {
            for (int i = 0; i < _children.Length; i++)
                _children[i].Reset();
        }
    }

    public sealed class BTSelector : BTNode
    {
        private readonly BTNode[] _children;

        public BTSelector(params BTNode[] children)
        {
            _children = children;
        }

        public override BTStatus Tick(AiBlackboard bb, float dt)
        {
            for (int i = 0; i < _children.Length; i++)
            {
                BTStatus st = _children[i].Tick(bb, dt);
                if (st != BTStatus.Failure)
                    return st;
            }
            return BTStatus.Failure;
        }

        public override void Reset()
        {
            for (int i = 0; i < _children.Length; i++)
                _children[i].Reset();
        }
    }

    public sealed class BTAction : BTNode
    {
        private readonly System.Func<AiBlackboard, float, BTStatus> _fn;

        public BTAction(System.Func<AiBlackboard, float, BTStatus> fn)
        {
            _fn = fn;
        }

        public override BTStatus Tick(AiBlackboard bb, float dt) => _fn(bb, dt);
    }
}
