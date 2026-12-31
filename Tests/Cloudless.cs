using System.Collections.Generic;
using System.Reflection;
using SDG.Provider.Services.Cloud;
using SDG.Unturned;
using UnityEngine;

namespace ZombieCore
{
    // A test copy of the game reads the player's settings out of Steam's folder, and would write its own back when it quits. It must not: whatever it writes there
    // is only kept here.
    public sealed class Cloudless : ICloudService
    {
        private readonly ICloudService real;
        private readonly Dictionary<string, byte[]> own = new Dictionary<string, byte[]>();

        private Cloudless(ICloudService real) => this.real = real;

        public static void Cut()
        {
            var p = Provider.provider;
            if (p == null || p.cloudService == null || p.cloudService is Cloudless)
                return;
            p.GetType().GetProperty("cloudService", BindingFlags.Instance | BindingFlags.Public).GetSetMethod(true).Invoke(p, new object[] { new Cloudless(p.cloudService) });
            Debug.Log("[Core test] cut off from the cloud: " + (p.cloudService is Cloudless));
        }

        public void initialize() => real.initialize();
        public void update() => real.update();
        public void shutdown() => real.shutdown();

        public bool read(string path, byte[] data)
        {
            if (!own.TryGetValue(path, out var mine))
                return real.read(path, data);
            System.Array.Copy(mine, data, Mathf.Min(mine.Length, data.Length));
            return true;
        }

        public bool write(string path, byte[] data, int size)
        {
            var mine = new byte[size];
            System.Array.Copy(data, mine, size);
            own[path] = mine;
            return true;
        }

        public bool getSize(string path, out int size)
        {
            if (!own.TryGetValue(path, out var mine))
                return real.getSize(path, out size);
            size = mine.Length;
            return true;
        }

        public bool exists(string path, out bool exists)
        {
            if (!own.ContainsKey(path))
                return real.exists(path, out exists);
            exists = true;
            return true;
        }

        public bool delete(string path) => true;
    }
}
