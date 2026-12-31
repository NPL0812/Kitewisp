// One full-screen triangle. Texture coordinates and original masks share the
// top-left origin. Walk the stack backward to avoid full-size intermediate targets.
Texture2D scene : register(t0);
Texture2D masks : register(t1);
Texture2D grain : register(t2);
Texture2D low : register(t3);
SamplerState smoothClamp : register(s0);

cbuffer Motion : register(b0) {
    float4 frame;  // seconds, uv span, bloom strength
    float4 glow;   // tint, threshold
    float4 motion[4]; // scroll speed, noise scale, exponent, phase
    float4 direction[4]; // direction x/y, pixel swing in texture units x/y
    float4 effects;
};
struct Vertex {float4 position:SV_POSITION;float2 uv:TEXCOORD0;};
Vertex VS(uint n:SV_VertexID) {
    Vertex r;
    r.uv=float2((n << 1)&2,n&2);
    r.position=float4(r.uv*float2(2,-2)+float2(-1,1),0,1);
    return r;
}
float oscillator(float phase,float time,float power,float4 freq){
    float4 s=sin(phase+freq*time);
    if(abs(power-1)>0.0001)s=sign(s)*pow(abs(s),power);
    return dot(s, float4(1,1,1,1));
}
float2 displace(float2 uv,uint i) {
    float weight=masks.SampleLevel(smoothClamp,uv,0)[i];
    [branch] if(weight<0.001) return uv;
    float4 p=motion[i], v=direction[i];
    float2 axis=float2(dot(uv,float2(v.x,-v.y)),dot(uv,v.yx));
    float phase=(grain.SampleLevel(smoothClamp,uv*p.y,0).r*6.2831853+dot(axis,float2(10,5)))*p.w;
    float clock=frame.x*p.x;
    float horizontal=oscillator(phase,clock,p.z,float4(1,-0.16161616,0.0083333,-0.00019841));
    float vertical=oscillator(phase+0.4,clock,p.z,float4(-0.5,0.041666666,-0.0013888889,0.000024801587));
    return uv+float2(horizontal,vertical)*v.zw*weight;
}
// A small independent approximation of snow, fireflies, fog and embers.
// Each cell has a seed, lifetime, drift and fall speed. No scene scripts.
float specks(float2 uv,float density,float rise,float radius){
    float t=frame.x;
    float2 pos=uv*float2(1.8,1)*density;
    pos.y+=t*rise;
    pos.x+=sin(pos.y*.16+t*.47)*.18;
    float2 id=floor(pos);
    float2 seed=frac((id.x+7.0)*(id.y+31.0)*float2(.38693,.70483));
    float2 center=.21+seed*.58+.1*sin(t*.92+seed.yx*16.0);
    float2 q=frac(pos)-center;
    float bright=.45+.45*sin(t*(.4+seed.x)+seed.y*25);
    return bright*exp2(-dot(q,q)/(radius*radius));
}
float4 PS(Vertex input) : SV_Target {
    float2 uv=(input.uv-0.5)*frame.yz+0.5;
#if MEDIA == 2
    return float4(scene.SampleLevel(smoothClamp,uv,0).rgb,1);
#elif MEDIA == 1
    float4 pixel=scene.SampleLevel(smoothClamp,uv,0);
    return float4(lerp(float3(.10,.09,.15),pixel.rgb,pixel.a),1);
#else
    [unroll] for(int i=SWAY_PASSES-1;i>=0;--i) uv=displace(uv,i);
    float3 color=scene.SampleLevel(smoothClamp,uv,0).rgb;
#if BLOOM
    float3 ambient=low.SampleLevel(smoothClamp,uv,0).rgb;
    float light=saturate((dot(ambient,float3(.299,.587,.114))-glow.w)/(1-glow.w));
    color+=ambient*glow.rgb*(light*frame.w);
#endif
    uint flags=(uint)effects.x;
    if(flags&1)color+=.8*specks(uv,11,-.41,.019)+.4*specks(uv,6,-.26,.026);
    if(flags&2)color+=float3(1,.83,.47)*specks(uv,7,.055,.033);
    if(flags&4)color+=float3(1,.41,.15)*specks(uv,10,.44,.024);
    if(flags&8)color=lerp(color,float3(.74,.76,.87),.075*uv.y*(1+sin(uv.x*7+uv.y*4-frame.x*.29)));
    return float4(saturate(color),1);
#endif
}
