using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZombieCore
{
    [Serializable]
    public sealed class Settings
    {
        public int Count = 600, Awake = -1, Health;
        public bool WakeOnHit = true, Respawn;
        public float RespawnDelay = 3, NoticeRadius = 7;
        public float SpawnMin = 14, SpawnMax = 72, GroundTolerance = 4;
        public float Speed = 5.5f, ClimbScale = 1, DamageScale = 1;
        public float Reach = 1.7f, AttackInterval = 1.3f, HitInterval = .3f;
        public bool PileUp = true, Indoors = true, LongWall;
        public int TwoSidesAt = 3200;
        public float Load = 30, Slim = 17;
        public bool Parallel = true;
        public int Hitboxes = 96, ScanPerFrame = 300, SpawnPerFrame = 60;
        public float HitboxInterval = .05f, DetailDistance = 50, ShadowDistance = 75;

        internal Settings Copy() => (Settings)MemberwiseClone();

        internal void Validate()
        {
            void Check(string name, float n, float lo, float hi)
            {
                if (!(n >= lo && n <= hi))
                    throw new ArgumentOutOfRangeException(name, $"范围 {lo} 到 {hi}");
            }
            Check(nameof(Count), Count, 1, 10000);
            Check(nameof(Awake), Awake, -1, 10000);
            Check(nameof(Health), Health, 0, 65535);
            Check(nameof(RespawnDelay), RespawnDelay, 0, 600);
            Check(nameof(NoticeRadius), NoticeRadius, 0, 75);
            Check(nameof(SpawnMin), SpawnMin, 6, 72);
            Check(nameof(SpawnMax), SpawnMax, SpawnMin + 2, 74);
            Check(nameof(GroundTolerance), GroundTolerance, .1f, 50);
            Check(nameof(Speed), Speed, .1f, 15);
            Check(nameof(ClimbScale), ClimbScale, .1f, 4);
            Check(nameof(DamageScale), DamageScale, 0, 10);
            Check(nameof(Reach), Reach, .5f, 4);
            Check(nameof(AttackInterval), AttackInterval, .5f, 30);
            Check(nameof(HitInterval), HitInterval, .05f, 30);
            Check(nameof(TwoSidesAt), TwoSidesAt, 2, 10001);
            Check(nameof(Load), Load, 5, 60);
            Check(nameof(Slim), Slim, 3, 40);
            Check(nameof(Hitboxes), Hitboxes, 8, 160);
            Check(nameof(ScanPerFrame), ScanPerFrame, 0, 4096);
            Check(nameof(SpawnPerFrame), SpawnPerFrame, 1, 500);
            Check(nameof(HitboxInterval), HitboxInterval, .01f, .5f);
            Check(nameof(DetailDistance), DetailDistance, 0, 160);
            Check(nameof(ShadowDistance), ShadowDistance, 0, 160);
        }
    }

    // Only one active grid. The worker reads a copy of heights and uses cell indices.
    internal static class Place
    {
        internal static float X, Z, Load, Slim;
        internal static bool Sheer;
        internal static Vector2 Street;

        internal static bool Contains(Vector3 p) =>
            Mathf.Abs(p.x - X) < 73 && Mathf.Abs(p.z - Z) < 73 && Mathf.Abs(p.y) < 1000;

        internal static Field Scan(Vector3 origin, Settings settings, Rules hooks, out float floor)
        {
            X = hooks.Centre?.x ?? origin.x;
            Z = hooks.Centre?.y ?? origin.z;
            if (!Contains(origin)) throw new ArgumentException("中心点必须在玩家附近。");
            Load = settings.Load;
            Slim = settings.Slim;
            Sheer = settings.LongWall;
            var field = new Field();
            field.Scan(Field.N * Field.N);
            // The median elevation of dry cells around the player usually excludes rooftops.
            var candidates = new List<int>();
            for (int c = 0; c < field.land.Length; ++c)
            {
                if (!field.land[c] || Field.Rim(c)) continue;
                float x = Field.X(c) - X, z = Field.Z(c) - Z, r = x * x + z * z;
                if (r >= settings.SpawnMin * settings.SpawnMin && r <= settings.SpawnMax * settings.SpawnMax)
                    candidates.Add(c);
            }
            if (candidates.Count == 0) throw new InvalidOperationException("附近没有合适的地面，请换到开阔地带。");
            candidates.Sort((a, b) => field.ground[a].CompareTo(field.ground[b]));
            int street = candidates[candidates.Count / 2];
            if (hooks.Street is Vector2 road)
            {
                street = Field.At(road.x, road.y);
                if (!Contains(new Vector3(road.x, 0, road.y)) || !field.land[street])
                    throw new ArgumentException("街面坐标超出范围或落在水里。");
            }
            floor = field.ground[street];
            Street = new Vector2(Field.X(street), Field.Z(street));
            int centre = Field.At(origin);
            if (settings.Indoors && field.ground[centre] > floor + 6)
            {
                field.rooms = new Rooms(field);
                field.rooms.Build(centre, floor);
            }
            return field;
        }
    }
}
