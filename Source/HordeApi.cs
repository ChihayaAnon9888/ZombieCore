using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZombieCore
{
    public enum State { Waiting, Moving, Stacked, Climbing, Indoors, Falling, Dead }
    public enum Change { Started, Spawned, Damaged, Killed, Stopped }

    // Value snapshots only. IDs refer to one lifetime, even when the simulation reuses a slot.
    public readonly struct ZombieInfo
    {
        public readonly long Id;
        public readonly Vector3 Position;
        public readonly State State;
        public readonly int Health, Maximum, Rank;
        public readonly float Speed;
        internal ZombieInfo(long id, Vector3 at, State state, int health, int max, int rank, float speed)
        {
            Id = id; Position = at; State = state; Health = health;
            Maximum = max; Rank = rank; Speed = speed;
        }
    }

    public readonly struct Statistics
    {
        public readonly int Wanted, Living, Waiting, Killed, Slipped, Inside, Drawn, Hitboxes;
        public readonly float Height, FirstPile, SecondPile;
        public readonly bool Paused, Ready;
        public readonly double SimulationMs, DrawMs;
        internal Statistics(Horde h)
        {
            Wanted = h.Wanted; Living = h.Living; Waiting = h.Sleeping;
            Killed = h.Fallen; Slipped = h.Slipped; Inside = h.Within; Drawn = h.crowd.Drawn;
            Hitboxes = h.doubles.all.Count; Height = Mathf.Max(0, h.Highest - h.Floor);
            FirstPile = h.Mount?.full ?? 0; SecondPile = h.Second?.full ?? 0;
            Paused = h.Paused; Ready = h.field.Ready;
            SimulationMs = Host.SimulationMs; DrawMs = Host.DrawMs;
        }
    }

    // Optional per-session rules. They run synchronously on the main thread, never in Unity jobs.
    public sealed class Rules
    {
        // Optional world X/Z anchors. The street sample fixes the baseline for tall walls.
        public Vector2? Centre, Street;
        public Func<Vector3, bool> AllowSpawn;
        public Func<ZombieInfo, int, int> IncomingDamage;
        public Func<ZombieInfo, float, float> MeleeDamage;
        public Func<ZombieInfo, Vector3, float, float> MoveScore;
        internal Rules Copy() => (Rules)MemberwiseClone();
    }

    public static class HordeApi
    {
        public const int ApiVersion = 1;
        public const int MaxCount = 10000;
        private static Horde Current => Host.Instance ? Host.Instance.Current : null;
        public static bool Active => Current != null;
        public static Statistics Stats => Current is Horde h ? new Statistics(h) : default;
        public static Settings Configuration => Current?.settings.Copy();
        public static Vector3? Destination => Current?.Destination;
        public static Vector2? Centre => Active ? new Vector2(Place.X, Place.Z) : (Vector2?)null;
        public static event Action<Change, ZombieInfo> Changed;

        // Notifications are delivered after the frame, never inside a stack or physics update.
        private static readonly Queue<(Change kind, ZombieInfo info)> pending = new Queue<(Change, ZombieInfo)>();
        internal static void Notify(Change kind, ZombieInfo info = default)
        {
            if (Changed != null) pending.Enqueue((kind, info));
        }

        internal static void Dispatch()
        {
            if (pending.Count == 0) return;
            var sinks = Changed?.GetInvocationList();
            int count = pending.Count;
            while (count-- > 0)
            {
                var item = pending.Dequeue();
                if (sinks == null) continue;
                foreach (Action<Change, ZombieInfo> sink in sinks)
                    try { sink(item.kind, item.info); }
                    catch (Exception e) { Debug.LogException(e); Changed -= sink; }
            }
        }

        public static bool TryStart(Settings options, out string error, Rules rules = null)
        {
            error = "请在单人游戏中启动。";
            return Host.Instance && Host.Instance.StartRun(options, rules, out error);
        }
        public static bool Stop() => Host.Instance && Host.Instance.StopRun();
        private static Horde Writable => Host.Instance && !Host.Instance.Busy ? Current : null;
        public static bool Pause(bool paused)
        {
            if (!(Writable is Horde h)) return false;
            h.Paused = paused;
            return true;
        }

        public static bool SetCount(int count)
        {
            if (count < 1 || count > MaxCount || !(Writable is Horde h)) return false;
            h.Want(count);
            return true;
        }

        public static bool SetRespawn(bool enabled)
        {
            if (!(Writable is Horde h)) return false;
            h.settings.Respawn = enabled;
            return true;
        }

        public static bool SetDamageScale(float scale)
        {
            if (!(scale >= 0 && scale <= 10) || !(Writable is Horde h)) return false;
            h.settings.DamageScale = scale;
            return true;
        }

        public static bool SetSpeed(float speed)
        {
            if (!(speed >= .1f && speed <= 15) || !(Writable is Horde h)) return false;
            h.SetSpeed(speed);
            return true;
        }

        public static bool SetClimbScale(float scale)
        {
            if (!(scale >= .1f && scale <= 4) || !(Writable is Horde h)) return false;
            h.settings.ClimbScale = scale;
            return true;
        }

        public static bool SetRenderDistances(float detail, float shadows)
        {
            if (!(detail >= 0 && detail <= 160 && shadows >= 0 && shadows <= 160) ||
                !(Writable is Horde h)) return false;
            h.settings.DetailDistance = h.crowd.Near = detail;
            h.settings.ShadowDistance = h.crowd.Shade = shadows;
            return true;
        }

        public static bool TryGround(Vector2 xz, out Vector3 ground)
        {
            ground = default;
            if (!(Current is Horde h) || !Place.Contains(new Vector3(xz.x, 0, xz.y))) return false;
            int c = Field.At(xz.x, xz.y);
            ground = new Vector3(Field.X(c), h.field.ground[c], Field.Z(c));
            return h.field.land[c];
        }

        // Adds one slot, subject to the same terrain, player distance and spawn rules.
        public static bool TrySpawnAt(Vector2 xz, bool waiting, out long id)
        {
            id = 0;
            if (!(Writable is Horde h) || h.Wanted >= MaxCount || !TryGround(xz, out var ground)) return false;
            Host.Instance.Busy = true;
            try { return h.TrySpawnAt(Field.At(ground), waiting, out id); }
            finally { Host.Instance.Busy = false; }
        }

        public static bool WakeOne(long id) => Writable is Horde h && h.WakeOne(id);

        public static bool SetDestination(Vector3? at)
        {
            if (!(Writable is Horde h) || at.HasValue && !Place.Contains(at.Value)) return false;
            h.Destination = at;
            return true;
        }

        public static bool Wake(int count = -1, Vector3? noise = null)
        {
            if (!(Writable is Horde h) || count == 0 || count < -1 || count > MaxCount ||
                noise.HasValue && !Place.Contains(noise.Value)) return false;
            h.Wake(count, noise);
            return true;
        }

        public static int CopyLiving(List<ZombieInfo> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            output.Clear();
            Current?.CopyLiving(output);
            return output.Count;
        }

        public static bool TryGet(long id, out ZombieInfo result)
        {
            result = default;
            return Current is Horde h && h.TryGet(id, out result);
        }

        public static bool SetIndividual(long id, int? health = null, float? speed = null) =>
            Writable is Horde h && h.SetIndividual(id, health, speed);

        public static bool KnockDown(long id, Vector3 direction) =>
            Writable is Horde h && direction.sqrMagnitude < 1e8f && h.KnockDown(id, direction);

        public static bool Damage(long id, int amount)
        {
            if (!(Writable is Horde h) || amount <= 0) return false;
            Host.Instance.Busy = true;
            try { return h.Damage(id, amount, Vector3.up); }
            finally { Host.Instance.Busy = false; }
        }

        public static int Blast(Vector3 at, float radius)
        {
            if (!(Writable is Horde h) || !Place.Contains(at) || !(radius > 0 && radius <= 75)) return 0;
            Host.Instance.Busy = true;
            try { return h.Blast(at, radius); }
            finally { Host.Instance.Busy = false; }
        }
    }
}
