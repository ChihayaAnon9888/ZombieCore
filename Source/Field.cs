using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SDG.Unturned;
using SDG.Framework.Water;
using UnityEngine;

namespace ZombieCore
{
    // The town as a grid of columns: how high the uppermost surface of each cell is, how far it is from there to the player, and where a wall has to be climbed.
    // The way is worked out on another thread whenever the player has moved on.
    internal sealed class Field
    {
        public const int N = 192;
        public const float Cell = .8f, Step = 1.15f;      // side of a cell; what a zombie gets over by itself

        public readonly bool[] land = new bool[N * N];
        public readonly float[] ground = new float[N * N];
        public float[] far = new float[N * N];            // cost of the way to the player
        public int[] foot = new int[N * N];               // the cell on top of the wall that has to be climbed from here, or -1
        public const int Mounts = 3;
        public float[][] roads = { Never(), Never(), Never() };    // steps on foot, without climbing, to each mountain (Centres), or MaxValue
        public readonly int[] Centres = { -1, -1, -1 };
        public Rooms rooms;                               // the inside of the tower
        public float[] inner;                             // in there: how far to the player from each place, and which way
        public int[] go;
        public bool Indoors { get; private set; }         // he is under a roof himself
        private readonly int[] towards = { -1, -1, -1 };
        public List<int> feet = new List<int>();
        public bool Ready { get; private set; }

        private const int Mask = 1 << LayerMasks.GROUND | 1 << LayerMasks.LARGE | 1 << LayerMasks.MEDIUM | 1 << LayerMasks.BARRICADE | 1 << LayerMasks.STRUCTURE | 1 << LayerMasks.VEHICLE;
        private const float Sky = 1000;
        private int scan, goal = -1;
        private float asked = -9;
        private Task<Found> work;
        private sealed class Found { public float[] far, inner; public int[] foot, go; public float[][] roads; public List<int> feet; public bool indoors; }

        public static int At(Vector3 p) => At(p.x, p.z);
        public static int At(float x, float z) => Mathf.Clamp((int)((z - Place.Z) / Cell + N / 2), 1, N - 2) * N + Mathf.Clamp((int)((x - Place.X) / Cell + N / 2), 1, N - 2);
        public static float X(int c) => (c % N - N / 2 + .5f) * Cell + Place.X;
        public static float Z(int c) => (c / N - N / 2 + .5f) * Cell + Place.Z;
        public static bool Rim(int c) => (uint)c >= N * N || c % N < 1 || c % N > N - 2 || c / N < 1 || c / N > N - 2;

        // The whole of it once, afterwards a little in every frame: the player may build, and houses come and go with the distance.
        public void Scan(int cells)
        {
            for (int i = 0; i < cells; i++)
            {
                int c = scan;
                scan = (scan + 1) % (N * N);
                if (Physics.Raycast(new Vector3(X(c), Sky, Z(c)), Vector3.down, out var hit, Sky * 2, Mask, QueryTriggerInteraction.Ignore))
                {
                    ground[c] = hit.point.y;
                    land[c] = hit.normal.y >= .65f && !WaterUtility.isPointUnderwater(hit.point + Vector3.up * .6f);
                }
                else land[c] = false;
            }
        }

        // The cell whose surface he has under his feet. At the edge of a roof he hangs half over the street: it is still the roof he stands on. In a jump or a fall it
        // stays the last one, and under a roof it is the roof.
        private int Stands(Vector3 p)
        {
            int own = At(p), best = -1;
            float least = float.MaxValue;
            for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int c = own + dz * N + dx;
                    if (c < 0 || c >= N * N || Rim(c) || Mathf.Abs(ground[c] - p.y) > 1.6f)
                        continue;
                    float x = X(c) - p.x, z = Z(c) - p.z, d = x * x + z * z;
                    if (d < least) { least = d; best = c; }
                }
            return best >= 0 ? best : ground[own] > p.y || goal < 0 ? own : goal;           // goal: a cell, or ~ a place in the house
        }

        public void Tend(Vector3 player)
        {
            if (work != null && work.IsCompleted)
            {
                if (work.IsFaulted)
                    Debug.LogError("[ZombieCore] " + work.Exception);
                else
                {
                    var f = work.Result;
                    far = f.far; foot = f.foot; roads = f.roads; feet = f.feet; inner = f.inner; go = f.go; Indoors = f.indoors;
                    Ready = true;
                }
                work = null;
            }
            int place = rooms?.Under(player) ?? -1, now = place >= 0 ? ~place : Stands(player);
            float age = Time.time - asked;
            if (work != null || age < .4f || now == goal && Centres[0] == towards[0] && Centres[1] == towards[1] && Centres[2] == towards[2] && age < 3)
                return;
            goal = now;
            Centres.CopyTo(towards, 0);
            asked = Time.time;
            var copy = (float[])ground.Clone();
            var centres = (int[])Centres.Clone();
            var house = rooms;
            work = Task.Run(() => Find(copy, now, centres, house));
        }

