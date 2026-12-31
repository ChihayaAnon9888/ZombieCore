using System;
using System.IO;
using System.Globalization;
using SDG.Framework.Modules;
using SDG.Unturned;
using Steamworks;
using UnityEngine;

[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace ZombieCore
{
    public sealed class Module : IModuleNexus
    {
        internal static string Directory => ModuleHook.getModuleByName("ZombieCore").config.DirectoryPath;
        private GameObject root;
        public void initialize()
        {
            if (root || Dedicator.IsDedicatedServer) return;
            root = new GameObject("ZombieCore");
            UnityEngine.Object.DontDestroyOnLoad(root);
            root.AddComponent<Host>();
#if CORE_TEST
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-CoreTrial") >= 0)
            {
                Cloudless.Cut();
                root.AddComponent<Trial>();
            }
#endif
        }

        public void shutdown()
        {
            if (!root) return;
            root.SetActive(false);
            UnityEngine.Object.Destroy(root);
        }
    }

    [DefaultExecutionOrder(31000)]
    internal sealed class Host : MonoBehaviour
    {
        internal static Host Instance;
        internal Horde Current;
        internal bool Busy;
        private readonly Talk talk = new Talk();
        private LevelInfo level;
        private bool reserved;
        internal static double SimulationMs, DrawMs;
        private readonly System.Diagnostics.Stopwatch timer = new System.Diagnostics.Stopwatch();
        private static bool Local => Level.isLoaded && Level.info != null && !Level.isEditor &&
            Provider.isServer && Provider.isClient && !Dedicator.IsDedicatedServer && Player.LocalPlayer &&
            Player.LocalPlayer.movement && Player.LocalPlayer.life;

        private void Awake() => Instance = this;

        private void Unregister()
        {
            if (Commander.commands != null && Commander.commands.Contains(talk))
                Commander.deregister(talk);
        }

        private void OnDisable()
        {
            Unregister();
            StopRun();
            Instance = null;
            HordeApi.Dispatch();
        }

        internal bool StartRun(Settings options, Rules rules, out string error)
        {
            error = null;
            if (Busy || Current != null) error = "已有尸群，请先停止。";
            else if (!Local || level != Level.info || Player.LocalPlayer.life.isDead) error = "请先进入单人地图。";
            else if (reserved) error = "本地图由 ZombieTide 管理。";
            else if (LevelZombies.tables == null || LevelZombies.tables.Count == 0) error = "本地图没有僵尸种类。";
            if (error != null) return false;

            Busy = true;
            try
            {
                var config = options?.Copy() ?? new Settings();
                config.Validate();
                var hooks = rules?.Copy() ?? new Rules();
                var field = Place.Scan(Player.LocalPlayer.transform.position, config, hooks, out float floor);
                Current = new Horde(field, floor, config) { rules = hooks };
                DamageTool.damageZombieRequested += OnHit;
                SimulationMs = DrawMs = 0;
                HordeApi.Notify(Change.Started);
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                Debug.LogWarning("[ZombieCore] " + e);
                return false;
            }
            finally { Busy = false; }
        }

        internal bool StopRun()
        {
            if (Busy || Current == null) return false;
            var old = Current;
            Current = null;
            DamageTool.damageZombieRequested -= OnHit;
            old.Drop();
            HordeApi.Notify(Change.Stopped);
            return true;
        }

        private void OnHit(ref DamageZombieParameters p, ref bool allow)
        {
            bool wasBusy = Busy;
            Busy = true;
            try { Current?.Hit(ref p, ref allow); }
            catch (Exception e) { Debug.LogException(e); }
            finally { Busy = wasBusy; }
        }

        private void Update()
        {
            try
            {
                var here = Local ? Level.info : null;
                if (here != level)
                {
                    StopRun();
                    Unregister();
                    level = here;
                    reserved = level != null && File.Exists(Path.Combine(level.path, "ZombieTide.txt"));
                }
                if (level == null || reserved) return;
                if (Commander.commands != null && !Commander.commands.Contains(talk)) Commander.register(talk);
                var h = Current;
                if (h == null) return;
                var who = Player.LocalPlayer;
                var pos = who.transform.position;
                if (who.life.isDead || !Place.Contains(pos))
                {
                    StopRun();
                    Say("玩家死亡或离开范围，尸群已清理。");
                    return;
                }
                if (Time.deltaTime <= 0 || h.Paused) return;
                Busy = true;
                timer.Restart();
                h.field.Scan(h.settings.ScanPerFrame);
                var at = h.Destination ?? pos;
                h.field.Tend(at);
                h.Tend(at);
                SimulationMs = timer.Elapsed.TotalMilliseconds;
            }
            catch (Exception e) { Failed(e); }
            finally
            {
                Busy = false;
                HordeApi.Dispatch();
            }
        }

        private void LateUpdate()
        {
            if (Current == null || !MainCamera.instance) return;
            timer.Restart();
            try { Current.Show(MainCamera.instance); }
            catch (Exception e) { Failed(e); }
            DrawMs = timer.Elapsed.TotalMilliseconds;
        }

        private void Failed(Exception e)
        {
            Busy = false;
            StopRun();
            Debug.LogError("[ZombieCore] " + e);
            Say("尸群运行出错，已停止。请检查日志。");
        }

        internal static void Say(string text)
        {
            var who = Player.LocalPlayer;
            if (who) ChatManager.serverSendMessage("[ZombieCore] " + text, new Color(.95f, .75f, .45f),
                null, who.channel.owner, EChatMode.SAY, null, false);
        }
    }

    internal sealed class Talk : Command
    {
        public Talk()
        {
            localization = new Local();
            _command = "zc";
            _info = "zc [start | wait | wake | count | speed | damage | respawn | pause | resume | stop | stats]";
            _help = "ZombieCore";
        }

        public override bool check(CSteamID by, string method, string parameter)
        {
            if (!string.Equals(method, "zc", StringComparison.OrdinalIgnoreCase)) return false;
            if (!Provider.isServer || !Player.LocalPlayer || by != Provider.client) return true;
            try { Host.Say(Run(parameter ?? "")); }
            catch (Exception e) { Host.Say(e.Message); }
            return true;
        }

        internal static string Run(string text)
        {
            var words = text.Trim().ToLowerInvariant().Split(new[] { ' ', '/' }, StringSplitOptions.RemoveEmptyEntries);
            string arg = words.Length > 1 ? words[1] : "";
            bool integer = int.TryParse(arg, out int n);
            bool number = float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float value);
            string verb = words.Length == 0 ? "" : words[0];
            if (verb == "start" || verb == "wait")
            {
                var settings = new Settings();
                var file = Path.Combine(Module.Directory, "Settings.json");
                if (File.Exists(file)) JsonUtility.FromJsonOverwrite(File.ReadAllText(file), settings);
                if (arg != "" && !integer) return "数量应为 1 到 10000。";
                if (integer) settings.Count = n;
                if (verb == "wait") settings.Awake = 0;
                return HordeApi.TryStart(settings, out string error) ? $"已启动，目标 {settings.Count} 只。" : error;
            }
            if (!HordeApi.Active) return "/zc start 600 开始，/zc wait 600 待命，/zc stop 清场。";
            bool ok;
            switch (verb)
            {
                case "wake": ok = (arg == "" || integer) && HordeApi.Wake(arg == "" ? -1 : n); break;
                case "count": ok = integer && HordeApi.SetCount(n); break;
                case "speed": ok = number && HordeApi.SetSpeed(value); break;
                case "damage": ok = number && HordeApi.SetDamageScale(value); break;
                case "respawn": ok = (arg == "on" || arg == "off") && HordeApi.SetRespawn(arg == "on"); break;
                case "pause": ok = HordeApi.Pause(true); break;
                case "resume": ok = HordeApi.Pause(false); break;
                case "stop": ok = HordeApi.Stop(); break;
                case "stats":
                    var s = HordeApi.Stats;
                    return $"存活 {s.Living}/{s.Wanted}，待命 {s.Waiting}，击杀 {s.Killed}，最高 {s.Height:0.0} 米，模拟 {s.SimulationMs:0.00} ms，绘制提交 {s.DrawMs:0.00} ms。";
                default: return "/zc wake [数量] | count | speed | damage | respawn on/off | pause | resume | stats | stop";
            }
            return ok ? "已执行 " + text : "参数无效。";
        }
    }
}
