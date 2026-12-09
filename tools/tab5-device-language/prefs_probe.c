#include <assert.h>
#include <stdio.h>
#include <string.h>
#include "ui_prefs.h"
#include "nvs.h"
static int disk=-1,pending=-1;
static bool fail_open,fail_read,fail_set,fail_commit;
static unsigned writes,commits,closes;
int nvs_open(const char *ns,int mode,nvs_handle_t *h){assert(!strcmp(ns,"aibot_tab5"));assert(mode==NVS_READONLY||mode==NVS_READWRITE);if(fail_open)return -1;*h=1;pending=disk;return 0;}
void nvs_close(nvs_handle_t h){assert(h==1);closes++;}
int nvs_get_u8(nvs_handle_t h,const char *key,uint8_t *out){assert(h==1&&!strcmp(key,"display_lang"));if(fail_read||disk<0)return -1;*out=(uint8_t)disk;return 0;}
int nvs_set_u8(nvs_handle_t h,const char *key,uint8_t value){assert(h==1&&!strcmp(key,"display_lang"));writes++;if(fail_set)return -1;pending=value;return 0;}
int nvs_commit(nvs_handle_t h){assert(h==1);commits++;if(fail_commit)return -1;disk=pending;return 0;}
int main(void) {
    assert(ui_display_language_load()==0&&disk==-1); // old install: no key and no writes
    assert(!writes&&!commits);
    for(int language=0;language<=1;language++)assert(ui_display_language_save(language)&&ui_display_language_load()==language);
    unsigned before=writes;assert(!ui_display_language_save(-1)&&!ui_display_language_save(2)&&writes==before);
    fail_set=true;assert(!ui_display_language_save(0)&&disk==1);fail_set=false;
    fail_commit=true;assert(!ui_display_language_save(0)&&disk==1);fail_commit=false;
    fail_open=true;assert(!ui_display_language_save(0)&&ui_display_language_load()==0&&disk==1);fail_open=false;
    fail_read=true;assert(!ui_display_language_save(1)&&disk==1);assert(ui_display_language_load()==0);fail_read=false;
    for(int unknown=2;unknown<=255;unknown++){disk=unknown;assert(ui_display_language_load()==0&&disk==unknown);}
    disk=1;assert(ui_display_language_load()==1);assert(ui_display_language_save(0)&&ui_display_language_load()==0);
    printf("TAB5_LOCALE_PREFS_OK old_install_default=1 restart_roundtrip=1 unknown_values=254 storage_failures=4 independent_key=1 closes=%u\n",closes);
}