        private static float[] Never()
        {
            var a = new float[N * N];
            for (int i = 0; i < a.Length; i++)
                a[i] = float.MaxValue;
            return a;
        }

        // Outside and inside together. Whoever is in the house is reached through its doors and from its roof; and whoever is in it gets to him outside by them.
        private static Found Find(float[] g, int goal, int[] centres, Rooms rooms)
        {
            var f = new Found { indoors = goal < 0, roads = new float[Mounts][] };
            var start = new List<(int, float)>();
            if (goal < 0)
            {
                rooms.Ways(new List<(int, float, int)> { (~goal, 0, ~goal) }, out f.inner, out f.go);
                foreach (var e in rooms.entries)
                    foreach (int p in e.Value)
                        if (f.inner[p] < float.MaxValue)
                            start.Add((e.Key, f.inner[p] + 1));
            }
            else
                start.Add((goal, 0));
            (f.far, f.foot, f.feet) = Ways(g, start);
            if (goal >= 0 && rooms != null)
            {
                var from = new List<(int, float, int)>();
                foreach (var e in rooms.entries)
                    foreach (int p in e.Value)
                        if (f.far[e.Key] < 1e6f)
                            from.Add((p, f.far[e.Key] + 1, ~e.Key));
                rooms.Ways(from, out f.inner, out f.go);
            }
            for (int i = 0; i < Mounts; i++)
                f.roads[i] = Road(g, centres[i]);
            return f;
        }

        private static (float[], int[], List<int>) Ways(float[] g, List<(int cell, float cost)> start)
        {
            var far = new float[N * N];
            var foot = new int[N * N];
            for (int i = 0; i < far.Length; i++) { far[i] = float.MaxValue; foot[i] = -1; }
            var heap = new Heap(N * N);
            foreach (var (c, cost) in start)
                if (cost < far[c]) { far[c] = cost; heap.Push(cost, c); }
            while (heap.Count > 0)
            {
                int c = heap.Pop(out float d);
                if (d > far[c])
                    continue;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int n = c + dz * N + dx;
                        if (n == c || Rim(n))
                            continue;
                        float up = g[c] - g[n];                       // they come from n
                        bool steep = Math.Abs(up) > .7f;
                        if (steep && dx != 0 && dz != 0)
                            continue;
                        float cost = d + (dx != 0 && dz != 0 ? 1.414f : 1) + (up > .7f ? 6 + up * 1.2f : up < -.7f ? 1 - up * .05f : 0);
                        if (cost >= far[n])
                            continue;
                        far[n] = cost;
                        foot[n] = up > Step ? c : -1;
                        heap.Push(cost, n);
                    }
            }
            var feet = new List<int>();                    // where a wall has to be climbed, the best place first
            for (int c = 0; c < foot.Length; c++)
                if (foot[c] >= 0 && g[foot[c]] - g[c] > 2.5f)
                    feet.Add(c);
            feet.Sort((a, b) => far[a].CompareTo(far[b]));
            return (far, foot, feet);
        }

        private static float[] Road(float[] g, int centre)
        {
            var road = Never();
            var heap = new Heap(N * N);
            if (centre >= 0)
            {
                road[centre] = 0;
                heap.Push(0, centre);
                while (heap.Count > 0)
                {
                    int c = heap.Pop(out float d);
                    if (d > road[c])
                        continue;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int n = c + dz * N + dx;
                            if (n == c || Rim(n) || Math.Abs(g[c] - g[n]) > .7f || Math.Abs(g[c + dx] - g[c]) > .7f || Math.Abs(g[c + dz * N] - g[c]) > .7f)
                                continue;
                            float cost = d + (dx != 0 && dz != 0 ? 1.414f : 1);
                            if (cost >= road[n])
                                continue;
                            road[n] = cost;
                            heap.Push(cost, n);
                        }
                }
            }
            return road;
        }

        public sealed class Heap
        {
            private float[] key;
            private int[] what;
            public int Count;
            public Heap(int n) { key = new float[n]; what = new int[n]; }

            public void Push(float k, int w)
            {
                if (Count == key.Length) { Array.Resize(ref key, Count * 2); Array.Resize(ref what, Count * 2); }
                int i = Count++;
                while (i > 0 && key[(i - 1) / 2] > k) { key[i] = key[(i - 1) / 2]; what[i] = what[(i - 1) / 2]; i = (i - 1) / 2; }
                key[i] = k; what[i] = w;
            }

            public int Pop(out float k)
            {
                k = key[0];
                int first = what[0], i = 0;
                float last = key[--Count];
                int lastWhat = what[Count];
                while (true)
                {
                    int j = i * 2 + 1;
                    if (j >= Count) break;
                    if (j + 1 < Count && key[j + 1] < key[j]) j++;
                    if (key[j] >= last) break;
                    key[i] = key[j]; what[i] = what[j]; i = j;
                }
                key[i] = last; what[i] = lastWhat;
                return first;
            }
        }
    }
}
