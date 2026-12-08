#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <zlib.h>
#include "ui_locale.c"
#undef english
#undef pointers
#undef selected_english
static ui_locale_state storage;
ui_locale_state *ui_locale_state_get(void){return &storage;}
static unsigned allocations,fail_at,decodes;
void *heap_caps_malloc(size_t n,unsigned caps){assert(caps==(MALLOC_CAP_SPIRAM|MALLOC_CAP_8BIT));return ++allocations==fail_at?NULL:malloc(n);}
tinfl_status tinfl_decompress(tinfl_decompressor *state,const mz_uint8 *input,size_t *length,mz_uint8 *start,mz_uint8 *out,size_t *capacity,const mz_uint32 flags){
    assert(state&&start==out&&flags==(TINFL_FLAG_PARSE_ZLIB_HEADER|TINFL_FLAG_USING_NON_WRAPPING_OUTPUT_BUF));decodes++;
    uLong produced=(uLong)*capacity,consumed=(uLong)*length;
    int result=uncompress2(out,&produced,input,&consumed);*length=consumed;*capacity=produced;
    return result==Z_OK?TINFL_STATUS_DONE:TINFL_STATUS_FAILED;
}
int main(void) {
    for(unsigned failure=1;failure<=3;failure++) {
        memset(&storage,0,sizeof(storage));allocations=0;fail_at=failure;
        assert(!ui_locale_init()&&!ui_locale_available()&&!ui_locale_english());
        assert(!ui_locale_select(1)&&!strcmp(ui_locale_text(9),"设置"));
        assert(!storage.english&&!storage.pointers);
    }
    fail_at=0;allocations=0;decodes=0;assert(ui_locale_init());unsigned warm_allocations=allocations,warm_decodes=decodes;
    for(int cycle=0;cycle<100;cycle++) {
        assert(ui_locale_init());assert(ui_locale_select(cycle%2));
        for(unsigned id=0;id<UI_LOCALE_COUNT;id++) {
            assert(ui_locale_id(ui_locale_language_text(id,0))==id);
            assert(ui_locale_id(ui_locale_language_text(id,1))==id);
            assert(!strcmp(ui_locale_original(ui_locale_text(id)),ui_locale_language_text(id,0)));
        }
    }
    assert(allocations==warm_allocations&&decodes==warm_decodes);
    char raw[]="设置";assert(ui_locale_id(raw)==UI_LOCALE_NONE&&ui_locale_owned(raw)==raw);
    assert(!ui_locale_select(-1)&&!ui_locale_select(2));
    char *out=malloc(UI_LOCALE_RAW_BYTES);uint8_t *packed=malloc(sizeof(ui_locale_packed)+1);assert(out&&packed);
    memcpy(packed,ui_locale_packed,sizeof(ui_locale_packed));
    assert(!decode(packed,sizeof(ui_locale_packed)-1,out));
    packed[sizeof(ui_locale_packed)]=0;assert(!decode(packed,sizeof(ui_locale_packed)+1,out));
    unsigned failures=0;
    for(unsigned i=0;i<1000;i++) {
        size_t offset=(i*113u)%sizeof(ui_locale_packed);packed[offset]^=(uint8_t)(1u<<(i%8));
        bool ok=decode(packed,sizeof(ui_locale_packed),out);
        if(ok)assert(!memcmp(out,storage.english,UI_LOCALE_RAW_BYTES));else failures++;
        packed[offset]^=(uint8_t)(1u<<(i%8));
    }
    printf("TAB5_LOCALE_CATALOG_OK entries=%u failures=%u cold_allocations=%u cold_decodes=%u warm_decodes=0 original_pointer_boundary=1 unknown_language_rejected=1\n",UI_LOCALE_COUNT,failures,warm_allocations,warm_decodes);
    free(out);free(packed);free(storage.english);free(storage.pointers);return 0;
}
