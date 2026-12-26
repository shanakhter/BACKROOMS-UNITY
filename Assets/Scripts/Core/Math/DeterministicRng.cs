using System;

namespace Backrooms.Core.Math
{
    public sealed class DeterministicRng
    {
        private uint _s0;
        private uint _s1;
        private uint _s2;
        private uint _s3;

        public int Seed { get; }

        public DeterministicRng(int seed)
        {
            Seed = seed;
            uint state = unchecked((uint)seed);
            _s0 = SplitMix32(ref state);
            _s1 = SplitMix32(ref state);
            _s2 = SplitMix32(ref state);
            _s3 = SplitMix32(ref state);

            if ((_s0 | _s1 | _s2 | _s3) == 0u)
            {
                _s0 = 0x9E3779B9u;
            }
        }

        private static uint SplitMix32(ref uint x)
        {
            x += 0x9E3779B9u;
            uint z = x;
            z = (z ^ (z >> 16)) * 0x85EBCA6Bu;
            z = (z ^ (z >> 13)) * 0xC2B2AE35u;
            return z ^ (z >> 16);
        }

        private static uint RotateLeft(uint x, int k)
        {
            return (x << k) | (x >> (32 - k));
        }

        public uint NextUInt()
        {
            uint result = RotateLeft(_s1 * 5u, 7) * 9u;
            uint t = _s1 << 9;

            _s2 ^= _s0;
            _s3 ^= _s1;
            _s1 ^= _s2;
            _s0 ^= _s3;
            _s2 ^= t;
            _s3 = RotateLeft(_s3, 11);

            return result;
        }

        public int NextInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive)
            {
                return minInclusive;
            }

            uint range = (uint)(maxExclusive - minInclusive);
            return minInclusive + (int)(NextUInt() % range);
        }

        public float NextFloat01()
        {
            return (NextUInt() >> 8) * (1.0f / 16777216.0f);
        }

        public bool NextChance(float probability01)
        {
            if (probability01 <= 0f) return false;
            if (probability01 >= 1f) return true;
            return NextFloat01() < probability01;
        }

        public void Shuffle<T>(T[] array)
        {
            if (array == null || array.Length <= 1) return;
            for (int i = array.Length - 1; i > 0; i--)
            {
                int j = NextInt(0, i + 1);
                T tmp = array[i];
                array[i] = array[j];
                array[j] = tmp;
            }
        }
    }
}
