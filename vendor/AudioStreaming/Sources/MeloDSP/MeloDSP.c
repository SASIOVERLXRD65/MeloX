#include "MeloDSP.h"
#include <stdatomic.h>
#include <stdlib.h>
#include <math.h>

typedef struct { double b0,b1,b2,a2; } Filter; // a1 == b1
typedef struct {
    Filter eq[10];
    double gain, comp, bass, width, room, drive, deess, match, wet;
} Target;
typedef struct {
    double z[10][2]; float low, mid, delay[8192];
} Channel;
struct MXGraph {
    double inputPower, outputPower, correction, averaging;
    double rate;
    float capture[2*8*32000], sum[2];
    int stride, partial, capacity;
    atomic_int count;
    int channels, read, write, cursor;
    atomic_int middle;
    Target slots[3], now;
    Channel channel[2];
    float smooth, attack, release, lowPole, highPole, envelope;
};

static float bound(float x,float lo,float hi) {
    return isfinite(x) ? fminf(hi,fmaxf(lo,x)) : 0;
}
static float pole(double rate,double hz) { return 1-exp(-6.283185307*hz/rate); }
MXGraph *mx_new(double rate,int channels) {
    if (!(rate>=8000 && rate<=192000) || channels<1 || channels>2) return NULL;
    MXGraph *g=calloc(1,sizeof *g);
    if (!g) return NULL;
    g->rate=rate;
    g->correction=1;
    g->averaging=1-exp(-1/(rate*0.6));
    atomic_init(&g->count,0);
    g->stride=(int)ceil(rate/32000);
    g->capacity=(int)(8*rate/g->stride);
    g->channels=channels;
    g->write=2;
    atomic_init(&g->middle,1);
    g->smooth=1-exp(-1/(rate*.032));
    g->attack=1-exp(-1/(rate*.003));
    g->release=1-exp(-1/(rate*.18));
    g->lowPole=pole(rate,110);
    g->highPole=pole(rate,5200);
    g->now.gain=1;
    for(int i=0;i<10;i++) g->now.eq[i].b0=1;
    g->slots[0]=g->now;
    return g;
}
void mx_free(MXGraph *g) { free(g); }

