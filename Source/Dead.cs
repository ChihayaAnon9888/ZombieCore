using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ZombieCore
{
    // Only our own instanced bodies. Never edit shared effects or the game’s ragdolls.
    internal sealed class Dead
    {
        private const int Most = 350;                                     // drawn ones

        private struct Lying
        {
            public int cell;
            public Vector3 at;
            public Quaternion turn;
            public float row, until;
            public byte shirt, trousers;
            public float shade, blood;
        }

        private readonly List<Lying> lying = new List<Lying>();
        private readonly Field field;
        private int next;

        public Dead(Field field) => this.field = field;

        // They lie on each other, each a little askew. All in the same height they would be in each other, and the card would show now a bit of one, now of another.
        private readonly byte[] pile = new byte[Field.N * Field.N];
        private const int High = 5;
        private const float Thick = .17f;

        // How high somebody comes to lie who falls there, and how askew.
        public float On(int cell) => Mathf.Min(pile[cell], High) * Thick + Random.Range(0f, .06f);
        public static Quaternion Askew(float yaw) => Quaternion.Euler(0, yaw, 0) * Quaternion.Euler(Random.Range(-7f, 7f), 0, Random.Range(-9f, 9f));

        // Somebody stays where he lies, on the ground or on a floor. Not on living ones: they move away under him.
        public void Lay(Vector3 at, Quaternion turn, float row, byte shirt, byte trousers, float shade, float now)
        {
            int cell = Field.At(at);
            float ground = field.ground[cell];
            if (at.y < ground - .9f || at.y > ground + .9f + High * Thick)
                return;
            var l = new Lying { cell = cell, at = at, turn = turn, row = row, shirt = shirt, trousers = trousers, shade = shade * Random.Range(.78f, .92f), blood = Random.Range(.45f, .95f), until = now + Random.Range(16f, 26f) };
            if (pile[cell] < 250)
                pile[cell]++;
            if (lying.Count < Most)
                lying.Add(l);
            else
            {
                next = (next + 1) % Most;
                Gone(lying[next].cell);
                lying[next] = l;
            }
        }

        private void Gone(int cell)
        {
            if (pile[cell] > 0)
                pile[cell]--;
        }

        public void Show(Crowd crowd, float now)
        {
            for (int i = lying.Count - 1; i >= 0; i--)
            {
                var l = lying[i];
                float left = l.until - now;
                if (left <= 0)
                {
                    Gone(l.cell);
                    lying[i] = lying[lying.Count - 1];
                    lying.RemoveAt(lying.Count - 1);
                    continue;
                }
                var at = l.at;
                at.y -= Mathf.Max(0, 1.5f - left) * .4f;                  // in the end he sinks into the ground
                crowd.Add(Crowd.Late, at, l.turn, 1, l.row, l.row, 0, l.shirt, l.trousers, l.shade, l.blood);
            }
        }

    }
}
