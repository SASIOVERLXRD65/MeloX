// Isolated feasibility test, mono float PCM, fixed length, worker thread only.
#include <cmath>
#include <vector>
#include <algorithm>
#include "signalsmith-stretch.h"
#ifdef _WIN32
#define EXPORT __declspec(dllexport)
#else
#define EXPORT
#endif
extern "C" EXPORT int stretch_probe(const float *src,int n,float *dst,int m,int rate,int *latency) noexcept {
    if(!src || !dst || !latency || rate<8000 || rate>96000 || n<rate || n>rate*8 ||
       m<n*.9 || m>n*1.1) return -1;
    try {
        signalsmith::stretch::SignalsmithStretch<float> s(123);
        s.presetDefault(1,rate);
        const int pre=s.inputLatency(),post=s.outputLatency();
        if(pre>=n || post>=m) return -2;
        latency[0]=pre;latency[1]=post;
        const float *first[]={src};
        const double speed=double(n)/m;
        s.seek(first,pre,speed);
        std::vector<float> input(n),out(m+post);
        std::copy(src+pre,src+n,input.begin());
        float *in[]={input.data()},*result[]={out.data()},*tail[]={out.data()+m};
        s.process(in,n,result,m);
        s.flush(tail,post);
        std::copy(out.begin()+post,out.end(),dst);
        return 0;
    }catch(...){return -3;}
}
