using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SDG.Unturned;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZombieCore
{
    // Draws the horde. None of it is a thing of its own in the scene: each movement is worked out once, corner by corner, into a texture, and the graphics card is
    // told in one call where everybody is and what moment of what movement he is in. By the distance he has the game's own body (188 corners) or six boxes (48);
    // the shadows always come from the boxes.
    internal sealed class Crowd
    {
        public struct Body                                                // the same in Crowd.shader
        {
            public Vector4 at, turn, rows, looks;
        }

        public const int Frames = 12;
        public const int Living = 10400;                                  // these are told by several cores at once, each into its own stretch
        private const int Most = 10900;
        public const int Late = 7;                                        // the part for the dead, behind the living

        public static readonly string[] Names = { ZombieCore.Moves.Climb, ZombieCore.Moves.Cling, ZombieCore.Moves.Brace, ZombieCore.Moves.Squash, ZombieCore.Moves.Scramble, ZombieCore.Moves.Reach, ZombieCore.Moves.Shove,
            ZombieCore.Moves.Flail, "Move_0", "Move_1", "Move_2", "Move_3", "Move_5", "Idle_0", "Idle_1", "Idle_2", "Attack_0", "Attack_1", "Attack_2", "Attack_3", "Attack_4" };
        public static readonly float[] Lengths = new float[Names.Length];
        private static readonly Dictionary<string, int> numbers = Names.Select((n, i) => (n, i)).ToDictionary(p => p.n, p => p.i);
        public static int Number(string name) => numbers[name];
        public static bool Once(int clip) => Names[clip][0] == 'A';

        // How far off somebody still has the full body, and still throws a shadow. Halved for weak cards.
        public float Near = 50, Shade = 75;

        private Material material;
        private Mesh full, boxes;
        private Texture2D points, normals;
        private Texture2DArray shirts, trousers;
        private ComputeBuffer bodies;
        private readonly ComputeBuffer[] calls = new ComputeBuffer[3];
        private readonly MaterialPropertyBlock[] blocks = new MaterialPropertyBlock[3];
        private readonly uint[] call = new uint[5];
        private NativeArray<Body> close, distant, other;
        private int closes, distants, others;
        private readonly int[] start = new int[Late + 1], near = new int[Late + 1], far = new int[Late + 1], unseen = new int[Late + 1];
        private readonly Plane[] view = new Plane[6];
        private Vector4 p0, p1, p2, p3, p4;
        private Vector3 eye;
        private int layer;

        public int Drawn => closes + distants;
        public bool Ready => material;

        public static UnityEngine.Shader Shader(string name)
        {
            string file = Path.Combine(Module.Directory, "Bundles", "zombiecore.bundle");
            var bundle = AssetBundle.LoadFromFile(file);
            if (!bundle) throw new IOException("Cannot load " + file);
            try { return bundle.LoadAsset<UnityEngine.Shader>("Assets/" + name + ".shader"); }
            finally { bundle.Unload(false); }
        }

        public Crowd(Settings settings)
        {
            try { Create(settings); }
            catch { Drop(); throw; }
        }

        private UnityEngine.Shader shader;
        private void Create(Settings settings)
        {
            Near = settings.DetailDistance;
            Shade = settings.ShadowDistance;
            if (SystemInfo.graphicsMemorySize < 3500 || SystemInfo.graphicsShaderLevel < 50)
            {
                Near = Mathf.Min(Near, 18);
                Shade = Mathf.Min(Shade, 40);
            }
            shader = Shader("Crowd");
            if (!shader || !shader.isSupported || !SystemInfo.supportsComputeShaders)
                throw new NotSupportedException("无法渲染尸群，请检查资源包和显卡支持 " + SystemInfo.graphicsDeviceName);
            layer = LayerMasks.ENTITY;
            Bake();
            material = new Material(shader) { enableInstancing = true };
            Clothes();
            material.SetTexture("_Points", points);
            material.SetTexture("_Normals", normals);
            bodies = new ComputeBuffer(Most, 64);
            material.SetBuffer("_Bodies", bodies);
            for (int i = 0; i < 3; i++)
            {
                calls[i] = new ComputeBuffer(1, 20, ComputeBufferType.IndirectArguments);
                blocks[i] = new MaterialPropertyBlock();
            }
            close = new NativeArray<Body>(Most, Allocator.Persistent);
            distant = new NativeArray<Body>(Most, Allocator.Persistent);
            other = new NativeArray<Body>(Most, Allocator.Persistent);
        }

        public void Drop()
        {
            bodies?.Release();
            foreach (var c in calls) c?.Release();
            if (close.IsCreated) close.Dispose();
            if (distant.IsCreated) distant.Dispose();
            if (other.IsCreated) other.Dispose();
            foreach (var o in new UnityEngine.Object[] { shader, material, full, boxes, points, normals, shirts, trousers })
                UnityEngine.Object.Destroy(o);
            material = null;
        }

        // ---- once: the movements
        private void Bake()
        {
            var model = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("Characters/Zombie_Server").transform.Find("Character").gameObject);
            model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(90, 0, 0));
            var skeleton = model.transform.Find("Skeleton");
            skeleton.gameObject.SetActive(true);
            var moves = model.GetComponent<Animation>();
            ZombieCore.Moves.Give(moves);
            var skin = model.transform.Find("Model_1").GetComponent<SkinnedMeshRenderer>();
            var body = skin.sharedMesh;
            Vector3[] at = body.vertices, up = body.normals;
            var uv = body.uv;
            var weights = body.boneWeights;
            var binds = body.bindposes;
            var bones = skin.bones;
            int n = at.Length, all = n + 48, rows = Names.Length * Frames;

            full = new Mesh { name = "Zombie", vertices = at, normals = up, uv = uv, uv2 = Enumerable.Range(0, n).Select(i => new Vector2(i, bones[weights[i].boneIndex0].name == "Skull" ? 1 : 0)).ToArray(), triangles = body.triangles };
            // Six boxes, each with one colour out of the clothes: from the largest face of what it stands for.
            Transform B(string p) => skeleton.Find(p);
            var parts = new (Transform from, Transform to, float more, float a, float b, string[] of)[]
            {
                (B("Spine"), B("Spine/Left_Shoulder"), .06f, .25f, .14f, new[] { "Spine" }),
                (B("Spine/Skull"), null, .38f, .165f, .165f, new[] { "Skull" }),
                (B("Spine/Left_Shoulder/Left_Arm"), B("Spine/Left_Shoulder/Left_Arm/Left_Hand"), .42f, .10f, .10f, new[] { "Left_Arm" }),
                (B("Spine/Right_Shoulder/Right_Arm"), B("Spine/Right_Shoulder/Right_Arm/Right_Hand"), .42f, .10f, .10f, new[] { "Right_Arm" }),
                (B("Left_Hip/Left_Leg"), B("Left_Hip/Left_Leg/Left_Foot"), .35f, .12f, .13f, new[] { "Left_Leg", "Left_Foot" }),
                (B("Right_Hip/Right_Leg"), B("Right_Hip/Right_Leg/Right_Foot"), .35f, .12f, .13f, new[] { "Right_Leg", "Right_Foot" })
            };
            var boxUv = new Vector2[48];
            var corners = new List<int>();
            var tri = body.triangles;
            for (int k = 0; k < 6; k++)
            {
                float most = -1;
                Vector2 mid = Vector2.zero;
                for (int i = 0; i < tri.Length; i += 3)
                {
                    if (!parts[k].of.Contains(bones[weights[tri[i]].boneIndex0].name))
                        continue;
                    float size = Vector3.Cross(at[tri[i + 1]] - at[tri[i]], at[tri[i + 2]] - at[tri[i]]).sqrMagnitude;
                    if (size > most) { most = size; mid = (uv[tri[i]] + uv[tri[i + 1]] + uv[tri[i + 2]]) / 3; }
                }
                for (int i = 0; i < 8; i++)
                    boxUv[k * 8 + i] = mid;
                foreach (int i in new[] { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 })
                    corners.Add(k * 8 + i);
            }
            boxes = new Mesh { name = "Zombie boxes", vertices = new Vector3[48], normals = Enumerable.Repeat(Vector3.up, 48).ToArray(), uv = boxUv, uv2 = Enumerable.Range(n, 48).Select(i => new Vector2(i, 0)).ToArray(), triangles = corners.ToArray() };
            foreach (var m in new[] { full, boxes })
                m.bounds = new Bounds(Vector3.up, Vector3.one * 4);

            var p = new Vector4[all * rows];
            var q = new Vector4[all * rows];
            for (int c = 0; c < Names.Length; c++)
            {
                var state = moves[Names[c]];
                Lengths[c] = state.clip.length;
                bool once = Once(c);
                for (int f = 0; f < Frames; f++)
                {
                    state.clip.SampleAnimation(model, state.clip.length * f / (once ? Frames - 1f : Frames));
                    int row = (c * Frames + f) * all;
                    var turns = new Matrix4x4[bones.Length];
                    for (int i = 0; i < bones.Length; i++)
                        turns[i] = bones[i].localToWorldMatrix * binds[i];
                    for (int i = 0; i < n; i++)
                    {
                        var m = turns[weights[i].boneIndex0];
                        p[row + i] = m.MultiplyPoint3x4(at[i]);
                        q[row + i] = m.MultiplyVector(up[i]).normalized;
                    }
                    for (int k = 0; k < 6; k++)
                    {
                        var part = parts[k];
                        var last = part.to ? part.to : part.from;
                        Vector3 a = part.from.position, along = last.rotation * Vector3.left, b = last.position + along * part.more;
                        var d = (b - a).normalized;
                        var side = Vector3.ProjectOnPlane(part.from.rotation * Vector3.up, d).normalized;
                        var out_ = Vector3.Cross(d, side);
                        for (int i = 0; i < 8; i++)
                        {
                            float sa = (i & 1) == 0 ? -1 : 1, sb = (i & 2) == 0 ? -1 : 1;
                            bool end = (i & 4) != 0;
                            p[row + n + k * 8 + i] = (end ? b : a) + side * sa * part.a + out_ * sb * part.b;
                            q[row + n + k * 8 + i] = (side * sa + out_ * sb + d * (end ? .7f : -.7f)).normalized;
                        }
                    }
                }
            }
            points = Table(all, rows, p);
            normals = Table(all, rows, q);
            UnityEngine.Object.DestroyImmediate(model);
        }

        private static Texture2D Table(int w, int h, Vector4[] data)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            t.SetPixelData(data, 0);
            t.Apply(false, true);
            return t;
        }

        // The clothes of the map's zombies, one upon the other; the last of each is none at all.
        private void Clothes()
        {
            var slots = LevelZombies.tables[0].slots;
            Texture2DArray All(IEnumerable<Texture2D> pictures)
            {
                var list = pictures.ToList();
                const int size = 128;
                var a = new Texture2DArray(size, size, list.Count + 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                var sheet = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var old = RenderTexture.active;
                for (int i = 0; i <= list.Count; i++)
                {
                    RenderTexture.active = rt;
                    GL.Clear(true, true, Color.clear);
                    if (i < list.Count && list[i])
                        Graphics.Blit(list[i], rt);
                    RenderTexture.active = rt;
                    sheet.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                    a.SetPixels32(sheet.GetPixels32(), i);
                }
                RenderTexture.active = old;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(sheet);
                a.Apply(false, true);
                return a;
            }
            shirts = All(slots[0].table.Select(s => (Assets.find(EAssetType.ITEM, s.item) as ItemShirtAsset)?.shirt as Texture2D));
            trousers = All(slots[1].table.Select(s => (Assets.find(EAssetType.ITEM, s.item) as ItemPantsAsset)?.pants as Texture2D));
            material.SetTexture("_Shirts", shirts);
            material.SetTexture("_Trousers", trousers);
            material.SetTexture("_Face", Assets.findMasterBundleByName("core.masterbundle").assetBundle.LoadAsset<Texture2D>("Assets/CoreMasterBundle/Items/Faces/19/Texture.png"));
            material.SetColor("_Skin", new Color32(99, 124, 99, 255));
        }

        // ---- every frame
        public void Begin(Camera camera)
        {
            closes = distants = others = 0;
            for (int i = 0; i <= Late; i++)
                near[i] = far[i] = unseen[i] = 0;
            start[Late] = Living;
            if (!material || !camera)
                return;
            eye = camera.transform.position;
            GeometryUtility.CalculateFrustumPlanes(camera, view);
            Vector4 V(Plane p) => new Vector4(p.normal.x, p.normal.y, p.normal.z, p.distance + 1.6f);
            p0 = V(view[0]); p1 = V(view[1]); p2 = V(view[2]); p3 = V(view[3]); p4 = V(view[4]);
        }

        private static bool Out(in Vector4 p, in Vector3 a) => p.x * a.x + p.y * a.y + p.z * a.z + p.w < 0;

        public void Open(int part, int from) => start[part] = from;

        public void Add(int part, in Vector3 at, in Quaternion turn, float size, float one, float two, float between, float shirt, float trouser, float shade, float blood = 0)
        {
            float x = at.x - eye.x, y = at.y - eye.y, z = at.z - eye.z, d = x * x + y * y + z * z;
            var mid = new Vector3(at.x, at.y + .8f, at.z);
            bool hidden = Out(p0, mid) || Out(p1, mid) || Out(p2, mid) || Out(p3, mid) || Out(p4, mid);
            if (hidden && d > Shade * Shade)
                return;
            var b = new Body { at = new Vector4(at.x, at.y, at.z, size), turn = new Vector4(turn.x, turn.y, turn.z, turn.w), rows = new Vector4(one, two, between, (int)(blood * 100) / 100f), looks = new Vector4(shirt, trouser, shade, 0) };
            if (hidden)
                other[start[part] + unseen[part]++] = b;
            else if (d < Near * Near)
                close[start[part] + near[part]++] = b;
            else
                distant[start[part] + far[part]++] = b;
        }

        public void End()
        {
            if (!material)
                return;
            int at = 0;
            int All(NativeArray<Body> from, int[] many)
            {
                int first = at;
                for (int i = 0; i <= Late; i++)
                    if (many[i] > 0)
                    {
                        bodies.SetData(from, start[i], at, many[i]);
                        at += many[i];
                    }
                return at - first;
            }
            closes = All(close, near);
            distants = All(distant, far);
            others = All(other, unseen);
            if (at == 0)
                return;
            Call(0, full, 0, closes, ShadowCastingMode.Off);
            Call(1, boxes, closes, distants, ShadowCastingMode.Off);
            if (Shade > 0)
                Call(2, boxes, 0, closes + distants + others, ShadowCastingMode.ShadowsOnly);
        }

        private void Call(int i, Mesh mesh, int from, int n, ShadowCastingMode shadows)
        {
            if (n == 0)
                return;
            call[0] = mesh.GetIndexCount(0);
            call[1] = (uint)n;
            calls[i].SetData(call);
            blocks[i].SetInt("_Start", from);
            Graphics.DrawMeshInstancedIndirect(mesh, 0, material, new Bounds(new Vector3(Place.X, 0, Place.Z), Vector3.one * 2000), calls[i], 0, blocks[i], shadows, shadows == ShadowCastingMode.Off, layer);
        }
    }
}
