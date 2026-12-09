#if defined(__GNUC__) && !defined(__clang__)
#pragma GCC optimize ("Os")
#endif
#include "ui_locale.h"
#include "esp_heap_caps.h"
#include "miniz.h"
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include "ui_locale_data.inc"

// Original Chinese stays in flash. Failure never publishes partial English.
typedef ui_locale_pointer locale_pointer;
#define english (ui_locale_state_get()->english)
#define pointers (ui_locale_state_get()->pointers)
#define selected_english (ui_locale_state_get()->selected_english)
// Iterative heapsort: bounded startup work and no recursive libc sort stack.
static void pointer_sift(locale_pointer *index,unsigned root,unsigned count) {
    while(root<count/2) {
        unsigned child=root*2+1;
        if(child+1<count&&(uintptr_t)index[child].pointer<(uintptr_t)index[child+1].pointer)child++;
        if((uintptr_t)index[root].pointer>=(uintptr_t)index[child].pointer)return;
        locale_pointer swap=index[root];index[root]=index[child];index[child]=swap;root=child;
    }
}
static void pointer_sort(locale_pointer *index,unsigned count) {
    for(unsigned root=count/2;root>0;root--)pointer_sift(index,root-1,count);
    for(unsigned end=count-1;end>0;end--){locale_pointer swap=index[0];index[0]=index[end];index[end]=swap;pointer_sift(index,0,end);}
}
static bool decode(const uint8_t *input,size_t length,char *out) {
    tinfl_decompressor *state=heap_caps_malloc(sizeof(*state),MALLOC_CAP_SPIRAM|MALLOC_CAP_8BIT);
    if(!state)return false;
    tinfl_init(state);size_t consumed=length,produced=UI_LOCALE_RAW_BYTES;
    tinfl_status status=tinfl_decompress(state,input,&consumed,(uint8_t *)out,(uint8_t *)out,&produced,
        TINFL_FLAG_PARSE_ZLIB_HEADER|TINFL_FLAG_USING_NON_WRAPPING_OUTPUT_BUF);
    free(state);
    if(status!=TINFL_STATUS_DONE||consumed!=length||produced!=UI_LOCALE_RAW_BYTES)return false;
    for(unsigned i=0;i<UI_LOCALE_COUNT;i++) {
        size_t begin=ui_locale_offsets[i],end=i+1<UI_LOCALE_COUNT?ui_locale_offsets[i+1]:UI_LOCALE_RAW_BYTES;
        if(begin>=end||end>UI_LOCALE_RAW_BYTES||out[end-1]||memchr(out+begin,0,end-begin-1))return false;
    }
    return true;
}
bool ui_locale_init(void) {
    if(english&&pointers)return true;
    char *bytes=heap_caps_malloc(UI_LOCALE_RAW_BYTES,MALLOC_CAP_SPIRAM|MALLOC_CAP_8BIT);
    locale_pointer *index=heap_caps_malloc(sizeof(*index)*UI_LOCALE_COUNT,MALLOC_CAP_SPIRAM|MALLOC_CAP_8BIT);
    if(!bytes||!index||!decode(ui_locale_packed,sizeof(ui_locale_packed),bytes)){free(bytes);free(index);return false;}
    for(unsigned i=0;i<UI_LOCALE_COUNT;i++)index[i]=(locale_pointer){ui_locale_zh[i],i};
    pointer_sort(index,UI_LOCALE_COUNT);
    english=bytes;pointers=index;return true;
}
bool ui_locale_available(void){return english&&pointers;}
bool ui_locale_english(void){return selected_english;}
bool ui_locale_select(int language) {
    if(language<0||language>1||(language&&!ui_locale_available()))return false;
    selected_english=language==1;return true;
}
const char *ui_locale_language_text(unsigned id,int language) {
    if(id>=UI_LOCALE_COUNT)return "";
    return language&&english?english+ui_locale_offsets[id]:ui_locale_zh[id];
}
const char *ui_locale_text(unsigned id){return ui_locale_language_text(id,selected_english);}
unsigned ui_locale_id(const char *value) {
    if(!value||!pointers)return UI_LOCALE_NONE;
    uintptr_t address=(uintptr_t)value,start=(uintptr_t)english;
    if(address>=start&&address<start+UI_LOCALE_RAW_BYTES) {
        unsigned lo=0,hi=UI_LOCALE_COUNT;
        while(lo<hi){unsigned m=(lo+hi)/2;if(ui_locale_offsets[m]<address-start)lo=m+1;else hi=m;}
        return lo<UI_LOCALE_COUNT&&ui_locale_offsets[lo]==address-start?lo:UI_LOCALE_NONE;
    }
    unsigned lo=0,hi=UI_LOCALE_COUNT;
    while(lo<hi){unsigned m=(lo+hi)/2;if((uintptr_t)pointers[m].pointer<address)lo=m+1;else hi=m;}
    return lo<UI_LOCALE_COUNT&&pointers[lo].pointer==value?pointers[lo].id:UI_LOCALE_NONE;
}
const char *ui_locale_owned(const char *value){unsigned id=ui_locale_id(value);return id==UI_LOCALE_NONE?value:ui_locale_text(id);}
size_t ui_locale_memory_bytes(void){return english?UI_LOCALE_RAW_BYTES+UI_LOCALE_COUNT*sizeof(locale_pointer):0;}

const char *ui_locale_original(const char *value){unsigned id=ui_locale_id(value);return id==UI_LOCALE_NONE?value:ui_locale_language_text(id,0);}
