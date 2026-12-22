using System;
using System.Text;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>
    /// SplitMix64 generator. Same seed, same sequence on any machine and .NET version, which System.Random does not
    /// promise: the dedicated server and every client must agree on the seed's meaning.
    /// </summary>
    public sealed class SeededRandom
    {
        ulong _state;

        public SeededRandom(ulong seed) => _state = seed;

        public ulong NextUInt64()
        {
            ulong z = _state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>Uniform in [0, 1).</summary>
        public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

        /// <summary>Uniform integer in [0, <paramref name="exclusiveMax"/>).</summary>
        public int NextInt(int exclusiveMax)
        {
            if (exclusiveMax <= 0) throw new ArgumentOutOfRangeException(nameof(exclusiveMax));
            return (int)(NextDouble() * exclusiveMax);
        }

        /// <summary>Exponential with mean 1: the exposure a failure waits for before it happens.</summary>
        public double NextExponential() => -Math.Log(1.0 - NextDouble());

        /// <summary>Mixes a session seed with the player and the vehicle, so each bus has its own sequence.</summary>
        public static ulong Mix(ulong sessionSeed, uint playerId, string vehicleId)
        {
            var mixer = new SeededRandom(sessionSeed ^ ((ulong)playerId << 32) ^ StableHash(vehicleId));
            return mixer.NextUInt64();
        }

        /// <summary>FNV-1a over UTF-8; string.GetHashCode changes between runs.</summary>
        public static ulong StableHash(string text)
        {
            ulong hash = 0xCBF29CE484222325UL;
            foreach (byte b in Encoding.UTF8.GetBytes(text))
            {
                hash ^= b;
                hash *= 0x100000001B3UL;
            }
            return hash;
        }
    }
}
