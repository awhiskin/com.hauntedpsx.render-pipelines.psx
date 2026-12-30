Shader "Hidden/HauntedPS1/SunDepth"
{
    Properties
    {
        _MainTex("Cut out by its alpha", 2D) = "white" {}
        _Cut("Cut", Float) = 0
    }
    SubShader
    {
        Pass
        {
            Cull Off ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma target 4.5
            #pragma multi_compile_local_vertex _ _COPIES
            #include "UnityCG.cginc"
            float4x4 _SunView;
            sampler2D _MainTex;
            float _Cut;
            struct Corner { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
#if defined(_COPIES)
            StructuredBuffer<float4x4> _SunCopies; // where each copy of a mesh stands
            int _SunFirstCopy;
            Corner Vertex(appdata_base v, uint copy : SV_InstanceID)
            {
                float4x4 place = _SunCopies[_SunFirstCopy + copy];
#else
            Corner Vertex(appdata_base v)
            {
                float4x4 place = unity_ObjectToWorld;
#endif
                Corner o;
                o.position = mul(_SunView, mul(place, float4(v.vertex.xyz, 1)));
                o.uv = v.texcoord.xy;
                return o;
            }
            float4 Fragment(Corner i) : SV_Target
            {
                clip(tex2D(_MainTex, i.uv).a - _Cut);
                return 0;
            }
            ENDHLSL
        }
    }
}
