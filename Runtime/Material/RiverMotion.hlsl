// xy = amplitude in metres and shared simulation time.
float4 _RiverMotion, _RiverA, _RiverB, _RiverC, _RiverStamp;

float3 SwellTerm(float2 xz, float time, float4 k)
{
    float s, c;
    sincos(dot(xz,k.xy) + time*k.z, s,c);
    return float3(s, c*k.xy) * k.w;
}

int _RiverPulseCount;
float4 _RiverPulses[16];

// A compact crest with a trough on either side. Evaluate the derivative
// for the sky reflection as well as displacing the mesh itself.
float3 RiverPulses(float2 xz)
{
    float3 value=0;
    [loop] for(int j=0;j<_RiverPulseCount;j++)
    {
        float4 h=_RiverPulses[j];
        float2 delta=xz-h.xy;
        float r=length(delta);
        float q=(r-h.z)/1.65;
        float e=1-q*q;
        if(e<=0) continue;
        value.x+=h.w*e*e*(1-6*q*q);
        value.yz+=h.w*q*e*(36*q*q-16)*delta/(1.65*max(.001,r));
    }
    if(abs(value.x)>_RiverMotion.z) return float3(sign(value.x)*_RiverMotion.z,0,0);
    return value;
}

// Height offset, dY/dX and dY/dZ. Free drops retain their launch height.
float3 RiverWave(float2 xz, float age)
{
    if (_RiverMotion.x <= 0) return 0;
    float t = _RiverMotion.y - age;
    float3 pulse = age > 0 ? float3(0,0,0) : RiverPulses(xz);
    return pulse + _RiverMotion.x * (SwellTerm(xz,t,_RiverA) + SwellTerm(xz,t,_RiverB) + SwellTerm(xz,t,_RiverC));
}
float2 StampUV(float2 xz) { return (xz - _RiverStamp.xy) * _RiverStamp.zw; }
