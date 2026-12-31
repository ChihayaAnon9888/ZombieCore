using SDG.Unturned;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ZombieCore
{
    // Spawn on dry ground, then wake in groups. Only select new cells after the first flow field is ready.
    internal sealed partial class Horde
    {
        public int Strength = -1;                                         // so many are to be awake; -1: all
        private int Fighting => Strength < 0 ? Wanted : Mathf.Min(Strength, Wanted);
        private int awake;
        private float waitLook;
        private Vector3 noise;
        private readonly List<(int who, float turns, float runs)> roused = new List<(int, float, float)>();
        private readonly HashSet<int> stirring = new HashSet<int>();

        public int Asleep { get; private set; }

        private bool CanSpawn(int c)
        {
            if (Field.Rim(c) || !field.land[c] || Mathf.Abs(field.ground[c] - Floor) > settings.GroundTolerance || field.far[c] > 1e6f)
                return false;
            float x = Field.X(c), z = Field.Z(c);
            float dx = x - Place.X, dz = z - Place.Z, r = dx * dx + dz * dz;
            var who = Player.LocalPlayer;
            var at = who ? who.transform.position : player;
            return r >= settings.SpawnMin * settings.SpawnMin && r <= settings.SpawnMax * settings.SpawnMax &&
                   (x - at.x) * (x - at.x) + (z - at.z) * (z - at.z) >= 36 &&
                   (rules.AllowSpawn == null || rules.AllowSpawn(Middle(c)));
        }

        private void Fill()
        {
            var free = new List<(float score, int cell)>();
            for (int c = 0; c < Field.N * Field.N; c++)
            {
                if (!CanSpawn(c)) continue;
                float x = Field.X(c), z = Field.Z(c), ox = x - Place.X, oz = z - Place.Z, r = ox * ox + oz * oz;
                free.Add((Mathf.PerlinNoise(x * .055f + 40, z * .055f + 40) + Random.value * .55f - Mathf.Sqrt(r) * .004f, c));
            }
            free.Sort((a, b) => b.score.CompareTo(a.score));
            int there = Mathf.Min(Wanted, free.Count);
            for (int i = 0; i < there; i++)
            {
                all.Add(new One());
                Enter(i, free[i].cell, true);
            }
            Asleep = there;
        }

        private void Doze(One o)
        {
            o.sleeps = true;
            o.stops = 0;
            float x = Field.X(o.cell), z = Field.Z(o.cell);
            o.turn = Quaternion.Euler(0, Mathf.PerlinNoise(x * .03f + 7, z * .03f + 3) * 720 + Random.Range(-70f, 70f), 0);
            Take(o, o.wait);
        }

        // The nearest to a noise, so many of them: first they look round, then they run.
        public void Rouse(Vector3 at, int n)
        {
            noise = at;
            const float slow = .4f;                                       // they tear each other along
            var near = new List<(float far, int who)>();
            for (int i = 0; i < all.Count; i++)
                if (all[i].sleeps && all[i].state == Is.Heaped && !stirring.Contains(i))
                    near.Add(((all[i].at - at).sqrMagnitude * Random.Range(.8f, 1.2f), i));
            if (near.Count > n)
                near.Sort((a, b) => a.far.CompareTo(b.far));
            for (int k = 0; k < near.Count && k < n; k++)
            {
                int i = near[k].who;
                float turns = Time.time + (all[i].at - at).magnitude / 60 * slow + Random.value * .7f * slow;
                roused.Add((i, turns, turns + (.4f + Random.value * 1.3f + (Random.value < .1f ? Random.value * 3 : 0)) * slow));
                stirring.Add(i);
            }
        }

        // Those beside whom somebody falls wake up.
        private void Startle(Vector3 at, float r)
        {
            if (Asleep == 0)
                return;
            r *= r;
            foreach (var o in all)
                if (o.sleeps && (o.at - at).sqrMagnitude < r)
                {
                    Awaken(o);
                }
        }

        private static void Awaken(One o)
        {
            o.sleeps = false;
            o.stops = 0;
            o.next = Time.time + Random.Range(.1f, .6f);
        }

        private void Wait(float now, float dt)
        {
            for (int k = roused.Count - 1; k >= 0; k--)
            {
                var (i, turns, runs) = roused[k];
                var o = all[i];
                if (!o.sleeps)
                {
                    roused.RemoveAt(k);                                   // shot meanwhile, or awake already
                    stirring.Remove(i);
                    continue;
                }
                if (now < turns)
                    continue;
                var d = noise - o.at;
                o.turn = Quaternion.Slerp(o.turn, Quaternion.Euler(0, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 0), 7 * dt);
                if (now < runs)
                    continue;
                Awaken(o);
                o.next = 0;
                roused.RemoveAt(k);
                stirring.Remove(i);
            }
            if (now < waitLook)
                return;
            waitLook = now + .25f;
            awake = Asleep = 0;
            bool low = Mathf.Abs(player.y - Floor) < 4;
            for (int i = 0; i < all.Count; i++)
            {
                var o = all[i];
                if (o.state == Is.Gone || o.state == Is.Flung)
                    continue;
                if (o.sleeps && (o.rank > 0 || top[o.cell] != i || low && (o.at - player).sqrMagnitude < settings.NoticeRadius * settings.NoticeRadius))
                    Awaken(o);                                            // somebody treads on him, or the player walks past
                if (o.sleeps)
                    Asleep++;
                else if (o.stops == 0)
                    awake++;
            }
            if (Strength < 0 && Asleep > roused.Count)
                Rouse(noise == Vector3.zero ? player : noise, Asleep);
            else if (Strength > 0 && awake + roused.Count < Strength)
            {
                foreach (var o in all)                                    // first those who are on their feet
                    if (o.stops > 0 && !o.sleeps && o.state == Is.Heaped && awake + roused.Count < Strength)
                    {
                        o.stops = 0;
                        awake++;
                    }
                if (awake + roused.Count < Strength && Asleep > roused.Count)
                    Rouse(player, Strength - awake - roused.Count);
            }
        }

        // One who comes back: does he run on, or only as far as some place to stand?
        private void Join(One o)
        {
            o.sleeps = false;
            o.stops = 0;
            if (Strength < 0 || awake + roused.Count < Strength)
            {
                awake++;
            }
            else
                o.stops = Random.Range(19f, 64f);
        }

        // Has he come far enough?
        private bool Settles(int i)
        {
            var o = all[i];
            if (o.stops <= 0 || o.rank > 0 || top[o.cell] != i)
                return false;
            float x = Field.X(o.cell) - Place.X, z = Field.Z(o.cell) - Place.Z;
            if (x * x + z * z > o.stops * o.stops)
                return false;
            Doze(o);
            return true;
        }

        // ---- where they come back: behind the houses
        private readonly List<int> hidden = new List<int>();
        private int behind;                                               // so many of them he cannot see

        private void Hide()
        {
            hidden.Clear();
            var eye = player + Vector3.up * 1.7f;
            for (int k = 0; k < 420 && k < gates.Count; k++)
            {
                int c = gates[Random.Range(0, gates.Count)];
                if (Physics.Linecast(eye, Middle(c) + Vector3.up * 1.9f, SDG.Unturned.RayMasks.LARGE | SDG.Unturned.RayMasks.MEDIUM | SDG.Unturned.RayMasks.GROUND, QueryTriggerInteraction.Ignore))
                    hidden.Add(c);
            }
            behind = hidden.Count;
            if (behind >= 40)
                return;
            // From high up he looks over everything: then behind whatever there is, and from as far away as it goes.
            gates.Sort((a, b) => (Middle(b) - player).sqrMagnitude.CompareTo((Middle(a) - player).sqrMagnitude));
            for (int k = 0; k < gates.Count / 6; k++)
                hidden.Add(gates[k]);
        }
    }
}
