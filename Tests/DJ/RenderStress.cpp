#include <algorithm>
#include "MeloDJ.h"
#include <cstdio>
#include <cstdlib>
#include <cmath>
#include <chrono>
#include <new>
#include <cassert>
int alloc=0;
#ifndef SAN
void* operator new(size_t n) { ++alloc; auto p=std::malloc(n); if(!p)throw std::bad_alloc();return p;}
void operator delete(void*p) noexcept {std::free(p);}
#endif
int main(){
  DJAudio *m=dj_create();
  int16_t data[2048];
  float l[512],r[512];
  for(int i=0;i<2048;i++)data[i]=30000*std::sin(.25*i);
  for(int side=0;side<2;side++) {
    DJPCM *x=dj_pcm();
    for(int i=0;i<100;i++)assert(dj_append(x,data,1024));
    dj_mount(m,side,x,0);dj_play(m,side,1);dj_loop(m,side,0,1.8);dj_speed(m,side,side?1.079:.923);
  }
  dj_cross(m,.5);
  int initial=alloc;
  auto t=std::chrono::steady_clock::now(); double worst=0;
  for(int i=0;i<2000;i++){
    if(i%53==0)dj_speed(m,i%2,.925+std::fmod(i*.037,.154));
    if (i%103==0) dj_loop(m,i%2,.05,.9);
    auto t0=std::chrono::steady_clock::now();
    dj_render(m,l,r,512);
    worst=std::max(worst,std::chrono::duration<double>(std::chrono::steady_clock::now()-t0).count());
    for(int j=0;j<512;j++)assert(fabs(l[j])<=.971 && fabs(r[j])<=.971);
    dj_read(m);
  }
  assert(alloc==initial);
  printf("2000 buffers 512 frames x 2 stretched decks: %.4fs wall, worst %.3fms, observed operator new calls %d\n",std::chrono::duration<double>(std::chrono::steady_clock::now()-t).count(),worst*1000,alloc-initial);
  for(int i=0;i<550;i++){auto x=dj_pcm();dj_append(x,data,1024);if (!dj_mount(m,0,x,.02)) dj_dispose(x);if(i%300==0)dj_render(m,l,r,23);}
  dj_destroy(m);
}
