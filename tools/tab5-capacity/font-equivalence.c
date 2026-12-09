/* Compare fonts through the pinned production TinyTTF parser/rasterizer. */
#include <assert.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
static size_t active_bytes, peak_bytes, allocation_calls;
static size_t allocation_sizes[16384], baseline_sizes[16384];
typedef union { max_align_t alignment; size_t size; } allocation_header;
static void *tracked_malloc(size_t size) {
    allocation_header *h=malloc(sizeof(*h)+size);assert(h);h->size=size;
    active_bytes+=size;if(active_bytes>peak_bytes)peak_bytes=active_bytes;
    assert(allocation_calls<sizeof(allocation_sizes)/sizeof(allocation_sizes[0]));
    allocation_sizes[allocation_calls++]=size;return h+1;
}
static void tracked_free(void *ptr) {
    if(!ptr)return;
    allocation_header *h=(allocation_header *)ptr-1;assert(active_bytes>=h->size);active_bytes-=h->size;free(h);
}
static void reset_allocations(void) { assert(!active_bytes);peak_bytes=allocation_calls=0; }
#define STBTT_malloc(x,u) ((void)(u),tracked_malloc(x))
#define STBTT_free(x,u) ((void)(u),tracked_free(x))
#define STB_TRUETYPE_IMPLEMENTATION
#define STBTT_STATIC
#define STBTT_HEAP_FACTOR_SIZE_32 50
#define STBTT_HEAP_FACTOR_SIZE_128 20
#define STBTT_HEAP_FACTOR_SIZE_DEFAULT 10
#include "stb_truetype_htcw.h"
static unsigned char *read_file(const char *path) {
    FILE *f=fopen(path,"rb");assert(f);assert(!fseek(f,0,SEEK_END));long n=ftell(f);assert(n>0);
    rewind(f);unsigned char *p=malloc((size_t)n);assert(p);assert(fread(p,1,(size_t)n,f)==(size_t)n);assert(!fclose(f));return p;
}
static void same_vertices(stbtt_vertex *a,stbtt_vertex *b,int n) {
    for(int i=0;i<n;i++)assert(a[i].type==b[i].type&&a[i].x==b[i].x&&a[i].y==b[i].y&&
        a[i].cx==b[i].cx&&a[i].cy==b[i].cy&&a[i].cx1==b[i].cx1&&a[i].cy1==b[i].cy1);
}
int main(int argc,char **argv) {
    assert(argc==3);unsigned char *a=read_file(argv[1]),*b=read_file(argv[2]);stbtt_fontinfo fa={0},fb={0};
    assert(stbtt_InitFont(&fa,a,0)&&stbtt_InitFont(&fb,b,0));assert(fa.numGlyphs==fb.numGlyphs);
    for(int cp=0;cp<=0x10ffff;cp++)assert(stbtt_FindGlyphIndex(&fa,cp)==stbtt_FindGlyphIndex(&fb,cp));
    int aa,ad,al,ba,bd,bl;stbtt_GetFontVMetrics(&fa,&aa,&ad,&al);stbtt_GetFontVMetrics(&fb,&ba,&bd,&bl);assert(aa==ba&&ad==bd&&al==bl);
    unsigned long long vertices=0,pixels=0;const int sizes[]={14,18,20,24,26,30,32,36,40,48,64,72,96,144,192};
    for(int g=0;g<fa.numGlyphs;g++) {
        stbtt_vertex *va=NULL,*vb=NULL;reset_allocations();int na=stbtt_GetGlyphShape(&fa,g,&va);
        size_t shape_peak=peak_bytes,shape_calls=allocation_calls;
        memcpy(baseline_sizes,allocation_sizes,shape_calls*sizeof(size_t));
        /* Shape results remain alive for the field comparison below. */
        size_t saved_active=active_bytes;active_bytes=0;peak_bytes=allocation_calls=0;
        int nb=stbtt_GetGlyphShape(&fb,g,&vb);
        assert(na==nb&&shape_peak==peak_bytes&&shape_calls==allocation_calls);
        assert(!memcmp(baseline_sizes,allocation_sizes,shape_calls*sizeof(size_t)));
        same_vertices(va,vb,na);vertices+=(unsigned)na;active_bytes+=saved_active;
        stbtt_FreeShape(&fa,va);stbtt_FreeShape(&fb,vb);assert(!active_bytes);
        int aw,ab,bw,bb;stbtt_GetGlyphHMetrics(&fa,g,&aw,&ab);stbtt_GetGlyphHMetrics(&fb,g,&bw,&bb);assert(aw==bw&&ab==bb);
        for(unsigned s=0;s<sizeof(sizes)/sizeof(sizes[0]);s++) {
            float scale=stbtt_ScaleForMappingEmToPixels(&fa,(float)sizes[s]);assert(scale==stbtt_ScaleForMappingEmToPixels(&fb,(float)sizes[s]));
            int ax0,ay0,ax1,ay1,bx0,by0,bx1,by1;
            stbtt_GetGlyphBitmapBox(&fa,g,scale,scale,&ax0,&ay0,&ax1,&ay1);stbtt_GetGlyphBitmapBox(&fb,g,scale,scale,&bx0,&by0,&bx1,&by1);
            assert(ax0==bx0&&ay0==by0&&ax1==bx1&&ay1==by1);int w=ax1-ax0,h=ay1-ay0;assert(w>=0&&h>=0);
            if(!w||!h)continue;
            size_t n=(size_t)w*(size_t)h;unsigned char *pa=calloc(n,1),*pb=calloc(n,1);assert(pa&&pb);
            reset_allocations();stbtt_MakeGlyphBitmap(&fa,pa,w,h,w,scale,scale,g);
            size_t raster_peak=peak_bytes,raster_calls=allocation_calls;
            memcpy(baseline_sizes,allocation_sizes,raster_calls*sizeof(size_t));reset_allocations();
            stbtt_MakeGlyphBitmap(&fb,pb,w,h,w,scale,scale,g);
            assert(!active_bytes&&raster_peak==peak_bytes&&raster_calls==allocation_calls);
            assert(!memcmp(baseline_sizes,allocation_sizes,raster_calls*sizeof(size_t)));
            assert(!memcmp(pa,pb,n));pixels+=n;free(pa);free(pb);
        }
    }
    printf("FONT_EQUIVALENCE_OK glyphs=%d unicodeQueries=1114112 sizes=15 allocationSizesCountsPeaksEqual=1 vertices=%llu rasterBytes=%llu\n",fa.numGlyphs,vertices,pixels);
    free(a);free(b);return 0;
}
