using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SDG.Unturned;
using UnityEngine;

namespace ZombieCore
{
    [DefaultExecutionOrder(30500)]
    internal sealed class Trial : MonoBehaviour
    {
        private int spawned, killed, damaged, moves, stopped;
        private string file;
        private void Awake()
        {
            var argv = Environment.GetCommandLineArgs();
            int test = Array.IndexOf(argv, "-CoreTrial");
            if (test < 0) return;
            file = Path.Combine(argv[test + 1], "result.txt");
            Application.runInBackground = true;
            AudioListener.pause = true;
            StartCoroutine(Test(argv[test + 2]));
        }

        private void Update()
        {
            AudioListener.pause = true;
            if (Level.isLoaded && PlayerPauseUI.active) PlayerPauseUI.closeAndGotoAppropriateHUD();
        }

        // Use a repeatable overhead view. At coastal spawn points the default view can face open water.
        private void LateUpdate()
        {
            if (!(HordeApi.Centre is Vector2 c) || !MainCamera.instance || !Player.LocalPlayer) return;
            var at = new Vector3(c.x, Player.LocalPlayer.transform.position.y + 55, c.y);
            MainCamera.instance.transform.SetPositionAndRotation(at, Quaternion.Euler(90, 0, 0));
        }

        private void Check(bool pass, string what)
        {
            File.AppendAllText(file, (pass ? "ok " : "FAIL ") + what + "\n");
            if (!pass)
            {
                Application.Quit();
                throw new InvalidOperationException(what);
            }
        }

        private void Watch(Change kind, ZombieInfo z)
        {
            if (kind == Change.Spawned) spawned++;
            if (kind == Change.Killed) killed++;
            if (kind == Change.Damaged) damaged++;
            if (kind == Change.Stopped) stopped++;
        }

