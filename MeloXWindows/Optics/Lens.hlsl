// Adapted from Kyant Backdrop 2.0.0, Copyright 2025 Kyant (Apache-2.0).
// Modified for D3D11 compute, finite capsule center, vibrancy and normal rim.
// See NOTICE.txt and LICENSE-Apache-2.0.txt.
Texture2D<float4> backdrop : register(t0);
SamplerState clamped : register(s0);
RWTexture2D<float4> result : register(u0);
cbuffer Params : register(b0) { uint width, height, mode, lightTheme; };

float3 tap(float2 pixel) {
    float2 uv=pixel/float2(width,height);
    return backdrop.SampleLevel(clamped,uv,0).bgr;
}
float3 softened(float2 p) {
    if(mode<3) return tap(p);
    float2 q=float2(2.6*height/54.,0);
    return (4*tap(p)+2*(tap(p+q)+tap(p-q)+tap(p+q.yx)+tap(p-q.yx))+
        tap(p+2*q)+tap(p-2*q)+tap(p+2*q.yx)+tap(p-2*q.yx))/16;
}
[numthreads(8,8,1)]
void main(uint3 tid : SV_DispatchThreadID) {
    if(tid.x>=width || tid.y>=height) return;
    float2 p=float2(tid.xy)+.5;
    float2 halfSize=float2(width,height)*.5;
    float2 c=p-halfSize;
    float r=min(halfSize.x,halfSize.y);
    float2 v=float2(c.x-clamp(c.x,r-halfSize.x,halfSize.x-r),c.y);
    float sd=length(v)-r;
    float2 n=v/max(length(v),.0001);
    float scale=height/54.;
    float x=saturate(1+sd/min(16.*scale,r));
    float d=-18*scale*(1-sqrt(max(0.,1-x*x)));
    float2 bend=n*d;
    float2 base=p+bend;
    float2 delta=bend*(c.x*c.y)/(halfSize.x*halfSize.y);
    float3 rgb=softened(base);
    if(mode==0) rgb=tap(p);
    if(mode>=2 && x>0) {
        float3 a=softened(base+delta),b=softened(base+delta*(2./3.)),e=softened(base+delta/3.);
        float3 f=softened(base-delta/3.),g=softened(base-delta*(2./3.)),h=softened(base-delta);
        rgb=float3((a.r+b.r+e.r)/3.5+h.r/7.,b.g/7.+(e.g+rgb.g+f.g)/3.5,(f.b+g.b+h.b)/3.);
    }
    if(mode==3) {
        float l=dot(rgb,float3(.2126,.7152,.0722));
        rgb=saturate(lerp(l.xxx,rgb,1.5));
        float rim=pow(abs(dot(n,float2(-.6,-.8))),4)*exp(-abs(sd)*.86/scale);
        // Preserve the chromatic rim but attenuate the reading plane. A neutral
        // floor/ceiling protects black/white labels against bright album art.
        float interior=smoothstep(1.,8.,-sd/scale);
        float3 tint=lightTheme!=0?float3(.96,.96,.98):float3(.07,.07,.09);
        rgb=lerp(rgb,tint,.20+.22*interior);
        float peak=max(rgb.r,max(rgb.g,rgb.b));
        float3 readable=lightTheme!=0?max(rgb,.59):rgb*min(1.,.43/max(.001,peak));
        rgb=lerp(rgb,readable,interior)+rim*.47;
    }
    result[tid.xy]=float4(saturate(rgb.bgr),1);
}
