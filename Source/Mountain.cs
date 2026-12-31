using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZombieCore
{
    // The heap at the foot of a wall: wide below and narrow above, so that those below can bear it. How high it may get follows from two rules. No one bears more
    // than Place.Load others, and it is no more than Place.Slim times as high as its foot is broad. It grows as a whole: no place in it runs ahead of the rest, and when it
    // loses many it is lower everywhere, and what is too high slides off.
    internal sealed class Mountain
    {
        public const float Bend = .75f;
        public int index;                                                 // which of the two
        public float wrong, drifted;                                      // since when it is in the wrong place; when it last moved
        public int shaped = -1;                                           // for how many
        public int centre, wall;                                          // the cell at the foot of the wall, the one on top of it
        public float margin = .34f;                                       // how far the leaders can get ahead of the rest
        public float looked;                                              // when it was last asked whether it suits him
        public bool suits = true;
        public int begin;                                                 // the cell in the street before it, to which they run; the centre itself, unless that is on a step
        public float low;                                                 // the height of the street it stands in
        public Vector3 foot, away;                                        // a point at the foot, the way out of the wall
        public float height, radius, top;                                 // as it is to become; the edge of the wall over its foot
        public readonly List<int> cells = new List<int>();
        public readonly short[] room = new short[Field.N * Field.N];       // how many a cell is to hold in the end; 0: not a part of it
        public int whole;                                                 // all of them together
        public float full;                                                // how much of it stands, 0 to 1
        public bool Reaches => height > top - 1.2f;

        // Bodies for a height, pressed together below.
        private static readonly float[] tall = Table();

        private static float[] Table()
        {
            var t = new float[600];
            for (int n = 1; n < t.Length; n++)
                t[n] = t[n - 1] + .36f + .19f * Mathf.Exp(-(n - 1) / 5f);
            return t;
        }

        public static float Tall(int n) => tall[Mathf.Clamp(n, 0, tall.Length - 1)];
        // The feet of the one with this rank from below in a stack of so many: the lowest are pressed the most.
        public static float At(int rank, int count) => Tall(count) - Tall(count - rank);

        internal static int Bodies(float height)
        {
            int n = Array.BinarySearch(tall, height);
            return n >= 0 ? n : Mathf.Min(~n, tall.Length - 1);
        }

        // As high as so many can make it, no higher than the wall; then as broad as those left over allow.
        public void Shape(Field field, int people, Mountain other)
        {
            top = field.ground[wall] - low;
            float bears = Place.Load * .4f / (2 * (.5f - 1 / (2 + Bend)));
            height = Mathf.Min(top + .2f, bears);
            for (int k = 0; k < 60 && height > 1; k++)
            {
                radius = Mathf.Max(1, height / Place.Slim);
                Fill(field, other);
                if (whole <= people)
                    break;
                height *= .96f;
            }
            for (int k = 0; k < 60 && whole < people; k++)
            {
                radius *= 1.04f;
                Fill(field, other);
            }
        }

        // Along the wall towards whoever is on top, slowly, and the more slowly the more of it stands. It goes by whole cells; the bodies in it then climb across
        // (Horde.Shift). It keeps to its wall and stops at the corner. Gives the way it has gone, or 0.
        private float gone;

        public int Drift(Field field, Vector3 to, float dt)
        {
            var along = new Vector3(away.z, 0, -away.x);
            float off = Vector3.Dot(to - foot, along);
            if (Mathf.Abs(off) < 1.6f || cells.Count == 0)
            {
                gone = 0;
                return 0;
            }
            gone += Mathf.Sign(off) * Mathf.Lerp(1f, .6f, full) * dt;
            if (Mathf.Abs(gone) < Field.Cell)
                return 0;
            int step = Mathf.RoundToInt(Mathf.Sign(gone)) * (Mathf.RoundToInt(along.x) + Mathf.RoundToInt(along.z) * Field.N);
            gone = 0;
            if (step == 0 || Field.Rim(centre + 2 * step) || Field.Rim(wall + 2 * step) || Field.Rim(begin + step) || Mathf.Abs(field.ground[centre + 2 * step] - field.ground[centre]) > .7f || Mathf.Abs(field.ground[wall + 2 * step] - field.ground[wall]) > 1.5f)
                return 0;                                                 // the end of the wall, or something in the way
            centre += step;
            wall += step;
            begin += step;
            foot = new Vector3(Field.X(centre), field.ground[centre], Field.Z(centre));
            return step;
        }

        public void Clear()
        {
            foreach (int c in cells)
                room[c] = 0;
            cells.Clear();
            whole = 0;
        }

        public void Fill(Field field, Mountain other)
        {
            Clear();
            int reach = Mathf.CeilToInt(radius / Field.Cell) + 1;
            for (int dz = -reach; dz <= reach; dz++)
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int c = centre + dz * Field.N + dx;
                    if (c < 0 || c >= Field.N * Field.N || Field.Rim(c))
                        continue;
                    float r = Out(c);
                    if (Place.Sheer)                                      // it lies over whatever is in its way, and what is under it holds it up
                    {
                        float under = field.ground[c] - low, high = r < radius ? height * (1 - Mathf.Pow(r / radius, Bend)) : 0;
                        if (other != null && other.room[c] > 0 || high <= 0 || under < -1 || under > .7f && under > high - .8f)
                            continue;
                        int those = Mathf.Max(1, Bodies(high - Mathf.Max(0, under)));
                        cells.Add(c);
                        room[c] = (short)those;
                        whole += those;
                        continue;
                    }
                    if (other != null && other.room[c] > 0 || r >= radius || Mathf.Abs(field.ground[c] - field.ground[centre]) > .7f || field.roads[index][c] * Field.Cell > radius * 1.5f + 2)
                        continue;
                    int n = Mathf.Max(1, Bodies(height * (1 - Mathf.Pow(r / radius, Bend))));
                    cells.Add(c);
                    room[c] = (short)n;
                    whole += n;
                }
        }

        // How far a cell is from the middle of the foot.
        public float Out(int c)
        {
            float x = Field.X(c) - foot.x, z = Field.Z(c) - foot.z;
            return Mathf.Max(0, Mathf.Sqrt(x * x + z * z) - .35f);
        }

        public Vector3 Down(int c)
        {
            var d = new Vector3(Field.X(c) - foot.x, 0, Field.Z(c) - foot.z);
            return (d + away * .6f).normalized;
        }

        public int Limit(int c)
        {
            int n = room[c];
            return n > 0 ? Mathf.Clamp((int)(n * (full + margin)) + 1, 1, n) : 0;
        }
    }
}
