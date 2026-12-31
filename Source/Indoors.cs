using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ZombieCore
{
    // Those who have got into the house. One to a place; they go from place to place, jump down the shaft and climb up it, and come out again where the way
    // to the player leads out.
    internal sealed partial class Horde
    {
        private int[] held;                                               // who is at each place, or -1
        public int Within { get; private set; }                           // how many there are

        private void Nobody_in()
        {
            Within = 0;
            if (held != null)
                for (int p = 0; p < held.Length; p++)
                    held[p] = -1;
        }

        private bool House()
        {
            if (field.rooms == null || field.inner == null)
                return false;
            if (held == null)
            {
                held = new int[field.rooms.places.Count];
                Nobody_in();
            }
            return true;
        }

        private void In(int i, int p)
        {
            var o = all[i];
            Leave(i);
            o.state = Is.Inside;
            o.place = p;
            o.cell = field.rooms.places[p].cell;
            o.hidden = false;
            o.bulge = o.lag = Vector3.zero;
            o.tired = 1;
            o.next = 0;
            if (held[p] < 0)
                held[p] = i;
            Within++;
            Take(o, o.run);
        }

        private void Out(int i)
        {
            var o = all[i];
            if (held[o.place] == i)
                held[o.place] = -1;
            o.place = -1;
            o.state = Is.Falls;
            Within--;
        }

        // From the street through a door or over a low sill, from the roof by its little house; and off the mountain by a window, if he is in there himself.
        private bool Door(int i, int c, float stand, bool on)
        {
            if (!House())
                return false;
            if (field.rooms.entries.TryGetValue(c, out var doors))
                foreach (int p in doors)
                    if (held[p] < 0 && field.inner[p] < field.far[c] && Mathf.Abs(field.rooms.places[p].y - stand) < 1.6f)
                    {
                        In(i, p);
                        return true;
                    }
            return on && Window(i, c, stand, 1.5f);
        }

        private bool Window(int i, int c, float height, float reach)
        {
            if (field.Indoors && field.rooms.sills.TryGetValue(c, out var sills))
                foreach (int p in sills)
                    if (held[p] < 0 && field.inner[p] < float.MaxValue && Mathf.Abs(field.rooms.places[p].y - height) < reach)
                    {
                        In(i, p);
                        return true;
                    }
            return false;
        }

        // One who climbs past an open window behind which the player is.
        private bool Sill(int i, One o)
        {
            if (!field.Indoors || !House())
                return false;
            int lane_ = o.cell;
            if (!Window(i, o.to, o.height, .8f) && !Window(i, o.cell, o.height, .8f))
                return false;
            if (lane[lane_] == i)
                lane[lane_] = -1;
            return true;
        }

        private void Stay(int i, float now, float dt)
        {
            var o = all[i];
            var rooms = field.rooms;
            var spot = rooms.Spot(o.place) + o.jitter * .9f;
            var way = spot - o.at;
            if (way.sqrMagnitude < .05f && now >= o.next && now >= o.busy)
            {
                if (Strike(o, now))
                    return;
                if (!On_through(i, now))
                {
                    o.next = now + Random.Range(.1f, .3f);
                    var see = player - o.at;
                    o.turn = Quaternion.Slerp(o.turn, Quaternion.Euler(0, Mathf.Atan2(see.x, see.z) * Mathf.Rad2Deg, 0), .5f);
                }
                if (o.state != Is.Inside)
                    return;
                spot = rooms.Spot(o.place) + o.jitter * .9f;
                way = spot - o.at;
            }
            if (o.hit > 0 && now >= o.hit)
                Land(o);
            if (way.sqrMagnitude < 1e-5f)
                return;
            bool up = way.y > .9f;
            o.at = Vector3.MoveTowards(o.at, spot, (up ? 2.4f : way.y < -.9f ? 9 : o.speed) * dt);
            if (way.x * way.x + way.z * way.z > .01f)
                o.turn = Quaternion.Slerp(o.turn, Quaternion.Euler(0, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg, 0), 11 * dt);
        }

        // To the next place on the way to him, or out of the house. No way at all: out by the nearest opening.
        private bool On_through(int i, float now)
        {
            var o = all[i];
            var rooms = field.rooms;
            int p = o.place;
            bool lost = field.inner[p] == float.MaxValue;
            int next = lost ? rooms.out_[p] : field.go[p];
            if (next == p)
            {
                Take(o, o.wait);
                return false;
            }
            if (next < 0)
            {
                int c = ~next;
                if (rooms.places[p].y - field.ground[c] > 1.6f)
                {
                    Drop(i, new Vector3(Field.X(c) - o.at.x, 0, Field.Z(c) - o.at.z).normalized);
                    return true;
                }
                if (count[c] > 1)
                {
                    Take(o, Shove);
                    return false;
                }
                Leave(i);
                Push(i, c);
                Take(o, Scramble);
                return true;
            }
            if (!Room(next))
            {
                int other = -1;
                float least = lost ? 0 : field.inner[p] + .9f;
                foreach (var (to, _) in rooms.From(p))
                    if (!lost && field.inner[to] < least && Room(to)) { least = field.inner[to] + Random.value * .5f; other = to; }
                if (other < 0)
                {
                    Take(o, Shove);
                    return false;
                }
                next = other;
            }
            float up = rooms.places[next].y - rooms.places[p].y;
            if (held[p] == i)
                held[p] = -1;
            held[next] = i;
            o.place = next;
            o.cell = rooms.places[next].cell;
            Take(o, up > .9f ? Climbing : up < -.9f ? Flail : up > .25f ? Scramble : o.run);
            return true;
        }

        private bool Room(int p)
        {
            if (held[p] >= 0)
                return false;
            var s = field.rooms.Spot(p);
            float x = s.x - player.x, z = s.z - player.z;
            return x * x + z * z > .6f || Mathf.Abs(s.y - player.y) > 2;
        }

        // Falling, or thrown about, with a roof above: onto the floor of that storey, and not through its walls.
        private bool Fall_inside(int i, float dt, float now)
        {
            var o = all[i];
            int c = Field.At(o.at);
            if (field.rooms == null || field.ground[c] < o.at.y + 1.2f)
                return false;
            int below = field.rooms.Below(c, o.at.y + .4f);
            if (below < 0)
                return false;
            var to = o.at + o.move * dt;
            int n = Field.At(to);
            if (n != c)
            {
                int there = field.rooms.Below(n, o.at.y + .4f);
                if (there < 0)
                {
                    o.move.x = -o.move.x * .3f;
                    o.move.z = -o.move.z * .3f;
                    to = new Vector3(o.at.x, to.y, o.at.z);
                }
                else
                    below = there;
            }
            float floor = field.rooms.places[below].y;
            if (to.y > floor + .05f)
            {
                o.at = to;
                o.turn = Quaternion.AngleAxis(o.spin * dt, o.turn * Vector3.right) * o.turn;
                return true;
            }
            o.at = new Vector3(to.x, floor, to.z);
            o.turn = Quaternion.Euler(0, Random.Range(0f, 360f), 0);
            if (o.state == Is.Flung)
            {
                o.back = now + Random.Range(1.5f, 3.5f);
                Take(o, Squash);
                Still(o, now);
            }
            else if (House())
            {
                In(i, below);
                Take(o, Squash);
                o.next = now + Random.Range(.4f, 1f);
            }
            return true;
        }
    }
}
