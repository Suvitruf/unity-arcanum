Shader "Arcanum/ScreenGain"
{
    // A full-screen layer that multiplies what is already drawn by 1 + _Gain, _Gain from 0 to 1 — the game's
    // Brightness option (ScreenBrightness). The blend unit clamps at white, as the original's gamma ramp does.
    Properties
    {
        [PerRendererData] _MainTex ("Unused", 2D) = "white" {}
        _Gain ("Gain", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest Always
        Blend DstColor One, Zero One

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float _Gain;

            float4 vert(float4 vertex : POSITION) : SV_POSITION { return UnityObjectToClipPos(vertex); }

            float4 frag() : SV_Target { return float4(_Gain, _Gain, _Gain, 1); }
            ENDCG
        }
    }
}
