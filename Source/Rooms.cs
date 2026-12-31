using System;
using System.Collections.Generic;
using SDG.Unturned;
using UnityEngine;

namespace ZombieCore
{
    // The inside of the tower: every place on every floor and stair where one can stand, a cell wide each, and from which to which one gets, through doors and
    // over window sills too. Worked out once from the building itself.
    internal sealed class Rooms
    {
        private const int Mask = 1 << LayerMasks.LARGE | 1 << LayerMasks.MEDIUM | 1 << LayerMasks.GROUND;
        private const float Eye = 1.35f, Rise = 1.05f;                    // what is free at this height can be got through; as steep as a stair

        public struct Place { public int cell; public float y; }

        public readonly List<Place> places = new List<Place>();
        public readonly Dictionary<int, List<int>> at = new Dictionary<int, List<int>>();       // by cell
        private readonly List<(int to, float cost)[]> ways = new List<(int, float)[]>();        // to which other places, and what it costs
        private (int from, float cost)[][] back;                                                 // the same, the other way round
        public readonly Dictionary<int, List<int>> entries = new Dictionary<int, List<int>>(), sills = new Dictionary<int, List<int>>();       // by the cell outside
        public int[] out_;                                                                      // from each place towards the nearest opening; ~cell: out there
        public readonly List<(int cell, int place)> doors = new List<(int, int)>();             // from the street
        public readonly List<(int cell, int place)> windows = new List<(int, int)>();           // from beside the wall, at any height
        public readonly List<(int place, int cell)> hatches = new List<(int, int)>();           // out onto the roof
        private readonly Field field;

        public Rooms(Field field) => this.field = field;

        public Vector3 Spot(int p) => new Vector3(Field.X(places[p].cell), places[p].y, Field.Z(places[p].cell));

        public void Build(int inside, float street)
        {
            // the building: all the cells round this one whose roof is high up
            var cells = new List<int>();
            var seen = new HashSet<int> { inside };
            var next = new Queue<int>();
            next.Enqueue(inside);
            float high = field.ground[inside] - 6;
            while (next.Count > 0)
            {
                int c = next.Dequeue();
                cells.Add(c);
                foreach (int n in new[] { c - 1, c + 1, c - Field.N, c + Field.N })
                    if (!Field.Rim(n) && field.ground[n] > high && seen.Add(n))
                        next.Enqueue(n);
            }
            foreach (int c in cells)
            {
                float x = Field.X(c), z = Field.Z(c), y = field.ground[c] - .3f;
                for (int k = 0; k < 40 && y > street - .5f; k++)
                {
                    if (!Physics.Raycast(new Vector3(x, y, z), Vector3.down, out var hit, y - street + 2, Mask, QueryTriggerInteraction.Ignore))
                        break;
                    y = hit.point.y - .05f;
                    if (hit.normal.y < .5f || hit.point.y < street - .6f || Physics.Raycast(hit.point + Vector3.up * .1f, Vector3.up, 1.5f, Mask, QueryTriggerInteraction.Ignore))
                        continue;
                    if (!at.TryGetValue(c, out var here))
                        at[c] = here = new List<int>();
                    here.Add(places.Count);
                    places.Add(new Place { cell = c, y = hit.point.y });
                }
            }
            var climbs = new List<(int from, int to, float cost)>();
            for (int p = 0; p < places.Count; p++)
            {
                var to = new List<(int, float)>();
                int c = places[p].cell;
                foreach (int n in new[] { c - 1, c + 1, c - Field.N, c + Field.N })
                {
                    if (at.TryGetValue(n, out var there))
                    {
                        foreach (int q in there)
                            if (Mathf.Abs(places[q].y - places[p].y) < Rise && Free(Spot(p), Spot(q)))
                                to.Add((q, 1 + Mathf.Max(0, places[q].y - places[p].y) * 2));
                        // over an edge, into what lies a storey deeper: they jump down, and climb up again
                        int deep = -1;
                        foreach (int q in there)
                            if (places[q].y < places[p].y - Rise && (deep < 0 || places[q].y > places[deep].y))
                                deep = q;
                        bool level = false;
                        foreach (int q in there)
                            level |= Mathf.Abs(places[q].y - places[p].y) < Rise;
                        if (!level && deep >= 0 && places[p].y - places[deep].y < 6 && Free(Spot(p), new Vector3(Field.X(n), places[p].y, Field.Z(n))))
                        {
                            to.Add((deep, 2));
                            climbs.Add((deep, p, 4 + (places[p].y - places[deep].y) * 1.5f));
                        }
                    }
                    if (seen.Contains(n))
                    {
                        if (Mathf.Abs(field.ground[n] - places[p].y) < Rise && Free(Spot(p), new Vector3(Field.X(n), field.ground[n], Field.Z(n))))
                            hatches.Add((p, n));
                        continue;
                    }
                    var out_ = new Vector3(Field.X(n), places[p].y, Field.Z(n));
                    if (!Free(Spot(p), out_))
                        continue;
                    if (places[p].y - field.ground[n] < 1.3f)
                        doors.Add((n, p));
                    else
                        windows.Add((n, p));
                }
                ways.Add(to.ToArray());
            }
            foreach (var g in climbs)
            {
                var l = new List<(int, float)>(ways[g.from]) { (g.to, g.cost) };
                ways[g.from] = l.ToArray();
            }
            var turned = new List<(int, float)>[places.Count];
            for (int p = 0; p < turned.Length; p++)
                turned[p] = new List<(int, float)>();
            for (int p = 0; p < places.Count; p++)
                foreach (var (to, cost) in ways[p])
                    turned[to].Add((p, cost));
            back = new (int, float)[places.Count][];
            for (int p = 0; p < turned.Length; p++)
                back[p] = turned[p].ToArray();
            void By(Dictionary<int, List<int>> d, int cell, int place)
            {
                if (!d.TryGetValue(cell, out var l))
                    d[cell] = l = new List<int>();
                l.Add(place);
            }
            foreach (var (cell, place) in doors) By(entries, cell, place);
            foreach (var (place, cell) in hatches) By(entries, cell, place);
            foreach (var (cell, place) in windows) By(sills, cell, place);
            var start = new List<(int, float, int)>();
            foreach (var (cell, place) in doors) start.Add((place, 1, ~cell));
            foreach (var (cell, place) in windows) start.Add((place, 4, ~cell));
            Ways(start, out _, out out_);
        }

