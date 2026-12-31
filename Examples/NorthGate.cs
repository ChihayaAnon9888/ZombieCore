using System;
using System.Collections.Generic;
using UnityEngine;
using ZombieCore;

// Call Begin from your own module after entering a single-player level, and Dispose when done.
// This class has no reference to ZombieCore internals, any particular map or player equipment.
public sealed class NorthGate : IDisposable
{
    private readonly List<ZombieInfo> buffer = new List<ZombieInfo>();
    private bool ownsSession;
    private int spawned;
    public int Kills { get; private set; }

    public bool Begin(Vector2 centre, out string error)
    {
        var config = new Settings
        {
            Count = 800, Awake = 0, NoticeRadius = 0, WakeOnHit = false,
            Health = 120, DamageScale = .6f, Respawn = false, TwoSidesAt = 700
        };
        var rules = new Rules
        {
            Centre = centre,
            AllowSpawn = p => p.z > centre.y + 12,
            IncomingDamage = (z, n) => z.State == State.Climbing ? n * 2 : n,
            MeleeDamage = (z, n) => Mathf.Min(n, 12),
            MoveScore = (z, next, score) => score + (Mathf.Abs(next.x - centre.x) < 3 ? .15f : 0)
        };
        if (!HordeApi.TryStart(config, out error, rules)) return false;
        ownsSession = true;
        spawned = Kills = 0;
        HordeApi.Changed += OnChange;
        return true;
    }

    private void OnChange(Change kind, ZombieInfo zombie)
    {
        if (kind == Change.Spawned && ++spawned % 20 == 0)
            HordeApi.SetIndividual(zombie.Id, health: 300, speed: 3.2f);
        if (kind == Change.Killed) Kills++;
        if (kind == Change.Stopped)
        {
            ownsSession = false;
            HordeApi.Changed -= OnChange;
        }
    }

    public void SoundAlarm(Vector3 location)
    {
        if (ownsSession) HordeApi.Wake(120, location);
    }

    public void KnockClimbersOff()
    {
        if (!ownsSession) return;
        HordeApi.CopyLiving(buffer);
        foreach (var z in buffer)
            if (z.State == State.Climbing) HordeApi.KnockDown(z.Id, Vector3.forward);
    }

    public void Dispose()
    {
        HordeApi.Changed -= OnChange;
        if (ownsSession) HordeApi.Stop();
        ownsSession = false;
    }
}
