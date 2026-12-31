using System;
using System.Collections.Generic;
using SDG.Unturned;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ZombieCore
{
    // The horde. None of its zombies is moved by the game or by physics. They stand in columns on the grid (Field): a cell holds a stack, and only the uppermost of
    // a stack moves on. Where a wall is on the way they make a mountain of themselves (Mountain): the first lie down and bear, the others climb up its side, hand
    // over hand, and take their place where there is room, until those on top get over the edge.
    // Crowd renders the bodies. Doubles provides local hitboxes for nearby and aimed-at zombies.
    internal sealed partial class Horde
    {
        private const float Gravity = 20, Behind = .85f;                  // how far one climbs behind another

        private enum Is : byte { Gone, Heaped, Climbs, Inside, Falls, Flung }

        private sealed class One
        {
            public Is state;
            public bool frozen, hidden, wanted, moved, sleeps;                     // sleeps: stands about and has noticed nothing yet
            public byte shirt, trousers;
            public ushort left = 100;                                     // health
            public int cell, rank, below = -1, to, place = -1, side, slid;                        // his stack; where he climbs
            public int clip = -1, was;                                    // his movement, and the moment of the last one from which he goes over
            public float began, rate = 1, moment, turned;
            public float height, next, look, busy, hit, back, speed, spin, freeze, dent, tired, phase, shade;
            public Vector3 at, move, jitter, bulge, lag;                  // lag: how far he is still behind when the mountain has moved on
            public float follow;
            public Quaternion turn;
            public long id;
            public ushort maximum;
            public float stops;                                       // so near to the house he goes, and then stands about; 0: he does not stop
            public int run, wait;
            public Doubles.Double twin;
        }

        private static readonly int Climbing = Crowd.Number(Moves.Climb), Cling = Crowd.Number(Moves.Cling), Brace = Crowd.Number(Moves.Brace), Squash = Crowd.Number(Moves.Squash),
            Scramble = Crowd.Number(Moves.Scramble), Reach = Crowd.Number(Moves.Reach), Shove = Crowd.Number(Moves.Shove), Flail = Crowd.Number(Moves.Flail),
            Blow = Crowd.Number("Attack_0"), Slow = Crowd.Number("Move_0"), Idle = Crowd.Number("Idle_0");

        public readonly Field field;
        public int Wanted { get; private set; }
        internal readonly Settings settings;
        public bool Paused;
        public Vector3? Destination;
        public int Fallen, Slipped;
        public float Highest;
        private readonly Mountain[] mounts = new Mountain[Field.Mounts];
        public Mountain Mount => mounts[0] ?? mounts[1];
        public Mountain Second => mounts[0] != null ? mounts[1] : null;

        private readonly List<One> all = new List<One>();
        private readonly int[] count = new int[Field.N * Field.N], top = new int[Field.N * Field.N], lane = new int[Field.N * Field.N];
        private readonly float[] high = new float[Field.N * Field.N];     // how high each stack is
        private readonly List<int> gates = new List<int>();               // where they come from
        public readonly Crowd crowd;
        public readonly Doubles doubles;
        private readonly List<(Vector3 at, float reach)> blasts = new List<(Vector3, float)>();
        private readonly List<(float score, int who)> near = new List<(float, int)>();
        private float mountLook, gateLook = -9, groan, struck, choose;
        private Vector3 player;
        private bool alive;

        public Horde(Field field, float floor, Settings settings)
        {
            this.settings = settings;
            this.field = field;
            Floor = floor;
            Wanted = settings.Count;
            Strength = settings.Awake;
            team.Off = !settings.Parallel;
            dead = new Dead(field);
            carry = Carry;
            paint = Paint;
            crowd = new Crowd(settings);
            try { doubles = new Doubles(settings.Hitboxes); }
            catch { crowd.Drop(); throw; }
            for (int i = 0; i < top.Length; i++)
                top[i] = lane[i] = -1;
        }

        public int Living { get; private set; }
        private bool filled;

        public void Want(int n)
        {
            Wanted = settings.Count = n;
            if (n >= all.Count) return;
            for (int i = all.Count - 1; i >= n; --i)
            {
                var o = all[i];
                if (IsLiving(o)) Living--;
                Leave(i);
                Part(o);
                stirring.Remove(i);
            }
            roused.RemoveAll(p => p.who >= n);
            all.RemoveRange(n, all.Count - n);
            // Discard stale lane indices before any slots are reused.
            for (int c = 0; c < lane.Length; ++c)
                if (lane[c] >= n) lane[c] = -1;
        }

        // ---- every frame
        public void Tend(Vector3 at)
        {
            player = at;
            alive = !Destination.HasValue;
            float now = Time.time, dt = Mathf.Min(Time.deltaTime, .1f);
            if (!field.Ready) return;
            if (!filled)
            {
                Fill();
                filled = true;
            }
            if (now > gateLook + 3)
                Gates();
            spawnBudget = settings.SpawnPerFrame;
            Raise();
            Wait(now, dt);
            if (now > mountLook)
            {
                mountLook = now + .2f;
                Survey(now);
            }
            stamp = now;
            step = dt;
            team.Do(all.Count, carry);
            Highest = Floor;
            for (int i = 0; i < all.Count; i++)
            {
                var o = all[i];
                if (o.state == Is.Gone)
                {
                    if (spawnBudget > 0 && settings.Respawn && now > o.back && gates.Count > 0)
                        Return(i);
                    continue;
                }
                if (o.state >= Is.Falls)
                    Fall(i, dt, now);
                else if (o.state == Is.Climbs)
                    Climb(i, now, dt);
                else if (o.state == Is.Inside)
                    Stay(i, now, dt);
                else if (!o.moved)
                    Stand(i, now, dt);
                o.moved = false;
                if (now > o.look)
                    Tidy(i, now);
                if (o.state < Is.Inside && o.at.y > Highest)
                    Highest = o.at.y;
            }
            if (now > settle)
            {
                settle = now + .1f;
                Settle(now);
            }
            Stand_in(now);
            Groan(now);
        }

        // ---- where the mountain is to be
        private const int Upper = 2; // A smaller pile on a roof.

        private void Survey(float now)
        {
            if (!field.Ready || Fighting == 0 || !settings.PileUp)
                return;
            int sides = Fighting >= settings.TwoSidesAt ? 2 : 1;
            for (int k = 0; k < mounts.Length; k++)
            {
                if (k < sides || k == Upper)
                    Look(k, sides, now);
                else if (mounts[k] != null)
                    Give_up(k);
            }
        }

        // The two great ones never come closer: in one corner they would take each other's people and room, and neither would get up.
        private const float Apart = 13;

        private bool Towards(Mountain m, Mountain other)
        {
            var along = new Vector3(m.away.z, 0, -m.away.x);
            return Vector3.Dot(player - m.foot, along) * Vector3.Dot(other.foot - m.foot, along) > 0;
        }

        private void Give_up(int k)
        {
            mounts[k].Clear();
            mounts[k] = null;                                             // it comes down by itself
            field.Centres[k] = -1;
        }

        private void Look(int k, int sides, float now)
        {
            Mountain m = mounts[k], other = k == Upper ? null : mounts[1 - k], below = mounts[0] ?? mounts[1];
            if (k == Upper && (below == null || player.y < field.ground[below.wall] + 2.4f))
            {
                if (m != null)
                    Give_up(k);                                           // whoever is up there can walk to him
                return;
            }
            if (m == null)
            {
                int best = -1;
                float least = float.MaxValue;
                float first = -1;
                if (Place.Sheer && k != Upper && !Below)
                {
                    if (Nearest(other, out var there_))
                        Found(k, there_.centre, there_.wall, there_.begin, now);
                    return;
                }
                foreach (int c in field.feet)
                {
                    if (field.ground[c] > Floor + 3 != (k == Upper) || Place.Sheer && k != Upper && !Outside(c))
                        continue;                                         // the great ones begin in the street
                    if (k == Upper && Mathf.Abs(field.ground[c] - field.ground[below.wall]) > 2)
                        continue;
                    if (first < 0)
                        first = field.far[c];
                    if (field.far[c] > first + (other == null ? 16 : 70))
                        break;
                    if (other != null && c - field.foot[c] == other.centre - other.wall)
                        continue;                                         // not on the same side of the house
                    float cost = field.far[c] + 14 * (1 - Open(c));
                    if (other != null)
                        cost += 5 * Mathf.Max(0, Apart - (Middle(c) - other.foot).magnitude);
                    if (cost < least) { least = cost; best = c; }
                }
                if (best < 0)
                    return;
                Found(k, best, field.foot[best], best, now);
                return;
            }
            // They stay with the place they have begun at, wherever on the roof he walks, as long as the way over it is not much longer than the best from there.
            float up = field.ground[m.wall] - field.ground[m.centre];
            bool good = up > 2.5f && (k == Upper || field.ground[m.centre] < Floor + 3) && field.far[m.wall] + 7 + up * 1.2f < field.far[m.centre] + 16;
            if (Place.Sheer && k != Upper && !(Below && up < 20))
                good = !Below && up >= 20 && Suits(m, other, now);
            if (good)
                m.wrong = now;
            else if (now > m.wrong + 3)
            {
                Give_up(k);                                               // the player is elsewhere
                return;
            }
            if (good && (other == null || (other.foot - m.foot).magnitude > Apart || !Towards(m, other)))
            {
                int step = m.Drift(field, player, now - m.drifted);
                if (step != 0)
                {
                    Shift(m, step, now);
                    m.Fill(field, other);
                    field.Centres[k] = m.begin;
                }
            }
            m.drifted = now;
            int people = k == Upper ? 170 : (int)(Fighting * (Place.Sheer ? .95f : .88f) / sides);
            if (m.shaped != people && field.roads[k][m.begin] < 3)
            {
                m.shaped = people;
                m.Shape(field, people, other);
            }
            int there = 0;
            foreach (int c in m.cells)
                there += Mathf.Min(count[c], m.room[c]);
            m.full = m.whole > 0 ? there / (float)m.whole : 0;
        }

        private void Found(int k, int centre, int wall, int begin, float now)
        {
            var away = new Vector3(Field.X(centre) - Field.X(wall), 0, Field.Z(centre) - Field.Z(wall)).normalized;
            mounts[k] = new Mountain { index = k, centre = centre, wall = wall, begin = begin, low = field.ground[begin], away = away, foot = Middle(centre), wrong = now, drifted = now };
            field.Centres[k] = begin;
        }

        // ---- one long wall. They want to where he is, so they build below the edge that is nearest to him, wherever he goes; and what stands before the wall
        // there, a gate, a car, is a step on the way up.
        private bool below;
        private float belowLook = -9;
        public bool Below                                                 // he is down in the street himself, or on something low in it
        {
            get
            {
                if (Time.time < belowLook + .2f)
                    return below;
                belowLook = Time.time;
                below = false;
                if (!Place.Sheer || player.y > Floor + 20)
                    return false;
                int own = Field.At(player);
                for (int dz = -6; dz <= 6 && !below; dz++)
                    for (int dx = -6; dx <= 6 && !below; dx++)
                    {
                        int c = own + dz * Field.N + dx;
                        below = c >= 0 && c < count.Length && Outside(c);
                    }
                return below;
            }
        }

        private bool Nearest(Mountain other, out (int centre, int wall, int begin, float far) found)
        {
            found = (-1, -1, -1, float.MaxValue);
            float least = float.MaxValue;
            bool up = player.y > Floor + 20;
            for (int c = 0; c < count.Length; c++)
            {
                if (Field.Rim(c) || field.ground[c] > Floor + 25)
                    continue;
                for (int s = 0; s < 4; s++)
                {
                    int out_ = s == 0 ? 1 : s == 1 ? -1 : s == 2 ? Field.N : -Field.N, w = c - out_;
                    float edge = field.ground[w];
                    if (edge < Floor + 20 || up && Mathf.Abs(edge - player.y) > 8)
                        continue;
                    float x = Field.X(w) - player.x, z = Field.Z(w) - player.z, far = Mathf.Sqrt(x * x + z * z), score = far;
                    if (score > least + 4)
                        continue;
                    if (other != null)
                    {
                        var apart = Middle(c) - other.foot;
                        if (apart.sqrMagnitude < 12 * 12)
                            continue;
                    }
                    int along = Mathf.Abs(out_) == 1 ? Field.N : 1;
                    for (int j = -4; j <= 4; j++)                         // room to both sides
                    {
                        int b = c + j * along;
                        if (b < 0 || b >= count.Length || field.ground[b] > edge - 8)
                            score += 1.5f;
                    }
                    if (field.ground[c] > Floor + 3)
                        score -= 4;                                       // so much of the way is done already
                    if (score >= least)
                        continue;
                    int begin = c;
                    for (int j = 0; j < 8 && begin >= 0 && begin < count.Length && !Outside(begin) && field.ground[begin] < Floor + 25; j++)
                        begin += out_;
                    if (begin < 0 || begin >= count.Length || !Outside(begin) || !Backed(c, w))
                        continue;
                    least = score;
                    found = (c, w, begin, far);
                }
            }
            return found.centre >= 0;
        }

        // Does it still stand where he is? One that is nearly up is finished first: over the edge they run to him.
        private bool Suits(Mountain m, Mountain other, float now)
        {
            if (now < m.looked + 1)
                return m.suits;
            m.looked = now;
            float x = Field.X(m.wall) - player.x, z = Field.Z(m.wall) - player.z, far = Mathf.Sqrt(x * x + z * z);
            m.suits = m.full > .8f || !Nearest(other, out var best) || far < best.far + 10;
            return m.suits;
        }

        // Can one walk there from the street? On the other side of a closed wall nobody gets to.
        private bool[] street;

        private bool Outside(int c)
        {
            if (street == null)
            {
                street = new bool[Field.N * Field.N];
                var next = new Queue<int>();
                int from = Field.At(Place.Street.x, Place.Street.y);
                street[from] = true;
                next.Enqueue(from);
                while (next.Count > 0)
                {
                    int a = next.Dequeue();
                    foreach (int b in new[] { a - 1, a + 1, a - Field.N, a + Field.N })
                        if (!Field.Rim(b) && !street[b] && Mathf.Abs(field.ground[b] - field.ground[a]) < .7f)
                        {
                            street[b] = true;
                            next.Enqueue(b);
                        }
                }
            }
            return street[c];
        }

        // Is there wall all the way up behind this place?
        private readonly Dictionary<int, bool> backed = new Dictionary<int, bool>();

        private bool Backed(int c, int w)
        {
            if (backed.TryGetValue(c, out bool is_))
                return is_;
            var from = Middle(c);
            var to = new Vector3(Field.X(w) - from.x, 0, Field.Z(w) - from.z).normalized;
            float up = field.ground[w] - from.y;
            is_ = true;
            for (int k = 1; k < 9 && is_; k++)
                is_ = Physics.Raycast(from + Vector3.up * (up * k / 9), to, 3, SDG.Unturned.RayMasks.LARGE | SDG.Unturned.RayMasks.MEDIUM | SDG.Unturned.RayMasks.GROUND, QueryTriggerInteraction.Ignore);
            return backed[c] = is_;
        }

        // The one a cell belongs to, and the one somebody is on his way to.
        private Mountain On(int c)
        {
            foreach (var m in mounts)
                if (m != null && m.room[c] > 0)
                    return m;
            return null;
        }

        private Mountain For(One o)
        {
            var up = mounts[Upper];
            return up != null && field.roads[Upper][o.cell] < float.MaxValue ? up : mounts[o.side] ?? mounts[1 - o.side];
        }

        // The whole mountain one cell to the side: each stack takes the place of the next, those in front first. Nobody is there at once; each climbs across in
        // his own time. Whoever stood in the way on the ground gets under it.
        private readonly List<int> stack = new List<int>();

        private void Shift(Mountain m, int step, float now)
        {
            var cells = new List<int>(m.cells);
            cells.Sort((a, b) => step > 0 ? b.CompareTo(a) : a.CompareTo(b));
            var by = new Vector3(Mathf.Abs(step) == 1 ? step * Field.Cell : 0, 0, Mathf.Abs(step) == 1 ? 0 : step / Field.N * Field.Cell);
            foreach (int c in cells)
            {
                int n = c + step;
                if (count[c] == 0 || Field.Rim(n) || Mathf.Abs(field.ground[n] - field.ground[c]) > .7f)
                    continue;
                stack.Clear();
                for (int j = top[c]; j >= 0; j = all[j].below)
                    stack.Add(j);
                top[c] = -1;
                count[c] = 0;
                high[c] = 0;
                // At the end of the wall a stack cannot move on and is still there. The next does not get on top of it, twice as high: of those that come only the ones
                // who are higher than it already find room, the others are squeezed out.
                int there = count[n] > 2 ? count[n] : 0;
                for (int k = stack.Count - 1; k >= 0; k--)
                {
                    var o = all[stack[k]];
                    if (stack.Count - 1 - k < there)
                    {
                        o.state = Is.Falls;                               // he is in no stack any more
                        o.cell = n;
                        Drop(stack[k], m.away);
                        continue;
                    }
                    o.below = top[n];
                    o.cell = n;
                    o.rank = count[n]++;
                    top[n] = stack[k];
                    Behindhand(o, by, now);
                }
                high[n] = Mountain.Tall(count[n]);
            }
            for (int i = 0; i < all.Count; i++)
            {
                var o = all[i];
                if (o.state != Is.Climbs || m.room[o.to] == 0)
                    continue;
                if (lane[o.cell] == i)
                    lane[o.cell] = -1;
                o.cell += step;
                o.to += step;
                lane[o.cell] = i;
                Behindhand(o, by, now);
            }
        }

        private static void Behindhand(One o, Vector3 by, float now)
        {
            o.lag -= by;
            o.follow = now + Random.value * .5f;
            if (o.state != Is.Heaped || o.hidden)
                return;
            if (o.frozen)
                Take(o, o.clip);
            o.freeze = now + Random.Range(1f, 2f);
        }

        // How much of the ground before this place is free, 0 to 1.
        private float Open(int c)
        {
            int free = 0, of = 0;
            for (int dz = -6; dz <= 6; dz += 2)
                for (int dx = -6; dx <= 6; dx += 2)
                {
                    int n = Mathf.Clamp(c + dz * Field.N + dx, 0, count.Length - 1);
                    of++;
                    if (Mathf.Abs(field.ground[n] - field.ground[c]) < .7f)
                        free++;
                }
            return Mathf.Min(1, free * 1.9f / of);
        }

        // ---- coming and going
        // Growth and replacements reuse the same off-screen entry points.
        private int spawnBudget;
        private void Raise()
        {
            doubles.Raise();
            while (spawnBudget > 0 && all.Count < Wanted && gates.Count > 0)
            {
                int c = Gate();
                if (c < 0)
                    break;
                all.Add(new One());
                Enter(all.Count - 1, c, Strength == 0);
                spawnBudget--;
            }
        }

        private void Return(int i)
        {
            if (gates.Count == 0)
                return;
            int c = Gate();
            spawnBudget--;
            if (c >= 0) Enter(i, c, Strength == 0);
        }

        private void Enter(int i, int c, bool waiting)
        {
            var o = all[i];
            byte Of(int k)
            {
                var slot = LevelZombies.tables[0].slots[k];
                return (byte)(Random.value < slot.chance ? Random.Range(0, slot.table.Count) : slot.table.Count);
            }
            o.sleeps = false;
            o.stops = 0;
            o.id = NewId(i);
            o.side = i & 1;
            o.slid = 0;
            o.tired = 1;
            o.back = 0;
            o.moved = false;
            Living++;
            o.place = -1;
            o.shirt = Of(0);
            o.trousers = Of(1);
            o.shade = Random.Range(.82f, 1.05f);
            o.maximum = o.left = (ushort)(settings.Health > 0 ? settings.Health : Mathf.Max(1, (int)LevelZombies.tables[0].health));
            o.jitter = new Vector3(Random.Range(-.2f, .2f), 0, Random.Range(-.2f, .2f));
            o.bulge = o.lag = Vector3.zero;
            o.dent = 0;
            o.phase = Random.value * 10;
            o.speed = settings.Speed;
            o.run = Slow + Random.Range(0, 4);
            o.wait = Idle + Random.Range(0, 3);
            o.clip = o.wait;                                              // never without one: whoever has just come may be aimed at in the same moment
            o.turned = -9;
            o.moment = o.phase % 1;
            o.began = Time.time;
            o.rate = 1;
            o.frozen = o.hidden = false;
            o.busy = o.hit = 0;
            o.next = Time.time + Random.value * .3f;
            o.look = Time.time + Random.value * .3f;
            Push(i, c);
            o.at = Spot(o);
            o.turn = Quaternion.Euler(0, Mathf.Atan2(player.x - o.at.x, player.z - o.at.z) * Mathf.Rad2Deg, 0);
            if (waiting) Doze(o);
            else Join(o);
            HordeApi.Notify(Change.Spawned, Read(o));
        }

        // They come from the ground at the edge of the town, not from in front of the player's eyes.
        private void Gates()
        {
            gateLook = Time.time;
            backed.Clear();
            street = null;
            gates.Clear();
            for (int k = 0; k < 6000 && gates.Count < 2000; k++)
            {
                float a = Random.value * Mathf.PI * 2, r = Random.Range(Mathf.Max(settings.SpawnMin, settings.SpawnMax * .65f), settings.SpawnMax);
                int c = Field.At(Place.X + Mathf.Sin(a) * r, Place.Z + Mathf.Cos(a) * r);
                if (CanSpawn(c))
                    gates.Add(c);
            }
            Hide();
        }

        public readonly float Floor;

        // A free one, or -1: whoever finds none waits until those before him have run on.
        private int Gate()
        {
            var from = hidden.Count >= 40 ? hidden : gates;
            for (int k = 0; k < 12; k++)
            {
                int c = from[Random.Range(0, from.Count)];
                if (count[c] == 0 && CanSpawn(c))
                    return c;
            }
            return -1;
        }

        // ---- the stacks
        private Vector3 Middle(int c) => new Vector3(Field.X(c), field.ground[c], Field.Z(c));
        private float Top(int c) => field.ground[c] + high[c];
        private float Feet(One o) => field.ground[o.cell] + Mountain.At(o.rank, count[o.cell]);

        private Vector3 Spot(One o) => new Vector3(Field.X(o.cell) + o.jitter.x + o.bulge.x + o.lag.x, Feet(o) - o.dent, Field.Z(o.cell) + o.jitter.z + o.bulge.z + o.lag.z);

        private void Push(int i, int c)
        {
            var o = all[i];
            if (top[c] >= 0)
                all[top[c]].dent = .16f;                                  // the one below gives way under him
            o.state = Is.Heaped;
            o.below = top[c];
            o.cell = c;
            o.rank = count[c]++;
            top[c] = i;
            high[c] = Mountain.Tall(count[c]);
        }

        private void Leave(int i)
        {
            var o = all[i];
            if (o.state == Is.Heaped)
            {
                int c = o.cell;
                if (top[c] == i)
                    top[c] = o.below;
                else
                    for (int j = top[c]; j >= 0; j = all[j].below)
                    {
                        all[j].rank--;
                        if (all[j].below != i)
                            continue;
                        all[j].below = o.below;
                        break;
                    }
                count[c]--;
                high[c] = Mountain.Tall(count[c]);
                o.state = Is.Falls;                                       // until somebody says what else he does
            }
            else if (o.state == Is.Inside)
                Out(i);
            o.below = -1;
            o.bulge = Vector3.zero;
        }

        // One is killed: of those who stood on him many lose their hold.
        private void Lose(int i)
        {
            var o = all[i];
            if (o.state == Is.Heaped && top[o.cell] != i)
            {
                int c = o.cell;
                var above = new List<int>();
                for (int j = top[c]; j >= 0 && j != i; j = all[j].below)
                    if (all[j].rank < o.rank + 16 && Random.value < .3f)
                        above.Add(j);
                Leave(i);
                foreach (int j in above)
                    Drop(j, Down(c));
            }
            else
                Leave(i);
        }

        private Vector3 Down(int c) => (On(c) ?? Mount) is Mountain m ? m.Down(c) : Quaternion.Euler(0, Random.Range(0, 360), 0) * Vector3.forward;

        private void Drop(int i, Vector3 away)
        {
            var o = all[i];
            Leave(i);
            o.state = Is.Falls;
            o.move = away * Random.Range(1.5f, 4.2f) + new Vector3(Random.Range(-1f, 1f), Random.Range(0f, 2f), Random.Range(-1f, 1f));
            o.spin = Random.Range(-260f, 260f);
            Take(o, Flail);
        }

        // Down, and down the side of the mountain from one ledge to the next, until there is a place to lie.
        private void Fall(int i, float dt, float now)
        {
            var o = all[i];
            if (o.state == Is.Flung && o.back > 0)                       // dead, and down
            {
                if (now > o.back)
                {
                    Rows(o, now, out float row, out _, out _);
                    dead.Lay(o.at, o.turn, row, o.shirt, o.trousers, o.shade, now);
                    o.state = Is.Gone;
                    o.back = now + settings.RespawnDelay;
                }
                return;
            }
            o.move.y -= Gravity * dt;
            if (Fall_inside(i, dt, now))
                return;
            var to = o.at + o.move * dt;
            int c = Field.At(to), was = Field.At(o.at);
            if (field.ground[c] > o.at.y + .5f)                          // a wall
            {
                o.move = new Vector3(-o.move.x * .3f, o.move.y, -o.move.z * .3f);
                to = new Vector3(o.at.x, to.y, o.at.z);
                c = was;
            }
            float floor = Top(c);
            if (to.y > floor + .05f)
            {
                o.at = to;
                o.turn = Quaternion.AngleAxis(o.spin * dt, o.turn * Vector3.right) * o.turn;
                return;
            }
            int low = Lowest(c);
            if (Top(low) < floor - 1.4f && Random.value < .85f && o.slid++ < 9)
            {
                var out_ = (Middle(low) - Middle(c));
                out_.y = 0;
                o.move = out_.normalized * Random.Range(2f, 4f) + Vector3.up * Random.Range(.5f, 2.2f);
                o.at.y = Mathf.Max(o.at.y, floor + .1f);
                if (top[c] >= 0)
                    all[top[c]].dent = .2f;
                return;
            }
            if (o.state == Is.Flung)
            {
                o.at = new Vector3(to.x, floor - .08f + (count[c] == 0 ? dead.On(c) : 0), to.z);
                o.turn = Dead.Askew(Random.Range(0f, 360f));
                o.back = now + Random.Range(1.5f, 3.5f);
                Take(o, Squash);
                Still(o, now);
                return;
            }
            o.slid = 0;
            Push(i, count[c] > 2 && Top(low) < floor ? low : c);
            Take(o, Squash);
            o.turn = Quaternion.Euler(0, Random.Range(0f, 360f), 0);
            o.next = Time.time + Random.Range(.4f, 1f);                // he lies there for a moment
        }

        private int Lowest(int c)
        {
            int best = c;
            float low = float.MaxValue;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int n = c + dz * Field.N + dx;
                    if (Field.Rim(n))
                        continue;
                    float h = Top(n);
                    if (h < low) { low = h; best = n; }
                }
            return best;
        }

        // Those who bear others only follow their place, which nobody changes meanwhile: that is done by all cores at once, before the rest decide one after another.
        private readonly Team team = new Team();
        private readonly Action<int, int, int> carry, paint;
        private float stamp, step;

        private void Carry(int part, int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                var o = all[i];
                if (o.state != Is.Heaped || top[o.cell] == i || o.hit > 0)
                    continue;
                Stand(i, stamp, step);
                o.moved = true;
            }
        }

        // ---- one who stands, runs or lies in a stack
        private void Stand(int i, float now, float dt)
        {
            var o = all[i];
            bool upper = top[o.cell] == i;
            if (o.lag != Vector3.zero && now > o.follow)
                o.lag = Vector3.MoveTowards(o.lag, Vector3.zero, .85f * dt);
            if (o.dent > .001f)
                o.dent = Mathf.MoveTowards(o.dent, 0, .35f * dt);
            var spot = Spot(o);
            if (upper && !o.sleeps && now >= o.next && field.Ready && (o.at - spot).sqrMagnitude < .05f && !Settles(i))
            {
                if (Strike(o, now))
                    return;
                if (now >= o.busy && Decide(i, now))
                {
                    if (o.state != Is.Heaped)
                        return;
                    spot = Spot(o);
                }
            }
            if (o.hit > 0 && now >= o.hit)
                Land(o);
            if (o.hidden)
            {
                o.at = spot;                                              // nobody sees him; he is put right when he comes to light
                return;
            }
            if (o.rank > 0)
            {
                // The higher, the more it sways.
                float up = Mathf.Clamp(o.at.y - Floor, 0, 40) * .0035f;
                spot += new Vector3(Mathf.Sin(now * 1.1f + o.at.y * .12f) * up, 0, Mathf.Sin(now * .8f + o.at.y * .1f + 1) * up);
            }
            var way = spot - o.at;
            float left = way.sqrMagnitude;
            if (left < 1e-5f)
                return;
            float speed = !upper ? 1.4f + Mathf.Abs(way.y) * 3 : way.y < -1.2f ? Mathf.Max(8, -way.y * 4) : way.y > .2f ? 3.2f : o.speed * o.tired;
            o.at = Vector3.MoveTowards(o.at, spot, speed * dt);
            if (left > .01f && upper)
            {
                float flat = Mathf.Sqrt(way.x * way.x + way.z * way.z);
                if (flat > .05f)
                {
                    float pitch = o.clip == Scramble ? -Mathf.Atan2(way.y, flat) * Mathf.Rad2Deg * .6f : 0;
                    o.turn = Quaternion.Slerp(o.turn, Quaternion.Euler(Mathf.Clamp(pitch, -40, 35), Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg, 0), 11 * dt);
                }
            }
        }

        // How far it is from here to where he wants to: to the mountain while he is below, then to the player.
        private float Way(int c, Mountain m) => m != null && field.roads[m.index][c] < float.MaxValue ? field.roads[m.index][c] : field.far[c];

        // How much is won by going from one to the other: both on the way to the mountain, or both on the way to him, never one against the other. Who had come over
        // the edge would else jump down again, because the foot of the mountain is nearer to the street than he is to the player.
        private float Nearer(int c, int n, Mountain m)
        {
            if (m != null)
            {
                float[] road = field.roads[m.index];
                if (road[c] < float.MaxValue && road[n] < float.MaxValue)
                    return road[c] - road[n];
            }
            return field.far[c] - field.far[n];
        }

        private const float Over = 3.4f;

        private bool Decide(int i, float now)
        {
            var o = all[i];
            int c = o.cell;
            var m = On(c) ?? For(o);
            bool on = m != null && m.room[c] > 0;
            float stand = Feet(o), best = .05f;
            if (Door(i, c, stand, on))
                return true;
            int to = -1;
            bool climb = false, crowd = false;
            float aside = -9;
            int beside = -1;
            int full = on ? m.Limit(c) : 1;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int n = c + dz * Field.N + dx;
                    if (n == c || Field.Rim(n))
                        continue;
                    float ground = field.ground[n], up = Top(n) - stand;
                    bool there = m != null && m.room[n] > 0, step = up > Field.Step;
                    if (step && (dx != 0 && dz != 0 || lane[c] >= 0 && all[lane[c]].state == Is.Climbs && all[lane[c]].cell == c && all[lane[c]].height < stand + Behind))
                        continue;                                         // one after the other
                    if (dx != 0 && dz != 0 && (field.ground[c + dx] - stand > Field.Step || field.ground[c + dz * Field.N] - stand > Field.Step))
                        continue;
                    float gain;
                    if (Place.Sheer && on && !there && ground < m.low + m.top - 4 && m.full < .98f)
                        continue;                                         // off to the side of it there is no way up
                    if (on && !there && ground > stand - Field.Step && ground > field.ground[c] + 2.4f)
                    {
                        if (up > Over || count[n] > 1)                    // over the edge of the wall, the last of it by his own arms
                            continue;
                        gain = 5;
                    }
                    else if (there)
                    {
                        int limit = m.Limit(n);
                        float inward = m.Out(c) - m.Out(n);
                        if (!on)                                          // from the street towards it; from the roof only if the player is below
                            inward = Nearer(c, n, m);
                        if (!on && inward <= 0)
                            continue;
                        const float climbable = 20;
                        if (count[n] >= limit + (inward > 0 ? 2 : 0) || up > climbable)
                        {
                            crowd = true;
                            continue;
                        }
                        gain = inward + (count[n] < limit ? .6f : 0);
                        if (on && inward < 0 && !(count[c] > full && count[n] < limit))
                            continue;                                     // outward only from where there are too many
                        if (on && inward < 0)
                            gain = .3f + inward * .1f;
                    }
                    else
                    {
                        if (up > 2.2f || step && ground - stand < Field.Step)
                            continue;
                        if (count[n] > 0 && up > -.05f)
                        {
                            crowd = true;
                            continue;                                     // on open ground nobody climbs on another
                        }
                        if (on && ground < field.ground[c] + 1 && m.full < .98f)
                            continue;                                     // who is on the mountain does not run off
                        gain = Nearer(c, n, m);
                    }
                    float x = Field.X(n) - player.x, z = Field.Z(n) - player.z;
                    if (x * x + z * z < .7f && Mathf.Abs(ground - player.y) < 2)
                        continue;                                         // the player stands there
                    if (rules.MoveScore != null)
                    {
                        gain = rules.MoveScore(Read(o), Middle(n), gain);
                        if (float.IsNaN(gain) || float.IsInfinity(gain)) continue;
                    }
                    gain += Random.value * .15f;
                    if (gain > best) { best = gain; to = n; climb = step; }
                    else if (!on && !there && count[n] == 0 && !step && gain > -1.3f && gain > aside) { aside = gain; beside = n; }
                }
            if (to < 0 && beside >= 0 && crowd && Random.value < .22f)
                to = beside;                                              // no way through: round the others
            if (to < 0)
            {
                // Too many on this place, and it can bear no more: he slides off.
                if (m != null && on && count[c] > full + 12 || !on && count[c] > 3)
                {
                    Drop(i, Down(c));
                    return true;
                }
                if (Place.Sheer && m != null && !on && field.ground[c] > m.low + 3 && field.ground[c] < m.low + m.top - 4 && field.roads[m.index][c] > 1e6f && Random.value < .1f)
                {
                    Drop(i, (Middle(m.begin) - Middle(c)).normalized);    // left on a step from which it goes no further: down again
                    return true;
                }
                o.next = now + Random.Range(.12f, .3f);
                bool ground = o.rank == 0;
                Take(o, on && !ground ? Reach : crowd ? Shove : o.wait);
                if (crowd && ground)                                       // they push each other about
                    o.jitter = new Vector3(Mathf.Clamp(o.jitter.x + Random.Range(-.12f, .12f), -.26f, .26f), 0, Mathf.Clamp(o.jitter.z + Random.Range(-.12f, .12f), -.26f, .26f));
                var see = (on ? m.foot : player) - o.at;
                if (see.x * see.x + see.z * see.z > .04f)
                    o.turn = Quaternion.Slerp(o.turn, Quaternion.Euler(0, Mathf.Atan2(see.x, see.z) * Mathf.Rad2Deg, 0), .5f);
                return false;
            }
            float goes = Top(to) - stand;
            if (goes < -3)
            {
                Drop(i, new Vector3(Field.X(to) - o.at.x, 0, Field.Z(to) - o.at.z).normalized);
                return true;
            }
            if (climb)
            {
                Leave(i);
                o.state = Is.Climbs;
                o.to = to;
                o.height = stand;
                o.tired = Random.Range(.8f, 1.25f);
                lane[c] = i;
                Take(o, Climbing);
                return true;
            }
            Leave(i);
            o.tired = on ? Random.Range(.7f, 1.05f) : 1;
            Push(i, to);
            Take(o, goes > .25f || o.rank > 0 ? Scramble : o.run);
            return true;
        }

        // ---- one who climbs from his cell up the side of the next stack
        private void Climb(int i, float now, float dt)
        {
            var o = all[i];
            int c = o.cell, n = o.to;
            float over = Top(n);
            if (Sill(i, o))
                return;
            if (over < o.height - (Place.Sheer ? 4.5f : 1.6f) || Random.value < .006f * dt)
            {
                Slipped++;
                Drop(i, (Middle(c) - Middle(n)).normalized);              // what he held on to is gone, or he slips
                return;
            }
            // By pulls: quick when he draws himself up, hardly at all when he reaches out.
            float pull = Mathf.Max(0, Mathf.Sin((now + o.phase) * Mathf.PI * 5)) * 4.8f + .7f;
            float to = o.height + pull * settings.ClimbScale * 1.55f * o.tired * dt;
            if (to >= over - .55f)
            {
                var m = On(n);
                if (count[n] < (m == null ? 2 : m.Limit(n) + 4))
                {
                    if (lane[c] == i)
                        lane[c] = -1;
                    Push(i, n);
                    o.tired = .6f;
                    o.next = 0;
                    Take(o, Scramble);
                    return;
                }
                to = Mathf.Max(o.height - .3f * dt, Mathf.Min(o.height, over - .55f));
                Take(o, Cling);
                if (Random.value < .22f * dt)
                {
                    Drop(i, (Middle(c) - Middle(n)).normalized);
                    return;
                }
            }
            else
                Take(o, Climbing);
            o.height = to;
            Vector3 a = Middle(c), b = Middle(n), d = b - a;
            d.y = 0;
            d.Normalize();
            if (o.lag != Vector3.zero && now > o.follow)
                o.lag = Vector3.MoveTowards(o.lag, Vector3.zero, .85f * dt);
            a += o.lag;
            b += o.lag;
            var side = new Vector3(d.z, 0, -d.x);
            var spot = new Vector3((a.x * .62f + b.x * .38f), o.height, (a.z * .62f + b.z * .38f)) + side * (o.jitter.x * 1.3f + Mathf.Sin((now + o.phase) * Mathf.PI * 2.5f) * .06f);
            o.at = Vector3.MoveTowards(o.at, spot, 5 * settings.ClimbScale * dt);
            o.turn = Quaternion.Slerp(o.turn, Quaternion.LookRotation(d) * Quaternion.Euler(-6, 0, Mathf.Sin((now + o.phase) * Mathf.PI * 2.5f) * 7), 9 * dt);
        }

        // ---- the player
        private bool Strike(One o, float now)
        {
            if (!alive || now < o.busy)
                return false;
            var d = player - o.at;
            if (d.x * d.x + d.z * d.z > settings.Reach * settings.Reach || Mathf.Abs(d.y) > 2.1f)
                return false;
            o.turn = Quaternion.Euler(0, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 0);
            int blow = Random.Range(0, 5);
            Take(o, Blow + blow);
            o.busy = now + settings.AttackInterval * Random.Range(.9f, 1.1f);
            o.hit = now + .4f;
            return true;
        }

        private void Land(One o)
        {
            o.hit = 0;
            if (Time.time < struck)
                return;                                                   // however many press round him, a blow at a time lands
            var who = Player.LocalPlayer;
            var d = player - o.at;
            float reach = settings.Reach + .2f;
            if (!alive || settings.DamageScale == 0 || !who || d.x * d.x + d.z * d.z > reach * reach || Mathf.Abs(d.y) > 2.3f)
                return;
            struck = Time.time + settings.HitInterval;
            float harm = LevelZombies.tables[0].damage * Provider.modeConfigData.Zombies.Damage_Multiplier * settings.DamageScale;
            if (rules.MeleeDamage != null) harm = rules.MeleeDamage(Read(o), harm);
            if (!(harm > 0)) return;
            harm = Mathf.Min(255, harm);
            DamageTool.damage(who, EDeathCause.ZOMBIE, ELimb.SPINE, Provider.server, d.normalized, harm, 1, out _);
        }

        // ---- what they look like
        private static float Moment(One o, float now) => o.frozen ? o.moment : o.moment + (now - o.began) * o.rate / Crowd.Lengths[o.clip];

        // The two rows of the table he is between, and how far.
        private static void Rows(One o, float now, out float one, out float two, out float between)
        {
            const int n = Crowd.Frames;
            float m = Moment(o, now), f;
            int first = o.clip * n, a, b;
            if (Crowd.Once(o.clip))
            {
                f = Mathf.Min(m, 1) * (n - 1);
                a = (int)f;
                b = Mathf.Min(a + 1, n - 1);
            }
            else
            {
                f = (m - Mathf.Floor(m)) * n;
                a = Mathf.Min((int)f, n - 1);
                b = a + 1 == n ? 0 : a + 1;
            }
            between = f - a;
            one = first + a;
            two = first + b;
            float over = (now - o.turned) * 6;                            // out of the movement before
            if (over < 1)
            {
                one = o.was;
                if (between < .5f)
                    two = first + a;
                between = over;
            }
        }

        private static void Take(One o, int clip)
        {
            if (o.clip == clip && !o.frozen && !Crowd.Once(clip))
                return;
            float now = Time.time;
            bool same = o.clip == clip;
            if (o.clip >= 0 && !same)
            {
                Rows(o, now, out float one, out float two, out float between);
                o.was = (int)(between < .5f ? one : two);
                o.turned = now;
            }
            float m = same && o.frozen ? o.moment : clip == Climbing ? (now + o.phase) * 1.25f % 1 : Crowd.Once(clip) ? 0 : o.phase % 1;
            o.clip = clip;
            o.moment = m;
            o.began = now;
            o.rate = clip == Climbing ? o.tired : clip == Scramble ? .9f : 1;
            o.frozen = false;
            o.freeze = 0;
        }

        private static void Still(One o, float now)
        {
            o.moment = Moment(o, now) % 1;
            o.frozen = true;
        }

        // Now and then: whoever bears others takes hold, and whoever cannot be seen is not drawn.
        private void Tidy(int i, float now)
        {
            var o = all[i];
            o.look = now + Random.Range(.2f, .35f);
            if (o.state != Is.Heaped || top[o.cell] == i)
            {
                o.bulge = Vector3.zero;
                o.hidden = false;
                return;
            }
            int out_ = Side(o);
            bool deep = out_ < 0;
            if (deep)
            {
                if (!o.hidden)
                    Still(o, now);
                o.hidden = true;
                o.bulge = Vector3.zero;
                return;
            }
            o.hidden = false;
            var d = Middle(out_) - Middle(o.cell);
            d.y = 0;
            d.Normalize();
            if (o.bulge == Vector3.zero || Vector3.Dot(o.bulge, d) < 0)
            {
                // On the side of the mountain: the lowest crouch and bear, some are pressed flat, the rest hold on with their faces to it.
                o.bulge = d * Random.Range(.05f, .34f);
                float r = Random.value;
                int pose = o.rank < 3 ? r < .6f ? Brace : Squash : r < .72f ? Cling : r < .88f ? Squash : Brace;
                Take(o, pose);
                float yaw = Mathf.Atan2(-d.x, -d.z) * Mathf.Rad2Deg;
                o.turn = pose == Cling ? Quaternion.Euler(Random.Range(-4f, 22f), yaw + Random.Range(-28f, 28f), Random.Range(-34f, 34f))
                    : Quaternion.Euler(Random.Range(-25f, 20f), yaw + (Random.value < .4f ? 180 : 0) + Random.Range(-50f, 50f), Random.Range(-20f, 20f));
                o.freeze = now + Random.Range(.5f, 3f);
            }
            else if (o.frozen)
            {
                if (Random.value < .10f)                                  // he stirs
                {
                    Take(o, o.clip);
                    o.freeze = now + Random.Range(1f, 2.6f);
                }
            }
            else if (now > o.freeze)
                Still(o, now);
        }

        // The neighbouring cell from which he can be seen, or -1: the lowest one beside him.
        private int Side(One o)
        {
            float mine = Feet(o) + .75f, low = float.MaxValue;
            int best = -1, c = o.cell;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int n = c + dz * Field.N + dx;
                    float h = Top(n);
                    if (n != c && h < mine && h < low) { low = h; best = n; }
                }
            return best;
        }

        public void Show(Camera camera)
        {
            if (crowd == null || !crowd.Ready)
                return;
            float now = Time.time;
            crowd.Begin(camera);
            stamp = now;
            team.Do(Mathf.Min(all.Count, Crowd.Living), paint);
            dead.Show(crowd, now);
            crowd.End();
        }

        private void Paint(int part, int from, int to)
        {
            crowd.Open(part, from);
            float now = stamp;
            for (int i = from; i < to; i++)
            {
                var o = all[i];
                if (o.state == Is.Gone || o.hidden || o.clip < 0)
                    continue;
                Rows(o, now, out float one, out float two, out float between);
                crowd.Add(part, o.at, o.turn, 1, one, two, between, o.shirt, o.trousers, o.shade, o.state == Is.Flung ? .5f + o.phase * .03f : o.left < o.maximum ? .3f + o.phase * .02f : 0);
            }
        }

        // ---- those of the game who stand in for them
        private void Part(One o)
        {
            if (o.twin == null)
                return;
            doubles.Rest(o.twin);
            o.twin = null;
        }

        private void Stand_in(float now)
        {
            blasts.Clear();
            doubles.Fuses(blasts);
            foreach (var (at, reach) in blasts)
                Blast(at, reach);
            if (now > choose)
            {
                choose = now + settings.HitboxInterval;
                Choose();
            }
            foreach (var d in doubles.all)
                if (d.who >= 0)
                {
                    var o = all[d.who];
                    if (o.state == Is.Gone || o.state == Is.Flung)
                    {
                        Part(o);
                        continue;
                    }
                    var to = player - o.at;
                    doubles.Follow(d, o.at, o.turn, o.clip, Moment(o, now) % 1, o.frozen, o.state == Is.Heaped && top[o.cell] == d.who && to.sqrMagnitude < 9);
                }
        }

        private static readonly Comparison<(float score, int who)> nearest = (a, b) => a.score.CompareTo(b.score);

        // Who may be hit next.
        private void Choose()
        {
            near.Clear();
            var who = Player.LocalPlayer;
            bool aims = who && !who.life.isDead;
            Vector3 eye = aims ? who.look.aim.position : player, sight = aims ? who.look.aim.forward : Vector3.zero;
            for (int i = 0; i < all.Count; i++)
            {
                var o = all[i];
                o.wanted = false;
                if (o.state == Is.Gone || o.state == Is.Flung)
                    continue;
                float score = float.MaxValue, x = o.at.x - eye.x, y = o.at.y + .9f - eye.y, z = o.at.z - eye.z, d = x * x + y * y + z * z;
                if (!o.hidden)
                {
                    if (d < 81)
                        score = Mathf.Sqrt(d);
                    if (aims)
                    {
                        float t = x * sight.x + y * sight.y + z * sight.z;
                        if (t > 0 && t < 300)
                        {
                            float off = Mathf.Sqrt(Mathf.Max(0, d - t * t)), wide = .9f + .022f * t;
                            if (off < wide)
                                score = Mathf.Min(score, 9 + off / wide * 10 + t * .05f);
                        }
                    }
                }
                if (score < float.MaxValue)
                    near.Add((score, i));
            }
            if (near.Count > settings.Hitboxes)
                near.Sort(nearest);
            int n = Mathf.Min(near.Count, settings.Hitboxes);
            for (int k = 0; k < n; k++)
                all[near[k].who].wanted = true;
            foreach (var d in doubles.all)
                if (d.who >= 0 && !all[d.who].wanted)
                    Part(all[d.who]);
            int free = 0;
            for (int k = 0; k < n; k++)
            {
                var o = all[near[k].who];
                if (o.twin != null)
                    continue;
                while (free < doubles.all.Count && (doubles.all[free].who >= 0))
                    free++;
                if (free == doubles.all.Count)
                    break;
                o.twin = doubles.all[free];
                doubles.Take(o.twin, near[k].who, o.id, o.shirt, o.trousers);
            }
        }

        private readonly Dead dead;

        private void Fling(One o, Vector3 move)
        {
            o.sleeps = false;
            o.stops = 0;
            o.state = Is.Flung;
            o.hidden = false;
            o.back = 0;
            o.move = move;
            o.spin = Random.Range(-500f, 500f);
            Take(o, Flail);
        }

        // Something has gone off among them. It spreads to all sides, and every body it meets takes some of what goes that way: those outside are killed and
        // thrown, those behind them wounded or only shaken off, those deep inside feel nothing. What stood over the hole then has nothing to stand on (Settle).
        private const int Ways = 64;
        private readonly float[] force = new float[Ways];
        private static readonly Vector3[] ways = Sphere();
        private readonly List<(float far, int who)> hit = new List<(float, int)>();
        private static readonly Comparison<(float far, int who)> closest = (a, b) => a.far.CompareTo(b.far);

        private static Vector3[] Sphere()
        {
            var v = new Vector3[Ways];
            for (int i = 0; i < Ways; i++)
            {
                float y = 1 - 2 * (i + .5f) / Ways, r = Mathf.Sqrt(1 - y * y), a = i * 2.39996f;
                v[i] = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
            }
            return v;
        }

        public int Blast(Vector3 at, float reach)
        {
            Startle(at, reach * 2);
            hit.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                var o = all[i];
                if (o.state == Is.Gone || o.state == Is.Flung)
                    continue;
                float far = (o.at + Vector3.up * .5f - at).sqrMagnitude;
                if (far < reach * reach)
                    hit.Add((Mathf.Sqrt(far), i));
            }
            if (hit.Count > 0) Alert(at);
            hit.Sort(closest);
            for (int w = 0; w < Ways; w++)
                force[w] = 1;
            int n = 0;
            foreach (var (far, i) in hit)
            {
                var o = all[i];
                var d = (o.at + Vector3.up * .5f - at) / Mathf.Max(far, .05f);
                float seen = Mathf.Min(1, .75f / Mathf.Max(far, .4f)), cone = Mathf.Cos(Mathf.Atan(seen)), sum = 0;      // how wide he stands in the way
                int of = 0, near_ = 0;
                float most = -1;
                for (int w = 0; w < Ways; w++)
                {
                    float c = Vector3.Dot(ways[w], d);
                    if (c > most) { most = c; near_ = w; }
                    if (c < cone)
                        continue;
                    sum += force[w];
                    of++;
                    force[w] *= .84f;
                }
                if (of == 0)
                {
                    sum = force[near_];
                    of = 1;
                    force[near_] *= .92f;
                }
                float power = sum / of * (1 - .7f * far / reach);
                int cell = o.state == Is.Heaped ? o.cell : -1;
                int amount = power > .20f + Random.value * .08f ? o.left :
                    power > .07f ? Mathf.Min(o.left - 1, Mathf.CeilToInt(power * 300)) : 0;
                if (amount == 0 || (amount = ScaleDamage(o, amount)) <= 0) continue;
                if (amount >= o.left)
                {
                    var way = (d + Vector3.up * .5f).normalized * (3 + 9 * power) + new Vector3(Random.Range(-1f, 1f), Random.Range(0f, 2f), Random.Range(-1f, 1f));
                    n++;
                    Kill(i, way);
                }
                else
                {
                    Hurt(i, amount);
                    if (o.state == Is.Climbs || cell >= 0 && top[cell] == i && o.rank > 0 && Random.value < power * 4)
                        Drop(i, (d + Down(cell >= 0 ? cell : o.cell)).normalized);
                }
            }
            return n;
        }

        // ---- what has lost its footing
        private readonly float[] shaken = new float[Field.N * Field.N];
        private float settle;

        // For a few seconds after a blow or a death the slope there may slide. What slides carries that on to the places beside it, but not for longer: else those who
        // climb up again would slide down again and keep it going for ever, and the mountain would stay at half its height.
        private void Shake(int c) => Shake(c, Time.time + 4);

        private void Shake(int c, float until)
        {
            for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int n = c + dz * Field.N + dx;
                    if (n >= 0 && n < shaken.Length)
                        shaken[n] = Mathf.Max(shaken[n], until);
                }
        }

        // Round a hole each stack may stand only so much higher than those beside it further out as the shape of the mountain wants, and a little more. What is
        // above that slides, some at a time, and then those further in have less to lean on in their turn.
        private void Settle(float now)
        {
            foreach (var m in mounts)
                if (m != null)
                    Settle(m, now);
        }

        private void Settle(Mountain m, float now)
        {
            foreach (int c in m.cells)
            {
                if (shaken[c] < now || count[c] < 3)
                    continue;
                float mine = m.Out(c), lean = 0;
                int beside = 0;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int n = c + dz * Field.N + dx;
                        if (m.room[n] == 0 || m.Out(n) <= mine + .1f)
                            continue;
                        beside++;
                        lean += high[n] + (Mountain.Tall(m.room[c]) - Mountain.Tall(m.room[n])) * Mathf.Max(.25f, m.full) * 1.15f + 1.2f;
                    }
                if (beside == 0)
                    continue;
                lean /= beside;
                float over = high[c] - lean;
                if (over < .4f)
                    continue;
                int fall = Mathf.Clamp((int)(over / 1.2f) + 1, 1, 6);
                for (int k = 0; k < fall && top[c] >= 0; k++)
                {
                    var down = Down(c);
                    Drop(top[c], down);
                }
                Shake(c, shaken[c]);
            }
        }

        private void Groan(float now)
        {
            if (now < groan || all.Count == 0 || Dedicator.IsDedicatedServer || ZombieManager.roars == null)
                return;
            groan = now + Mathf.Clamp(24f / all.Count, .09f, .8f);
            var o = all[Random.Range(0, all.Count)];
            if (o.state == Is.Gone || (o.at - player).sqrMagnitude > 45 * 45)
                return;
            var clip = ZombieManager.roars[Random.Range(0, ZombieManager.roars.Length)];
            var sound = new OneShotAudioParameters(o.at, clip) { volume = .5f, pitch = Random.Range(.85f, 1.1f) };
            sound.SetLinearRolloff(1, 45);
            sound.Play();
        }

        public void Drop()
        {
            doubles.Drop();
            crowd.Drop();
        }
    }
}
