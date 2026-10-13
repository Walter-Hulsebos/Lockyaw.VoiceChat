Shader "Lockyaw Voice Chat/Sample Surface" {
    Properties {
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
    }
    SubShader {
        Tags { "RenderType" = "Opaque" }
        Pass {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            CGPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "UnityCG.cginc"

            struct VertexInput {
                float4 position : POSITION;
                float3 normal : NORMAL;
            };

            struct VertexOutput {
                float4 position : SV_POSITION;
                float3 normal : TEXCOORD0;
            };

            float4 _BaseColor;

            VertexOutput Vertex(VertexInput input) {
                VertexOutput output;
                output.position = UnityObjectToClipPos(input.position);
                output.normal = UnityObjectToWorldNormal(input.normal);
                return output;
            }

            float4 Fragment(VertexOutput input) : SV_Target {
                float lighting = .35 + .65 * saturate(dot(normalize(input.normal), normalize(float3(.4, .8, .3))));
                return float4(_BaseColor.rgb * lighting, _BaseColor.a);
            }
            ENDCG
        }
    }
}