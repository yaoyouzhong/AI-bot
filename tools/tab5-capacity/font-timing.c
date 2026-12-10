/* Paired host timing evidence; never substitutes for P4 startup acceptance. */
#define _POSIX_C_SOURCE 200809L
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <time.h>
#define STB_TRUETYPE_IMPLEMENTATION
#define STBTT_STATIC
#include "stb_truetype_htcw.h"
static double seconds(void) {
    struct timespec t;assert(!clock_gettime(CLOCK_PROCESS_CPUTIME_ID,&t));return (double)t.tv_sec+(double)t.tv_nsec/1e9;
}
static unsigned char *read_file(const char *path) {
    FILE *f=fopen(path,"rb");assert(f);assert(!fseek(f,0,SEEK_END));long n=ftell(f);assert(n>0);rewind(f);
    unsigned char *p=malloc((size_t)n);assert(p&&fread(p,1,(size_t)n,f)==(size_t)n);assert(!fclose(f));return p;
}
int main(int argc,char **argv) {
    assert(argc==3);unsigned char *data[2]={read_file(argv[1]),read_file(argv[2])};
    for(int round=0;round<8;round++)for(int order=0;order<2;order++) {
        int k=(round+order)%2;stbtt_fontinfo f={0};double start=seconds();
        for(int i=0;i<2000;i++)assert(stbtt_InitFont(&f,data[k],0));
        double init=seconds()-start;start=seconds();long count=0;
        for(int g=0;g<f.numGlyphs;g++){stbtt_vertex *v=NULL;count+=stbtt_GetGlyphShape(&f,g,&v);stbtt_FreeShape(&f,v);}
        printf("%d,%d,%.9f,%.9f,%ld\n",round,k,init,seconds()-start,count);
    }
    free(data[0]);free(data[1]);return 0;
}