void mx_set(MXGraph *g,const float *eq,float trim,float compression,float bass,
            float width,float room,float drive,float deess,float match,float wet) {
    if (!g) return;
    Target *t=&g->slots[g->write];
    for(int i=0;i<10;i++) {
        double f=31.25*(1<<i);
        if(f>=.47*g->rate) { t->eq[i]=(Filter){1,0,0,0}; continue; }
        double w=6.283185307*f/g->rate, a=pow(10,bound(eq[i],-12,12)/40);
        double alpha=sin(w)/2.8, norm=1/(1+alpha/a);
        t->eq[i]=(Filter){(1+alpha*a)*norm,-2*cos(w)*norm,(1-alpha*a)*norm,(1-alpha/a)*norm};
    }
    t->gain=powf(10,bound(trim,-12,12)/20);
    t->comp=bound(compression,0,.84);
    t->bass=bound(bass,0,.7);
    t->width=bound(width,-.3,.5);
    t->room=bound(room,0,.24);
    t->drive=bound(drive,0,1);
    t->deess=bound(deess,0,.8);
    t->match=bound(match,0,1);
    t->wet=bound(wet,0,1);
    // Dirty bit travels with ownership, so a rapid writer cannot overwrite the reader.
    g->write=atomic_exchange(&g->middle,g->write|4)&3;
}
static double glide(double a,double b,double k) {
    return fabs(a-b)<1e-12 ? b : a+k*(b-a);
}
static float protect(float x) {
    float over=fabsf(x)-.94f;
    return over<=0 ? x : copysignf(.94f+.059f*over/(.059f+over),x);
}
void mx_render(MXGraph *g,float *pcm,int frames) {
    if (!g || !pcm) return;
    if(atomic_load(&g->middle)&4) g->read=atomic_exchange(&g->middle,g->read)&3;
    Target *t=&g->slots[g->read], *p=&g->now;
    int n=g->channels;
    if(!t->wet && p->wet<1e-6f) { p->wet=0; return; }
    for(int j=0;j<frames;j++,pcm+=n) {
        double x[2]={0}; float peak=0;
#define STEP(v) p->v=glide(p->v,t->v,g->smooth)
        STEP(gain); STEP(comp); STEP(bass); STEP(width); STEP(room);
        STEP(drive); STEP(deess); STEP(match); STEP(wet);
        for(int c=0;c<n;c++) x[c]=bound(pcm[c],-8,8)*p->gain;
        for(int i=0;i<10;i++) {
            STEP(eq[i].b0); STEP(eq[i].b1); STEP(eq[i].b2); STEP(eq[i].a2);
            Filter b=p->eq[i];
            for(int c=0;c<n;c++) {
                double *z=g->channel[c].z[i];
                double y=b.b0*x[c]+z[0];
                z[0]=b.b1*(x[c]-y)+z[1];
                z[1]=b.b2*x[c]-b.a2*y;
                x[c]=y;
            }
        }
#undef STEP
        for(int c=0;c<n;c++) {
            Channel *s=&g->channel[c];
            s->low+=g->lowPole*(x[c]-s->low);
            s->mid+=g->highPole*(x[c]-s->mid);
            float high=x[c]-s->mid;
            x[c]+=p->bass*s->low/(1+4*fabsf(s->low))-p->deess*high*bound(6*fabsf(high)-.25f,0,1);
            peak=fmaxf(peak,fabs(x[c]));
        }
        g->envelope+=((peak>g->envelope)?g->attack:g->release)*(peak-g->envelope);
        float gain=1-p->comp*bound(1-.18f/fmaxf(.18f,g->envelope),0,1);
        // Slow, stereo-linked RMS matching. Never chase silence or undo night compression.
        double in=0, out=0;
        float side=n==2 ? .5f*(x[0]-x[1])*p->width : 0;
        for(int c=0;c<n;c++) {
            Channel *s=&g->channel[c];
            float y=(x[c]+(c?-side:side))*gain;
            y=y*(1+.22f*p->drive)/(1+p->drive*y*y);
            int tap=(g->cursor-(int)(g->rate*(c?.037:.029)))&8191;
            float echo=s->delay[tap];
            s->delay[g->cursor]=y+.39f*echo;
            y+=p->room*(echo+.47f*s->delay[(tap-431)&8191]);
            float dry=bound(pcm[c],-8,8);
            y=bound(y,-64,64);
            in+=dry*dry;
            out+=y*y;
            y*=1+p->match*(g->correction-1);
            pcm[c]=dry+p->wet*(protect(y)-dry);
        }
        g->inputPower+=g->averaging*(in-g->inputPower);
        g->outputPower+=g->averaging*(out-g->outputPower);
        if(!(g->cursor&63) && g->inputPower>1e-6 && g->outputPower>1e-6) {
            double ratio=sqrt(g->inputPower/g->outputPower);
            g->correction+=64*g->averaging*(bound(ratio,.8f,1.16f)-g->correction);
        }
        g->cursor=(g->cursor+1)&8191;
    }
}

// Single producer publishes immutable prefixes. Never reuse storage during a deck's life.
void mx_capture(MXGraph *g,const float *pcm,int frames) {
    if(!g || !pcm) return;
    int i=atomic_load(&g->count);
    if(i>=g->capacity) return;
    for(int j=0;j<frames && i<g->capacity;j++,pcm+=g->channels) {
        g->sum[0]+=bound(pcm[0],-4,4);
        g->sum[1]+=bound(pcm[g->channels-1],-4,4);
        if(++g->partial==g->stride) {
            for(int c=0;c<2;c++) {
                g->capture[2*i+c]=g->sum[c]/g->stride;
                g->sum[c]=0;
            }
            i++;
            g->partial=0;
        }
    }
    atomic_store(&g->count,i);
}
const float *mx_samples(MXGraph *g,int *count,double *rate) {
    if(!g || atomic_load(&g->count)<g->capacity) return NULL;
    *count=2*g->capacity;
    *rate=g->rate/g->stride;
    return g->capture;
}
