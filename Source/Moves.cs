using System;
using System.Collections.Generic;
using SDG.Unturned;
using UnityEngine;

namespace ZombieCore
{
    // Movements the game does not have, made for its zombies out of directions: where each limb points in the zombie's own space (x right, y up, z ahead) at some
    // moments. All zombies share the clips.
    internal static class Moves
    {
        // Climb: hand over hand. Cling: holds on. Brace: bears others on his back. Squash: lies under them and struggles. Scramble: up a slope on hands and feet.
        // Reach: on top, for more. Shove: in the crowd. Flail: falling.
        public const string Climb = "Tide_Climb", Cling = "Tide_Cling", Brace = "Tide_Brace", Squash = "Tide_Squash", Scramble = "Tide_Scramble", Reach = "Tide_Reach", Shove = "Tide_Shove", Flail = "Tide_Flail";

        private static Dictionary<string, AnimationClip> clips;

        private sealed class Key
        {
            public float t, up = .74f, back;                              // time; how high the hips are and how far behind
            public Vector3 spine = Vector3.up, skull = Vector3.up;
            public Vector3 la, lh, ra, rh, ll, lf, rl, rf;                // arm and hand, leg and foot, left and right

            // The same with left and right exchanged, at another time.
            public Key Mirror(float at)
            {
                Vector3 M(Vector3 v) => new Vector3(-v.x, v.y, v.z);
                return new Key { t = at, up = up, back = back, spine = M(spine), skull = M(skull), la = M(ra), lh = M(rh), ra = M(la), rh = M(lh), ll = M(rl), lf = M(rf), rl = M(ll), rf = M(lf) };
            }

            public Key At(float at) => new Key { t = at, up = up, back = back, spine = spine, skull = skull, la = la, lh = lh, ra = ra, rh = rh, ll = ll, lf = lf, rl = rl, rf = rf };
        }

        private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z).normalized;

        public static void Give(Animation to)
        {
            if (clips == null || clips.Count == 0 || !clips[Climb])
                Make();
            foreach (var c in clips)
                to.AddClip(c.Value, c.Key);
        }

