#pragma once
#include <stdint.h>
typedef struct MXGraph MXGraph;
MXGraph *mx_new(double rate, int channels);
void mx_free(MXGraph *g);
// One control writer, one render reader. EQ and trim in dB.
void mx_set(MXGraph *g, const float *eq, float trim, float compression,
            float bass, float width, float room, float drive, float deess, float match, float wet);
void mx_render(MXGraph *g, float *pcm, int frames);
void mx_capture(MXGraph *g, const float *pcm, int frames);
const float *mx_samples(MXGraph *g, int *count, double *rate);
