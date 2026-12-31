using System;
using System.Collections.Generic;
using SDG.Unturned;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ZombieCore
{
    internal sealed partial class Horde
    {
        internal Rules rules;
        private static long generation;
        private static long NewId(int slot) => (++generation << 14) | (uint)slot;
        private static bool IsLiving(One o) => o.state != Is.Gone && o.state != Is.Flung;

        private One Find(long id)
        {
            int slot = (int)(id & 16383);
            if (slot >= all.Count) return null;
            var o = all[slot];
            return o.id == id && IsLiving(o) ? o : null;
        }

        internal int Sleeping
        {
            get
            {
                int n = 0;
                foreach (var o in all) if (IsLiving(o) && o.sleeps) n++;
                return n;
            }
        }

        private static ZombieInfo Read(One o)
        {
            State state = !IsLiving(o) ? State.Dead :
                o.state == Is.Climbs ? State.Climbing : o.state == Is.Inside ? State.Indoors :
                o.state == Is.Falls ? State.Falling : o.sleeps ? State.Waiting :
                o.rank > 0 ? State.Stacked : State.Moving;
            return new ZombieInfo(o.id, o.at, state, o.left, o.maximum, o.state == Is.Heaped ? o.rank : 0, o.speed);
        }

        internal bool TryGet(long id, out ZombieInfo info)
        {
            var o = Find(id);
            info = o == null ? default : Read(o);
            return o != null;
        }

        internal void CopyLiving(List<ZombieInfo> output)
        {
            foreach (var o in all)
                if (IsLiving(o)) output.Add(Read(o));
        }

        internal bool SetIndividual(long id, int? health, float? speed)
        {
            var o = Find(id);
            if (o == null || health.HasValue && (health < 1 || health > 65535) ||
                speed.HasValue && !(speed >= .1f && speed <= 15)) return false;
            if (health.HasValue) o.maximum = o.left = (ushort)health.Value;
            if (speed.HasValue) o.speed = speed.Value;
            return true;
        }

        internal void SetSpeed(float speed)
        {
            settings.Speed = speed;
            foreach (var o in all) o.speed = speed;
        }

        internal bool TrySpawnAt(int cell, bool waiting, out long id)
        {
            id = 0;
            if (!filled || count[cell] != 0 || !CanSpawn(cell)) return false;
            Want(Wanted + 1);
            int i = all.Count;
            all.Add(new One());
            Enter(i, cell, waiting);
            id = all[i].id;
            return true;
        }

        internal bool WakeOne(long id)
        {
            var o = Find(id);
            if (o == null) return false;
            if (o.sleeps) Awaken(o);
            o.stops = 0;
            return true;
        }

        internal void Wake(int n, Vector3? at)
        {
            if (n < 0 || Strength >= 0)
                settings.Awake = Strength = n < 0 ? -1 : Mathf.Min(Wanted, Mathf.Max(Strength, awake) + n);
            if (filled) Rouse(at ?? player, n < 0 ? all.Count : n);
        }

        private void Alert(Vector3 at)
        {
            if (settings.WakeOnHit && Strength >= 0) Wake(-1, at);
        }

        internal bool KnockDown(long id, Vector3 direction)
        {
            var o = Find(id);
            if (o == null) return false;
            Awaken(o);
            Drop((int)(id & 16383), direction.normalized);
            return true;
        }

        internal bool Damage(long id, int amount, Vector3 direction)
        {
            var o = Find(id);
            if (o == null || amount <= 0) return false;
            int i = (int)(id & 16383);
            int dealt = ScaleDamage(o, amount);
            if (dealt <= 0) return false;
            Alert(o.at);
            if (dealt < o.left) Hurt(i, dealt);
            else
            {
                Startle(o.at, 5);
                Kill(i, direction.normalized * Random.Range(2f, 4.5f) + Vector3.up * Random.Range(1f, 3f));
            }
            return true;
        }

        private int ScaleDamage(One o, int amount)
        {
            if (rules.IncomingDamage == null) return amount;
            return Mathf.Clamp(rules.IncomingDamage(Read(o), amount), 0, 65535);
        }

        private void Hurt(int i, int amount)
        {
            var o = all[i];
            if (amount <= 0) return;
            o.left -= (ushort)amount;
            if (o.sleeps) Awaken(o);
            HordeApi.Notify(Change.Damaged, Read(o));
        }

        private void Kill(int i, Vector3 move)
        {
            var o = all[i];
            if (o.state == Is.Heaped) Shake(o.cell);
            Part(o);
            Lose(i);
            Fling(o, move);
            o.left = 0;
            Living--;
            Fallen++;
            HordeApi.Notify(Change.Killed, Read(o));
        }

        internal void Hit(ref DamageZombieParameters p, ref bool allow)
        {
            if (!allow || !p.zombie || !doubles.Owns(p.zombie, out var twin)) return;
            allow = false;
            if (twin.who < 0) return;
            float amount = p.damage * p.times;
            if (p.applyGlobalArmorMultiplier)
            {
                var cfg = Provider.modeConfigData.Zombies;
                amount *= p.limb == ELimb.SKULL ? cfg.Armor_Multiplier : cfg.NonHeadshot_Armor_Multiplier;
            }
            Damage(twin.id, Mathf.FloorToInt(Mathf.Min(65535, amount)), p.direction);
        }
    }
}
