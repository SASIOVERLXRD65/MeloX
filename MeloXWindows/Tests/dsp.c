#include "MeloDSP.h"
#include <assert.h>
#include <math.h>
#include <string.h>
#include <stdio.h>

int main(void) {
    assert(!mx_new(7999,1) && !mx_new(192001,2) && !mx_new(48000,3));
    const int rates[]={8000,44100,48000,96000,192000};
    for(int i=0;i<5;i++) for(int n=1;n<=2;n++) {
        MXGraph *g=mx_new(rates[i],n);
        assert(g);
        float dry[1024]={0}, pcm[1024], eq[10]={0};
        for(int k=0;k<512*n;k++) dry[k]=.96f*sin(6.283185307*440*(k/n)/rates[i]);
        memcpy(pcm,dry,sizeof pcm);
        mx_render(g,pcm,512);
        assert(!memcmp(dry,pcm,sizeof pcm));
        mx_set(g,eq,6,.5,.5,1,.2,.3,.2,.2,1);
        for(int j=0;j<rates[i]/512+1;j++) {
            memcpy(pcm,dry,sizeof pcm);
            mx_render(g,pcm,512);
            for(int k=0;k<512*n;k++) assert(isfinite(pcm[k]) && fabs(pcm[k])<=1);
        }
        assert(memcmp(dry,pcm,sizeof pcm));
        mx_free(g);
    }
    puts("DSP: 10 format combinations passed");
}
