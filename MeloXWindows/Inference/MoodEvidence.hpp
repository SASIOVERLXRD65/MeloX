#pragma once
#include <algorithm>
#include <array>
#include <cmath>
#include <numeric>
#include <optional>

namespace melox {
using Scores = std::array<double,7>;
struct Emotion {
    int label; // 0..5 in AudioSet order 271..276
    double confidence, valence, arousal;
};
inline std::optional<Emotion> resolve(const std::array<Scores,3>& rows) {
    constexpr double axes[][2]={{.8,.35},{-.7,-.45},{.55,-.65},{.5,.9},{-.65,.85},{-.85,.5}};
    std::array<double,6> means{};
    int count=0;
    for (auto& row:rows) {
        for (double v:row) if (!(v>=0 && v<=1)) return {};
        if (row[0]<.6) continue;
        count++;
        for (int i=0;i<6;i++) means[i]+=row[i+1];
    }
    if (count<2) return {};
    for (double& v:means) v/=count;
    int best=int(std::max_element(means.begin(),means.end())-means.begin());
    double peak=means[best], second=0;
    if (peak<.015) return {};
    for (int i=0;i<6;i++) if (i!=best) second=std::max(second,means[i]);
    double separation=(peak-second)/peak;
    int votes=0;
    for (auto& row:rows)
        if (row[0]>=.6 && row[best+1]>=.01 && row[best+1]==*std::max_element(row.begin()+1,row.end())) votes++;
    if (votes<2 || separation<.2) return {};
    double confidence=.45*(votes/3.)+.3*separation+.25*std::min(1.,peak/.05);
    if (confidence<.6) return {};
    Emotion result{best,confidence,0,0};
    double total=std::accumulate(means.begin(),means.end(),0.);
    for (int i=0;i<6;i++) {
        result.valence+=means[i]/total*axes[i][0];
        result.arousal+=means[i]/total*axes[i][1];
    }
    return result;
}
}