        private IEnumerator Test(string map)
        {
            while (Assets.isLoading || !MenuDashboardUI.active || MenuUI.window == null) yield return null;
            yield return new WaitForSecondsRealtime(1);
            Provider.map = map;
            Provider.singleplayer(EGameMode.NORMAL, true);
            while (!Level.isLoaded || !Player.LocalPlayer || LoadingUI.isBlocked) yield return null;
            yield return new WaitForSeconds(1);
            var me = Player.LocalPlayer;
            Check(!HordeApi.Active, "idle on " + map + " at " + me.transform.position);
            if (File.Exists(Path.Combine(Level.info.path, "ZombieTide.txt")))
            {
                Check(!HordeApi.TryStart(new Settings(), out var reason) && !Commander.commands.Any(x => x is Talk), "reserved " + reason);
            }
            else if (map == "CoreTower")
            {
                var id = me.channel.owner.playerID.steamID;
                Check(Commander.execute(id, "zc start 10000") && HordeApi.Active, "command through Commander");
                Check(Commander.execute(id, "zc damage 0") && HordeApi.Configuration.DamageScale == 0, "damage command");
                yield return new WaitForSeconds(5);
                Check(HordeApi.Stats.Living == 10000, "full count " + Talk.Run("stats"));
                yield return new WaitForSeconds(37);
                var s = HordeApi.Stats;
                Check(s.Height > 8 && s.FirstPile > .1f, "pile " + Talk.Run("stats"));
                var h = Host.Instance.Current;
                var m = h.Mount;
                int n = HordeApi.Blast(m.foot + Vector3.up * 3, 9);
                Check(n > 0 && HordeApi.Stats.Killed == n, "blast at base " + n);
                yield return new WaitForSeconds(3);
                Check(HordeApi.Stats.Living == 10000 - n, "finite count " + Talk.Run("stats"));
                Check(HordeApi.SetRespawn(true), "respawn on");
                yield return new WaitForSeconds(15);
                Check(HordeApi.Stats.Living > 10000 - n, "reinforcements " + Talk.Run("stats"));
                Check(Commander.execute(id, "zc stop") && !HordeApi.Active, "command cleanup");
            }
            else
            {
                if (map == "PEI")
                {
                    // Hold a known open location in the disposable copy so the test is repeatable.
                    me.teleportToLocationUnsafe(new Vector3(777.57f, 25.8f, -111.51f), 270);
                    yield return new WaitForSeconds(2);
                }
                var config = new Settings { Count = 350, Awake = 0, Health = 110, DamageScale = 0, WakeOnHit = false,
                    SpawnMin = 6, SpawnMax = 35, GroundTolerance = 10, NoticeRadius = 0, Hitboxes = 32 };
                var rejected = new Settings { Speed = float.NaN };
                Check(!HordeApi.TryStart(rejected, out _), "reject NaN");
                HordeApi.Changed += Watch;
                int before = ZombieManager.regions.Sum(r => r.zombies.Count);
                bool running = ZombieManager.instance.enabled;
                float x = me.transform.position.x;
                var rules = new Rules { AllowSpawn = p => p.x > x - 25,
                    IncomingDamage = (z, n) => n / 2, MoveScore = (z, at, n) => { moves++; return n; } };
                Check(HordeApi.TryStart(config, out string error, rules), "start " + error);
                config.Count = 1;
                Check(HordeApi.Configuration.Count == 350 && !HordeApi.TryStart(config, out _), "isolated options and duplicate start");
                yield return new WaitForSeconds(2);
                var list = new List<ZombieInfo>();
                int count = HordeApi.CopyLiving(list);
                var s = HordeApi.Stats;
                Check(count == 350 && s.Waiting == 350 && spawned == 350 && list.All(z => z.Position.x > x - 25),
                    $"spawn/filter {count} waiting {s.Waiting} events {spawned} drawn {s.Drawn} proxies {s.Hitboxes}");
                Check(s.Drawn > 0 && s.Hitboxes == 32, "render");
                Check(HordeApi.SetClimbScale(1.1f) && HordeApi.SetRenderDistances(40, 60) &&
                    !HordeApi.SetRenderDistances(float.NaN, 60), "runtime budgets");
                var centre = HordeApi.Centre.Value;
                long extra = 0;
                for (int i = 0; i < 120 && extra == 0; ++i)
                {
                    var at = centre + new Vector2(Mathf.Sin(i), Mathf.Cos(i)) * (8 + i % 22);
                    if (HordeApi.TryGround(at, out _)) HordeApi.TrySpawnAt(at, true, out extra);
                }
                Check(extra != 0 && HordeApi.TryGet(extra, out var one) && one.State == State.Waiting &&
                    HordeApi.WakeOne(extra) && !HordeApi.TrySpawnAt(centre, false, out _), "ground, spawn and wake one");
                var first = list[0];
                Check(HordeApi.SetIndividual(first.Id, 80, 4) && HordeApi.Damage(first.Id, 40) &&
                    HordeApi.TryGet(first.Id, out var updated) && updated.Health == 60 && updated.Speed == 4, "custom damage and individual stats");
                Check(HordeApi.Damage(first.Id, 140) && !HordeApi.TryGet(first.Id, out _), "death and expired ID");
                Check(HordeApi.Pause(true) && !HordeApi.SetCount(10001) && !HordeApi.SetDamageScale(-1), "pause and invalid settings");
                yield return null;
                Check(HordeApi.Stats.Paused && killed == 1 && damaged == 1, "event counts");
                Check(HordeApi.Pause(false) && HordeApi.SetCount(230) && HordeApi.SetSpeed(6) &&
                    HordeApi.Stats.Living == 229 && HordeApi.SetCount(400), "decrease and increase");
                Check(!HordeApi.SetDestination(Vector3.up * 5000) && HordeApi.SetDestination(me.transform.position) &&
                    HordeApi.SetDestination(null) && HordeApi.Wake(), "target and wake");
                yield return new WaitForSeconds(5);
                Check(moves > 0 && HordeApi.Stats.Waiting == 0, "scoring calls " + moves);
                var h = Host.Instance.Current;
                bool hit = false;
                foreach (var d in h.doubles.all)
                {
                    if (d.who < 0) continue;
                    var start = d.body.position + Vector3.up * 1.05f - d.body.forward * 1.5f;
                    var shot = DamageTool.raycast(new Ray(start, d.body.forward), 3, RayMasks.DAMAGE_CLIENT, me);
                    if (!shot.zombie || !h.doubles.Owns(shot.zombie, out var target)) continue;
                    long id = target.id;
                    var p = new DamageZombieParameters(shot.zombie, d.body.forward, 500) { times = 1 };
                    DamageTool.damageZombie(p, out _, out _);
                    hit = !HordeApi.TryGet(id, out _);
                    if (hit) break;
                }
                Check(hit, "raycast + DamageTool");
                Check(ZombieManager.instance.enabled == running && !ZombieManager.regions.Any(r => r.zombies.Any(z => h.doubles.Owns(z, out _))),
                    "native state " + before + " -> " + ZombieManager.regions.Sum(r => r.zombies.Count));
                HordeApi.CopyLiving(list);
                Check(HordeApi.KnockDown(list[0].Id, Vector3.forward), "knockdown");
                Check(HordeApi.Stop() && !HordeApi.Active && h.doubles.all.Count == 0, "cleanup");
                yield return null;
                Check(stopped == 1 && !HordeApi.TryGet(first.Id, out _), "stop event");
                string startText = Talk.Run("start 10000");
                Check(HordeApi.Active && HordeApi.Configuration.Count == 10000, "JSON and command " + startText);
                HordeApi.SetDamageScale(0);
                yield return new WaitForSeconds(3);
                s = HordeApi.Stats;
                Check(s.Living > 0 && s.Living <= 10000 && s.Drawn > 0, "stress " + Talk.Run("stats"));
                HordeApi.CopyLiving(list);
                Check(HordeApi.Blast(list[0].Position, 8) > 0, "blast");
                Talk.Run("stop");
                HordeApi.Changed -= Watch;
                Check(!HordeApi.Active, "command cleanup");
                if (map == "PEI")
                {
                    var point = LevelZombies.zombies.Where(z => z != null && z.Count > 0)
                        .OrderByDescending(z => z.Count).First()[0].point;
                    me.teleportToLocationUnsafe(point + Vector3.up * 1.2f, 0);
                    yield return new WaitForSeconds(3);
                    var native = ZombieManager.regions.SelectMany(r => r.zombies).Where(z => z && !z.isDead).ToArray();
                    Check(native.Length > 0, "vanilla populated " + native.Length);
                    Check(HordeApi.TryStart(new Settings { Count = 120, DamageScale = 0, GroundTolerance = 15 }, out _), "coexistence start");
                    yield return new WaitForSeconds(1);
                    bool alive = native.All(z => z && ZombieManager.regions[z.bound].zombies.Contains(z));
                    Check(alive && ZombieManager.instance.enabled && HordeApi.Stats.Living > 0, "native zombies retained " + Talk.Run("stats"));
                    Check(HordeApi.Stop() && native.All(z => z), "cleanup retains natives");
                }
            }
            Provider.disconnect();
            yield return new WaitForSecondsRealtime(2);
            Check(true, "DONE");
            Application.Quit();
        }
    }
}