        // From everywhere to the nearest of these: how far, and which way first.
        public void Ways(List<(int place, float cost, int go)> start, out float[] far, out int[] go)
        {
            far = new float[places.Count];
            go = new int[places.Count];
            for (int p = 0; p < far.Length; p++) { far[p] = float.MaxValue; go[p] = p; }
            var heap = new Field.Heap(places.Count + 16);
            foreach (var (p, cost, to) in start)
                if (cost < far[p]) { far[p] = cost; go[p] = to; heap.Push(cost, p); }
            while (heap.Count > 0)
            {
                int p = heap.Pop(out float d);
                if (d > far[p])
                    continue;
                foreach (var (from, cost) in back[p])
                    if (d + cost < far[from]) { far[from] = d + cost; go[from] = p; heap.Push(d + cost, from); }
            }
        }

        public (int to, float cost)[] From(int p) => ways[p];

        // The place somebody stands on under a roof, or -1.
        public int Under(Vector3 p, float reach = 1.3f)
        {
            int own = Field.At(p), best = -1;
            if (field.ground[own] < p.y + 1.7f)
                return -1;
            float least = float.MaxValue;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if (at.TryGetValue(own + dz * Field.N + dx, out var l))
                        foreach (int q in l)
                        {
                            float up = p.y - places[q].y, x = Field.X(places[q].cell) - p.x, z = Field.Z(places[q].cell) - p.z, d = x * x + z * z + up * up;
                            if (up > -.6f && up < reach && d < least) { least = d; best = q; }
                        }
            return best;
        }

        // What one falls onto in here: the highest place below, or -1.
        public int Below(int cell, float y)
        {
            int best = -1;
            if (at.TryGetValue(cell, out var l))
                foreach (int q in l)
                    if (places[q].y < y + .3f && (best < 0 || places[q].y > places[best].y))
                        best = q;
            return best;
        }

        private static bool Free(Vector3 a, Vector3 b)
        {
            a.y += Eye;
            b.y += Eye;
            return !Physics.Linecast(a, b, Mask, QueryTriggerInteraction.Ignore) && !Physics.Linecast(b, a, Mask, QueryTriggerInteraction.Ignore);
        }

        // For the tests: what can be reached from the street, floor by floor.
        public List<string> Tell(float street)
        {
            var told = new List<string>();
            var reached = new bool[places.Count];
            var next = new Queue<int>();
            foreach (var (_, p) in doors)
                if (!reached[p]) { reached[p] = true; next.Enqueue(p); }
            while (next.Count > 0)
                foreach (var (q, _) in ways[next.Dequeue()])
                    if (!reached[q]) { reached[q] = true; next.Enqueue(q); }
            int hatch = 0;
            foreach (var (p, _) in hatches)
                if (reached[p]) hatch++;
            told.Add($"{places.Count} places, {doors.Count} doors and low windows, {windows.Count} high ones, {hatches.Count} ways to the roof of which {hatch} can be reached");
            for (float y = street; y < street + 46; y += 4.75f)
            {
                int all = 0, got = 0;
                for (int p = 0; p < places.Count; p++)
                    if (places[p].y > y - .6f && places[p].y < y + 4.1f) { all++; if (reached[p]) got++; }
                told.Add($"floor at {y - street:0.0} m: {all} places, {got} reached from the street");
            }
            return told;
        }

        public string Plan(float y)
        {
            int x0 = 999, x1 = 0, z0 = 999, z1 = 0;
            foreach (var p in places) { x0 = Math.Min(x0, p.cell % Field.N); x1 = Math.Max(x1, p.cell % Field.N); z0 = Math.Min(z0, p.cell / Field.N); z1 = Math.Max(z1, p.cell / Field.N); }
            string s = "";
            for (int z = z1; z >= z0; z--)
            {
                for (int x = x0; x <= x1; x++)
                {
                    char c = ' ';
                    if (at.TryGetValue(z * Field.N + x, out var l))
                        foreach (int p in l)
                            if (places[p].y > y - .6f && places[p].y < y + 4.1f)
                                c = (char)('0' + Mathf.Clamp(Mathf.RoundToInt((places[p].y - y) * 2), 0, 9));
                    s += c;
                }
                s += "\n";
            }
            return s;
        }
    }
}