        private static void Make()
        {
            clips = new Dictionary<string, AnimationClip>();
            var pull = new Key { up = .72f, spine = V(.10f, 1, .10f), skull = V(-.05f, .92f, -.30f), la = V(-.22f, .95f, .25f), lh = V(.05f, .96f, .28f), ra = V(.62f, -.30f, .70f), rh = V(-.05f, .85f, .52f),
                ll = V(-.12f, -1, .08f), lf = V(-.03f, -1, -.10f), rl = V(.42f, -.18f, .88f), rf = V(.05f, -.95f, -.25f) };
            var mid = new Key { t = .2f, up = .82f, spine = V(0, 1, .16f), skull = V(0, .95f, -.20f), la = V(-.45f, .60f, .60f), lh = V(0, .85f, .50f), ra = V(.45f, .55f, .65f), rh = V(0, .95f, .30f),
                ll = V(-.28f, -.75f, .60f), lf = V(-.03f, -1, -.15f), rl = V(.28f, -.72f, .62f), rf = V(.03f, -1, -.15f) };
            Add(Climb, .8f, pull, mid, pull.Mirror(.4f), mid.Mirror(.6f), pull.At(.8f));

            var hold = new Key { spine = V(.06f, 1, .14f), skull = V(.25f, .90f, .10f), la = V(-.35f, .88f, .32f), lh = V(.10f, .92f, .35f), ra = V(.55f, .45f, .70f), rh = V(-.10f, .90f, .42f),
                ll = V(-.30f, -.62f, .72f), lf = V(-.05f, -.98f, -.18f), rl = V(.18f, -.95f, .25f), rf = V(.05f, -1, -.12f) };
            Add(Cling, 2.6f, hold,
                new Key { t = .9f, up = .70f, spine = V(-.05f, 1, .20f), skull = V(-.30f, .88f, 0), la = V(-.40f, .84f, .36f), lh = V(.10f, .92f, .35f), ra = V(.40f, .72f, .56f), rh = V(0, .95f, .30f),
                    ll = V(-.30f, -.58f, .75f), lf = V(-.05f, -.98f, -.18f), rl = V(.24f, -.90f, .35f), rf = V(.05f, -1, -.12f) },
                new Key { t = 1.5f, up = .75f, spine = V(.02f, 1, .10f), skull = V(.05f, .90f, -.35f), la = V(-.33f, .90f, .28f), lh = V(.10f, .92f, .35f), ra = V(.30f, .92f, .25f), rh = V(-.05f, .96f, .28f),
                    ll = V(-.34f, -.45f, .82f), lf = V(-.05f, -.98f, -.18f), rl = V(.18f, -.95f, .25f), rf = V(.05f, -1, -.12f) },
                hold.At(2.6f));

            var bear = new Key { up = .50f, back = -.18f, spine = V(.05f, .22f, .97f), skull = V(0, .35f, .94f), la = V(-.32f, -.90f, .25f), lh = V(-.05f, -.98f, .15f), ra = V(.32f, -.88f, .32f), rh = V(.05f, -.98f, .10f),
                ll = V(-.28f, -.55f, .78f), lf = V(-.05f, -.55f, -.83f), rl = V(.30f, -.70f, .62f), rf = V(.05f, -.75f, -.65f) };
            Add(Brace, 1.4f, bear,
                new Key { t = .5f, up = .45f, back = -.18f, spine = V(-.06f, .16f, .98f), skull = V(.18f, .20f, .96f), la = V(-.42f, -.82f, .30f), lh = V(-.05f, -.97f, .20f), ra = V(.40f, -.82f, .36f), rh = V(.05f, -.97f, .15f),
                    ll = V(-.32f, -.48f, .80f), lf = V(-.05f, -.48f, -.87f), rl = V(.34f, -.62f, .70f), rf = V(.05f, -.68f, -.72f) },
                bear.At(1.4f));

            var flat = new Key { up = .20f, back = -.28f, spine = V(.12f, .10f, .98f), skull = V(.35f, .30f, .88f), la = V(-.80f, .05f, .58f), lh = V(-.15f, .25f, .95f), ra = V(.85f, .02f, .30f), rh = V(.45f, .05f, .88f),
                ll = V(-.40f, 0, -.90f), lf = V(-.15f, .05f, -.98f), rl = V(.55f, .02f, -.75f), rf = V(-.10f, .05f, -.98f) };
            Add(Squash, 1.9f, flat,
                new Key { t = .6f, up = .22f, back = -.26f, spine = V(-.10f, .14f, .98f), skull = V(-.25f, .55f, .80f), la = V(-.45f, .35f, .82f), lh = V(0, .55f, .84f), ra = V(.90f, .02f, .18f), rh = V(.60f, .02f, .78f),
                    ll = V(-.62f, .02f, -.70f), lf = V(-.10f, .30f, -.94f), rl = V(.38f, .02f, -.90f), rf = V(0, .05f, -1) },
                new Key { t = 1.2f, up = .19f, back = -.28f, spine = V(.05f, .08f, 1), skull = V(.10f, .20f, .96f), la = V(-.60f, .20f, .75f), lh = V(-.10f, -.05f, .98f), ra = V(.60f, .30f, .72f), rh = V(.10f, .45f, .88f),
                    ll = V(-.42f, 0, -.88f), lf = V(-.10f, .05f, -.98f), rl = V(.60f, .02f, -.72f), rf = V(-.05f, .35f, -.92f) },
                flat.At(1.9f));

            var up1 = new Key { up = .50f, back = -.22f, spine = V(.14f, .48f, .86f), skull = V(-.05f, .75f, .62f), la = V(-.20f, .10f, .97f), lh = V(0, -.30f, .95f), ra = V(.35f, -.92f, -.05f), rh = V(.05f, -.90f, .40f),
                ll = V(-.15f, -.75f, -.62f), lf = V(0, -.72f, -.70f), rl = V(.28f, -.35f, .90f), rf = V(0, -.95f, -.30f) };
            Add(Scramble, .52f, up1, up1.Mirror(.26f), up1.At(.52f));

            var grab = new Key { spine = V(.10f, 1, .12f), skull = V(0, .88f, -.35f), la = V(-.18f, .95f, .22f), lh = V(-.02f, .98f, .15f), ra = V(.35f, .55f, .70f), rh = V(.05f, .92f, .35f),
                ll = V(-.14f, -1, .04f), lf = V(-.02f, -1, 0), rl = V(.20f, -.95f, .18f), rf = V(.02f, -1, -.12f) };
            Add(Reach, .9f, grab, grab.Mirror(.45f), grab.At(.9f));

            var push = new Key { up = .70f, spine = V(.08f, .94f, .34f), skull = V(-.05f, .96f, .20f), la = V(-.18f, .12f, .97f), lh = V(.05f, .22f, .97f), ra = V(.45f, -.20f, .85f), rh = V(-.10f, .35f, .93f),
                ll = V(-.12f, -.92f, .36f), lf = V(0, -1, .02f), rl = V(.12f, -.88f, -.45f), rf = V(.02f, -.95f, -.28f) };
            Add(Shove, 1.05f, push, push.Mirror(.52f), push.At(1.05f));

            var fall = new Key { spine = V(.15f, 1, -.10f), skull = V(0, .85f, -.45f), la = V(-.75f, .62f, .15f), lh = V(-.30f, .90f, .25f), ra = V(.92f, .05f, -.35f), rh = V(.60f, .55f, -.50f),
                ll = V(-.30f, -.60f, .74f), lf = V(-.05f, -.95f, -.25f), rl = V(.30f, -.80f, -.50f), rf = V(.05f, -.50f, -.85f) };
            Add(Flail, .46f, fall, fall.Mirror(.23f), fall.At(.46f));
        }

