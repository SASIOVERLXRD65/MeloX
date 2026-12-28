#pragma once
// Background analysis only. Mirrors AudioStreaming/Effects/MoodFrontend.swift.
#include <algorithm>
#include <array>
#include <cmath>
#include <complex>
#include <numbers>
#include <span>
#include <stop_token>
#include <vector>

namespace melox {
using Patch = std::array<float,96*64>;
using Spectrum = std::array<std::complex<double>,512>;
constexpr double pi = std::numbers::pi;

inline void fft(Spectrum& x) {
    for (int i=1,j=0;i<512;i++) {
        int bit=256;
        while (j&bit) { j^=bit; bit>>=1; }
        j^=bit;
        if (i<j) std::swap(x[i],x[j]);
    }
    for (int half=1;half<512;half*=2) {
        auto step=std::polar(1.,-pi/half);
        for (int i=0;i<512;i+=half*2) {
            std::complex<double> w=1;
            for (int k=i;k<i+half;k++,w*=step) {
                auto t=x[k+half]*w;
                x[k+half]=x[k]-t;
                x[k]+=t;
            }
        }
    }
}

inline std::vector<Patch> patches(std::span<const float> pcm,double rate,std::stop_token stop={}) {
    if (!(rate>=8000 && rate<=32000) || pcm.size()%2 || pcm.size()>512000) return {};
    constexpr int length=15600, hop=7680;
    int frames=int(pcm.size()/2), converted=int(frames*16000./rate);
    if (converted<length+2*hop) return {};
    int last=(converted-length)/hop;
    std::vector<double> mono(frames);
    for (int i=0;i<frames;i++) {
        if (stop.stop_requested()) return {};
        double value=(double(pcm[2*i])+pcm[2*i+1])*.5;
        if (!std::isfinite(value)) return {};
        mono[i]=std::clamp(value,-1.,1.);
    }
    double stride=rate/16000., cutoff=.97/std::max(1.,stride);
    std::vector<std::array<double,192>> table(rate==16000?0:257);
    for (int p=0;p<int(table.size());p++) {
        if (stop.stop_requested()) return {};
        double sum=0;
        for (int i=0;i<192;i++) {
            double x=pi*(i-95-p/256.), w=x/96;
            sum+=table[p][i]=(.42+.5*cos(w)+.08*cos(2*w))*(x==0?cutoff:sin(x*cutoff)/x);
        }
        for (auto& tap:table[p]) tap/=sum;
    }
    std::vector<Patch> output;
    std::vector<double> samples(length);
    for (int index:{0,last/2,last}) {
        double mean=0, energy=0;
        for (int i=0;i<length;i++) {
            if (stop.stop_requested()) return {};
            double position=(index*hop+i)*stride;
            int base=int(position), origin=base-95;
            double phase=(position-base)*256;
            int p=int(phase);
            double v=0;
            if (table.empty()) v=mono[base];
            else for (int j=std::max(0,-origin);j<std::min(192,frames-origin);j++) {
                double a=table[p][j];
                v+=mono[origin+j]*(a+(phase-p)*(table[p+1][j]-a));
            }
            mean+=samples[i]=std::clamp(v,-1.,1.);
        }
        mean/=length;
        for (double v:samples) energy+=(v-mean)*(v-mean);
        if (energy<=length*1e-10) return {};
        auto& patch=output.emplace_back();
        for (int f=0;f<96;f++) {
            if (stop.stop_requested()) return {};
            Spectrum x{};
            for (int i=0;i<400;i++) x[i]=samples[f*160+i]*(.5-.5*cos(2*pi*i/400));
            fft(x);
            double low=log1p(125./700), step=(log1p(7500./700)-low)/65;
            std::array<double,64> mel;
            mel.fill(.001);
            for (int bin=1;bin<=256;bin++) {
                double pos=(log1p(bin*16000./512/700)-low)/step-1;
                int lower=int(floor(pos));
                for (int k=lower;k<=lower+1;k++)
                    if (k>=0 && k<64) mel[k]+=std::abs(x[bin])*(1-std::abs(pos-k));
            }
            for (int k=0;k<64;k++) patch[64*f+k]=float(log(mel[k]));
        }
    }
    return output;
}
}
