#include "../Inference/MoodEvidence.hpp"
#include <fstream>
#include "../Inference/MoodFrontend.hpp"
#include <cassert>
#include <iostream>
int main(int argc, char** argv) {
    using namespace melox;
    Scores weak{.95,.002};
    for(auto row:{weak,Scores{.9,.1,.099},Scores{.1,.5,.1},Scores{NAN}})
        assert(!resolve({row,row,row}));
    for(int i=0;i<6;i++) {
        Scores row{.96};
        row[i+1]=.09;
        auto evidence=resolve({row,row,weak});
        assert(evidence && evidence->label==i);
    }
    for(int rate:{16000,8000,11025,22050,24000,32000}) {
        std::vector<float> pcm(rate*16);
        assert(patches(pcm,rate).empty());
        for(int i=0;i<rate*8;i++) {
            double t=double(i)/rate;
            pcm[2*i]=float((.25+.05*t)*sin(2*pi*440*t));
            pcm[2*i+1]=float(.5*cos(2*pi*1234*t));
        }
        auto result=patches(pcm,rate);
        assert(result.size()==3);
        if(rate==16000 && argc==2) {
            std::ofstream out(argv[1],std::ios::binary);
            for(auto& patch:result) out.write(reinterpret_cast<const char*>(patch.data()),6144*sizeof(float));
            assert(out.good());
        }
        const double a[]={2.26183323,2.77480015,3.11217921};
        const double b[]={.58172399,1.02787221,1.33535457};
        for(int i=0;i<3;i++) {
            double tol=rate==16000?.0001:.01;
            assert(std::abs(result[i][9]-a[i])<tol);
            assert(std::abs(result[i][6090]-b[i])<tol);
        }
        std::stop_source stop;
        stop.request_stop();
        assert(patches(pcm,rate,stop.get_token()).empty());
    }
    std::cout<<"MoodChecks: 6 input rates passed\n";
}
