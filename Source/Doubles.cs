using System;
using System.Collections.Generic;
using System.Reflection;
using SDG.Unturned;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ZombieCore
{
    // Local limb colliders only. No addZombie, init, network ids, player aggro or region lists.
    // Single player passes the Zombie reference from the raycast to DamageTool directly.
    internal sealed class Doubles
    {
        private static readonly FieldInfo regionField = typeof(Zombie).GetField("zombieRegion",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private readonly ZombieRegion region = new ZombieRegion(byte.MaxValue);
        private readonly GameObject prototype = Resources.Load<GameObject>("Characters/Zombie_Server");
        private readonly int limit;
        private readonly Dictionary<Zombie, Double> lookup = new Dictionary<Zombie, Double>();
        private readonly List<(GameObject thing, Vector3 at, float radius)> fuses =
            new List<(GameObject, Vector3, float)>();

        public sealed class Double
        {
            public Zombie zombie;
            public Transform body;
            public Animation moves;
            public CharacterController solid;
            public int who = -1, clip = -1;
            public long id;
        }

        public readonly List<Double> all = new List<Double>();

        public Doubles(int limit)
        {
            if (!prototype || regionField == null) throw new NotSupportedException("当前游戏版本缺少僵尸模型或区域字段。");
            this.limit = limit;
            UseableThrowable.onThrowableSpawned += Thrown;
            UseableGun.onProjectileSpawned += Shot;
        }

        public void Drop()
        {
            UseableThrowable.onThrowableSpawned -= Thrown;
            UseableGun.onProjectileSpawned -= Shot;
            foreach (var d in all)
                if (d.body)
                {
                    d.body.gameObject.SetActive(false);
                    Object.Destroy(d.body.gameObject);
                }
            all.Clear();
            lookup.Clear();
            fuses.Clear();
        }

        private void Thrown(UseableThrowable by, GameObject thing)
        {
            if (thing && by.player.equipment.asset is ItemThrowableAsset a && a.isExplosive)
                fuses.Add((thing, thing.transform.position, Mathf.Clamp(a.range, 3, 12)));
        }

        private void Shot(UseableGun by, GameObject thing)
        {
            if (thing && thing.GetComponent<Rocket>())
                fuses.Add((thing, thing.transform.position, 8));
        }

        public void Fuses(List<(Vector3 at, float reach)> now)
        {
            for (int i = fuses.Count - 1; i >= 0; --i)
            {
                var (thing, at, radius) = fuses[i];
                if (thing) fuses[i] = (thing, thing.transform.position, radius);
                else
                {
                    now.Add((at, radius));
                    fuses.RemoveAt(i);
                }
            }
        }

        public void Raise()
        {
            for (int k = 0; k < 4 && all.Count < limit; k++)
            {
                var obj = Object.Instantiate(prototype, Vector3.down * 500, Quaternion.identity);
                var d = new Double { body = obj.transform, zombie = obj.GetComponent<Zombie>() };
                all.Add(d);
                // get_isRadioactive and OnDestroy read this even for an unregistered hitbox.
                regionField.SetValue(d.zombie, region);
                d.zombie.id = ushort.MaxValue;
                d.zombie.bound = byte.MaxValue;
                d.zombie.type = 0;
                d.zombie.speciality = EZombieSpeciality.NORMAL;
                d.zombie.hat = d.zombie.gear = byte.MaxValue;
                d.solid = obj.GetComponent<CharacterController>();
                var character = d.body.Find("Character");
                character.gameObject.SetActive(true);
                character.Find("Skeleton").gameObject.SetActive(true);
                foreach (var renderer in obj.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = false;
                d.moves = character.GetComponent<Animation>();
                d.moves.cullingType = AnimationCullingType.AlwaysAnimate;
                Moves.Give(d.moves);
                lookup.Add(d.zombie, d);
                Rest(d);
            }
        }

        public bool Owns(Zombie z, out Double twin) => lookup.TryGetValue(z, out twin);

        public void Rest(Double d)
        {
            d.who = d.clip = -1;
            d.id = 0;
            d.zombie.isDead = true;
            d.solid.enabled = false;
            d.body.gameObject.SetActive(false);
        }

        public void Take(Double d, int index, long id, byte shirt, byte trousers)
        {
            d.who = index;
            d.id = id;
            d.zombie.shirt = shirt;
            d.zombie.pants = trousers;
            d.zombie.isDead = false;
            d.body.gameObject.SetActive(true);
        }

        public void Follow(Double d, Vector3 at, Quaternion turn, int clip, float moment, bool still, bool touch)
        {
            d.body.SetPositionAndRotation(at, turn);
            if (d.solid.enabled != touch) d.solid.enabled = touch;
            if (d.clip != clip)
            {
                d.clip = clip;
                d.moves.Play(Crowd.Names[clip]);
                d.moves[Crowd.Names[clip]].normalizedTime = moment;
            }
            d.moves[Crowd.Names[clip]].speed = still ? 0 : 1;
        }
    }
}