        private static void Add(string name, float length, params Key[] keys)
        {
            var model = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("Characters/Zombie_Server").transform.Find("Character").gameObject);
            model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(90, 0, 0));       // as in the zombie: the skeleton turns it back
            var bones = model.transform.Find("Skeleton");
            var clip = new AnimationClip { name = name, legacy = true, wrapMode = WrapMode.Loop };
            var turns = new Dictionary<string, List<(float, Quaternion)>>();
            var places = new[] { "Skeleton/Spine", "Skeleton/Left_Hip", "Skeleton/Right_Hip" };
            var height = new List<Keyframe>();
            var depth = new List<Keyframe>();
            foreach (var k in keys)
            {
                height.Add(new Keyframe(k.t, k.up));
                depth.Add(new Keyframe(k.t, k.back));
                void Turn(string path, Vector3 to)
                {
                    var b = bones.Find(path);
                    b.localRotation = Rest(path);
                    b.rotation = Quaternion.FromToRotation(b.rotation * Vector3.left, to) * b.rotation;       // every limb goes on along its -x
                    Note(path, b);
                }
                void Note(string path, Transform b)
                {
                    if (!turns.TryGetValue(path, out var l))
                        turns[path] = l = new List<(float, Quaternion)>();
                    l.Add((k.t, b.localRotation));
                }
                Turn("Spine", k.spine);
                foreach (string s in new[] { "Spine/Left_Shoulder", "Spine/Right_Shoulder", "Left_Hip", "Right_Hip" })
                {
                    bones.Find(s).localRotation = Rest(s);
                    Note(s, bones.Find(s));
                }
                Turn("Spine/Skull", k.skull);
                Turn("Spine/Left_Shoulder/Left_Arm", k.la);
                Turn("Spine/Left_Shoulder/Left_Arm/Left_Hand", k.lh);
                Turn("Spine/Right_Shoulder/Right_Arm", k.ra);
                Turn("Spine/Right_Shoulder/Right_Arm/Right_Hand", k.rh);
                Turn("Left_Hip/Left_Leg", k.ll);
                Turn("Left_Hip/Left_Leg/Left_Foot", k.lf);
                Turn("Right_Hip/Right_Leg", k.rl);
                Turn("Right_Hip/Right_Leg/Right_Foot", k.rf);
            }
            foreach (var t in turns)
                for (int axis = 0; axis < 4; axis++)
                {
                    var c = new AnimationCurve();
                    var before = t.Value[0].Item2;
                    foreach (var (at, q0) in t.Value)
                    {
                        var q = Quaternion.Dot(before, q0) < 0 ? new Quaternion(-q0.x, -q0.y, -q0.z, -q0.w) : q0;
                        before = q;
                        c.AddKey(at, q[axis]);
                    }
                    Smooth(c);
                    clip.SetCurve("Skeleton/" + t.Key, typeof(Transform), "localRotation." + "xyzw"[axis], c);
                }
            foreach (string p in places)
            {
                clip.SetCurve(p, typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, length, 0));
                clip.SetCurve(p, typeof(Transform), "localPosition.y", Smooth(new AnimationCurve(height.ToArray())));
                clip.SetCurve(p, typeof(Transform), "localPosition.z", Smooth(new AnimationCurve(depth.ToArray())));
            }
            clip.EnsureQuaternionContinuity();
            clips[name] = clip;
            UnityEngine.Object.DestroyImmediate(model);
        }

        private static AnimationCurve Smooth(AnimationCurve c)
        {
            for (int i = 0; i < c.length; i++)
                c.SmoothTangents(i, 0);
            return c;
        }

        // How the bones stand when he stands with his arms out: as the model was made.
        private static Quaternion Rest(string path)
        {
            switch (path.Substring(path.LastIndexOf('/') + 1))
            {
                case "Spine": return Quaternion.Euler(0, 0, 270);
                case "Left_Shoulder": return Quaternion.Euler(0, 0, 90);
                case "Right_Shoulder": return Quaternion.Euler(0, 0, 270);
                case "Right_Hip": return Quaternion.Euler(0, 0, 180);
                case "Left_Leg": return Quaternion.Euler(0, 0, 90);
                case "Right_Leg": return Quaternion.Euler(0, 0, 270);
                default: return Quaternion.identity;
            }
        }
    }
}
