/* Exercise production companion decoder and animation selection for all frames. */
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "codex_companion.h"
#include "claude_companion.h"

static void put(FILE *out, unsigned value) {
    for (unsigned shift=0;shift<32;shift+=8) assert(fputc((int)((value>>shift)&255),out)!=EOF);
}
static void emit(FILE *out, const uint8_t *pixels, size_t count) {
    assert(fwrite(pixels,1,count,out)==count);
}
int main(int argc,char **argv) {
    assert(argc==2);
    FILE *out=fopen(argv[1],"wb");assert(out);
    uint8_t *pixels=malloc(CODEX_COMPANION_FRAME_BYTES);assert(pixels);
    assert(codex_companion_asset_available()&&claude_companion_asset_available());
    size_t bytes=0;
    for(unsigned i=0;i<27;i++) {
        memset(pixels,0x5a,CODEX_COMPANION_FRAME_BYTES);
        assert(codex_companion_decode(i,pixels,CODEX_COMPANION_FRAME_BYTES));
        emit(out,pixels,CODEX_COMPANION_FRAME_BYTES);bytes+=CODEX_COMPANION_FRAME_BYTES;
        assert(!codex_companion_decode(i,pixels,CODEX_COMPANION_FRAME_BYTES-1));
    }
    assert(!codex_companion_decode(27,pixels,CODEX_COMPANION_FRAME_BYTES));
    unsigned frames=claude_companion_frame_count();assert(frames==384);
    for(unsigned i=0;i<frames;i++) {
        unsigned w=0,h=0;memset(pixels,0x5a,CODEX_COMPANION_FRAME_BYTES);
        assert(claude_companion_decode(i,pixels,CODEX_COMPANION_FRAME_BYTES,&w,&h));
        size_t count=(size_t)w*h*3;assert(count>0&&count<=CLAUDE_COMPANION_FRAME_BYTES);
        put(out,w);put(out,h);emit(out,pixels,count);bytes+=count;
        assert(!claude_companion_decode(i,pixels,count-1,NULL,NULL));
    }
    assert(!claude_companion_decode(frames,pixels,CODEX_COMPANION_FRAME_BYTES,NULL,NULL));
    unsigned queries=0;
    for(unsigned state=CODEX_COMPANION_IDLE;state<=CODEX_COMPANION_UNKNOWN;state++) {
        codex_companion_animation a={.value={.state=(codex_companion_state)state},.started_at=0,.initialized=true};
        for(int64_t elapsed=-1;elapsed<=60000;elapsed+=7) {
            put(out,codex_companion_frame(&a,elapsed));put(out,codex_companion_saver_frame(&a,elapsed));
            for(int repeat=0;repeat<2;repeat++) {
                claude_companion_frame_info f=claude_companion_frame((codex_companion_state)state,elapsed,repeat);
                const unsigned fields[]={f.frame,f.width,f.height,f.anchor_x2,f.scale_q8,f.anchor_y2,f.saver_scale,f.saver_scale_q8,f.saver_lift};
                for(unsigned i=0;i<sizeof(fields)/sizeof(fields[0]);i++)put(out,fields[i]);
            }
            queries++;
        }
    }
    assert(!fclose(out));free(pixels);
    printf("COMPANION_EQUIVALENCE_OK codexFrames=27 claudeFrames=%u decodedPixelBytes=%zu animationSamples=%u\n",frames,bytes,queries);
}
