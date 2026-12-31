// The whole horde in a few calls. Where each corner of the body is at each moment of each movement stands in a texture (a row for a moment, a column for a corner),
// and what each zombie does in a buffer.
Shader "ZombieCore/Crowd"
{
    Properties
    {
        _Points ("Points", 2D) = "black" {}
        _Normals ("Normals", 2D) = "black" {}
        _Shirts ("Shirts", 2DArray) = "" {}
        _Trousers ("Trousers", 2DArray) = "" {}
        _Face ("Face", 2D) = "black" {}
        _Skin ("Skin", Color) = (.39, .49, .39, 1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Lambert vertex:vert addshadow nolightmap nodynlightmap nodirlightmap nometa nolppv noshadowmask
        #pragma instancing_options procedural:setup
        #pragma target 4.5
        #pragma only_renderers d3d11 vulkan glcore
        #include "UnityCG.cginc"

        struct Body { float4 at; float4 turn; float4 rows; float4 looks; };      // place and size; turn; two moments, how far between them, blood; shirt, trousers, shade

        #ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
        StructuredBuffer<Body> _Bodies;
        uint _Start;
        #endif
        sampler2D _Face;
        sampler2D_float _Points, _Normals;                                       // read in the middle of their points, never between two
        float4 _Points_TexelSize;
        UNITY_DECLARE_TEX2DARRAY(_Shirts);
        UNITY_DECLARE_TEX2DARRAY(_Trousers);
        fixed4 _Skin;

        struct Corner
        {
            float4 vertex : POSITION;
            float3 normal : NORMAL;
            float4 texcoord : TEXCOORD0;
            float4 texcoord1 : TEXCOORD1;                                        // x: which corner, y: of the head
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Input { float2 place; float4 looks; float blood; };

        float Chance(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

        float3x3 Turn(float4 q)
        {
            float3 a = q.xyz * 2, b = q.xyz * a, c = q.xxy * a.yzz, d = q.www * a;
            return float3x3(1 - b.y - b.z, c.x - d.z, c.y + d.y,  c.x + d.z, 1 - b.x - b.z, c.z - d.x,  c.y - d.y, c.z + d.x, 1 - b.x - b.y);
        }

        void setup()
        {
        #ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
            Body b = _Bodies[unity_InstanceID + _Start];
            float3x3 m = Turn(b.turn);
            float s = b.at.w, i = 1 / s;
            unity_ObjectToWorld = float4x4(float4(m[0] * s, b.at.x), float4(m[1] * s, b.at.y), float4(m[2] * s, b.at.z), float4(0, 0, 0, 1));
            float3x3 t = transpose(m) * i;
            unity_WorldToObject = float4x4(float4(t[0], -dot(t[0], b.at.xyz)), float4(t[1], -dot(t[1], b.at.xyz)), float4(t[2], -dot(t[2], b.at.xyz)), float4(0, 0, 0, 1));
        #endif
        }

        void vert(inout Corner v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.place = v.texcoord.xy;
        #ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
            Body b = _Bodies[unity_InstanceID + _Start];
            float k = (v.texcoord1.x + .5) * _Points_TexelSize.x;
            float4 one = float4(k, (b.rows.x + .5) * _Points_TexelSize.y, 0, 0), two = float4(k, (b.rows.y + .5) * _Points_TexelSize.y, 0, 0);
            v.vertex = float4(lerp(tex2Dlod(_Points, one).xyz, tex2Dlod(_Points, two).xyz, b.rows.z), 1);
            v.normal = normalize(lerp(tex2Dlod(_Normals, one).xyz, tex2Dlod(_Normals, two).xyz, b.rows.z));
            o.looks = float4(b.looks.xyz, v.texcoord1.y);
            o.blood = b.rows.w;
        #endif
        }

        void surf(Input i, inout SurfaceOutput o)
        {
            fixed3 c = _Skin.rgb;
            float2 e = (i.place - float2(.75, .875)) * 8;                        // the front of the head: an eighth of the sheet each way
            fixed4 f = tex2Dlod(_Face, float4(e, 0, 0));
            c = lerp(c, f.rgb, f.a * i.looks.w * step(0, e.x) * step(e.x, 1) * step(0, e.y) * step(e.y, 1));
            fixed4 t = UNITY_SAMPLE_TEX2DARRAY(_Trousers, float3(i.place, floor(i.looks.y + .5)));
            c = lerp(c, t.rgb, t.a);
            fixed4 s = UNITY_SAMPLE_TEX2DARRAY(_Shirts, float3(i.place, floor(i.looks.x + .5)));
            c = lerp(c, s.rgb, s.a);
            // Blood is not a thing of its own, it is painted on the body here: in squares like all the clothes, large ones with smaller about them, on each other places.
            if (i.blood > 0)
            {
                float seed = floor(i.blood * 100 + .5) + floor(i.looks.x + .5) * 7 + floor(i.looks.y + .5) * 3, much = i.blood;      // whole numbers: the least unevenness between two dots would be snow
                float2 large = floor(i.place * 16), fine = floor(i.place * 40);
                float seen = saturate(1.6 - 40 * length(fwidth(i.place)) * 1.6);         // the small ones fade before they are smaller than a dot of the picture
                float wet = step(Chance(large + seed), much * .5) * lerp(.75, step(.25, Chance(fine + seed)), seen) + step(Chance(fine - seed), much * .12) * seen;
                c = lerp(c, fixed3(.36, .035, .03) * (.8 + .4 * Chance(large)), saturate(wet) * .92);
            }
            o.Albedo = c * i.looks.z;
        }
        ENDCG
    }
}
