#define _POSIX_C_SOURCE 200809L
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include "notice-delta.h"
static unsigned char *load(const char *path,size_t *n) {
    FILE *f=fopen(path,"rb");assert(f&&!fseek(f,0,SEEK_END));long len=ftell(f);assert(len>0);rewind(f);
    unsigned char *p=malloc((size_t)len);assert(p&&fread(p,1,(size_t)len,f)==(size_t)len);assert(!fclose(f));*n=(size_t)len;return p;
}
static double seconds(void) {struct timespec t;assert(!clock_gettime(CLOCK_PROCESS_CPUTIME_ID,&t));return t.tv_sec+t.tv_nsec/1e9;}
int main(int argc,char **argv) {
    assert(argc==3);size_t n,pn;uint8_t *raw=load(argv[1],&n),*encoded=load(argv[2],&pn);assert(n%2==0);
    int16_t pcm[640],original[640];size_t samples=n/2;unsigned blocks=0;double maximum=0,total=0;
    for(unsigned repeat=0;repeat<200;repeat++) {
        const uint8_t *cursor=encoded;
        for(size_t offset=0;offset<samples;offset+=320) {
            unsigned count=samples-offset<320?(unsigned)(samples-offset):320;
            for(unsigned i=0;i<320;i++){
                int16_t s=i<count?(int16_t)((unsigned)raw[(offset+i)*2]|(unsigned)raw[(offset+i)*2+1]<<8):0;
                original[2*i]=original[2*i+1]=s;
            }
            double start=seconds();assert(notice_decode_block(&cursor,encoded+pn,count,pcm));double delta=seconds()-start;
            if(delta>maximum)maximum=delta;
            total+=delta;blocks++;assert(!memcmp(original,pcm,sizeof(pcm)));
        }
        assert(cursor==encoded+pn);
    }
    /* All truncated streams fail at or before their original final block. */
    for(size_t cut=0;cut<pn;cut++){
        const uint8_t *cursor=encoded;bool ok=true;
        for(size_t offset=0;offset<samples&&ok;offset+=320){unsigned count=samples-offset<320?(unsigned)(samples-offset):320;ok=notice_decode_block(&cursor,encoded+cut,count,pcm);}
        assert(!ok);
    }
    printf("NOTICE_DELTA_OK samples=%zu packed=%zu blocks=%u hostMeanUs=%.3f hostMaxUs=%.3f allTruncationsRejected=%zu\n",samples,pn,blocks,1e6*total/blocks,1e6*maximum,pn);
    free(raw);free(encoded);return 0;
}
