#pragma once
#if defined(__GNUC__) && !defined(__clang__)
#pragma GCC push_options
#pragma GCC optimize ("Os")
#endif
#include "ui_locale.h"
#include "esp_heap_caps.h"
#include "tab5_vector_font.h"
#include "codex_companion.h"
static const char *locale_companion_label(codex_companion_state state);
#include <stdarg.h>
// Explicit UI bindings. Never classify text by value: user buffers remain opaque.
typedef struct ui_locale_binding {
    struct ui_locale_binding *next;
    lv_obj_t *object;
    char *formatted[2];
    const lv_font_t *font;
    uint16_t id;
    uint8_t kind; // 0 raw, 1 label, 2 dropdown, 3 checkbox, 4 formatted label
} ui_locale_binding;
typedef struct {ui_locale_binding *bindings[128];size_t bytes;bool failed;} ui_locale_ui_state;
static ui_locale_ui_state *ui_locale_ui_state_get(void);
#define locale_bindings (ui_locale_ui_state_get()->bindings)
#define locale_binding_bytes (ui_locale_ui_state_get()->bytes)
#define locale_bindings_complete (!ui_locale_ui_state_get()->failed)
#define locale_binding_failed (ui_locale_ui_state_get()->failed)
static unsigned locale_bucket(lv_obj_t *object){return ((uintptr_t)object>>4)%128;}
static void locale_clear_format(ui_locale_binding *b) {
    for(int i=0;i<2;i++)if(b->formatted[i]){locale_binding_bytes-=strlen(b->formatted[i])+1;free(b->formatted[i]);b->formatted[i]=NULL;}
}
static void locale_binding_delete(lv_event_t *e) {
    ui_locale_binding *b=lv_event_get_user_data(e),**at=&locale_bindings[locale_bucket(b->object)];
    while(*at&&*at!=b)at=&(*at)->next;
    if(*at)*at=b->next;
    locale_clear_format(b);locale_binding_bytes-=sizeof(*b);free(b);
}
static ui_locale_binding *locale_binding(lv_obj_t *object,bool create) {
    unsigned bucket=locale_bucket(object);
    for(ui_locale_binding *b=locale_bindings[bucket];b;b=b->next)if(b->object==object)return b;
    if(!create)return NULL;
    if(locale_binding_bytes+sizeof(ui_locale_binding)>128*1024){locale_binding_failed=true;return NULL;}
    ui_locale_binding *b=heap_caps_malloc(sizeof(*b),MALLOC_CAP_SPIRAM|MALLOC_CAP_8BIT);
    if(!b){locale_binding_failed=true;return NULL;}
    memset(b,0,sizeof(*b));b->object=object;b->id=UI_LOCALE_NONE;b->next=locale_bindings[bucket];locale_bindings[bucket]=b;
    locale_binding_bytes+=sizeof(*b);lv_obj_add_event_cb(object,locale_binding_delete,LV_EVENT_DELETE,b);return b;
}
// Resource identity survives LVGL LONG_DOT rewriting the visible label buffer.
static bool locale_has_resource(lv_obj_t *object,unsigned id) {
    ui_locale_binding *b=locale_binding(object,false);
    return b&&(b->kind==1||b->kind==4)&&b->id==id;
}
static const lv_font_t *locale_supported_font(const lv_font_t *font,const char *text) {
    if(!ui_locale_english()||!font)return font;
    uint32_t at=0;
    while(text[at]){uint32_t ch=lv_text_encoded_next(text,&at);lv_font_glyph_dsc_t glyph;
        if(ch=='\n'||ch=='\r'||ch=='\t')continue;
        if(!lv_font_get_glyph_dsc(font,&glyph,ch,0)||glyph.is_placeholder) {
            return font->line_height>=36?&tab5_font_40:font->line_height>=27?&tab5_font_30:font->line_height>=22?&tab5_font_24:font->line_height>=18?&tab5_font_18:&tab5_font_14;
        }
    }
    return font;
}
static const lv_font_t *locale_fitted_font(lv_obj_t *object,const lv_font_t *font,const char *value) {
    font=locale_supported_font(font,value);
    if(!ui_locale_english()||!lv_obj_check_type(object,&lv_label_class))return font;
    unsigned id=ui_locale_id(value);
    if(id==289||(id>=302&&id<=307))return &tab5_font_20;
    lv_obj_t *parent=lv_obj_get_parent(object);
    if(!parent||!lv_obj_check_type(parent,&lv_button_class))return font;
    int width=lv_obj_get_width(parent)-lv_obj_get_style_pad_left(parent,0)-lv_obj_get_style_pad_right(parent,0);
    if(lv_obj_get_style_align(object,0)==LV_ALIGN_LEFT_MID)width-=LV_MAX(0,lv_obj_get_x(object));
    int own=lv_obj_get_style_width(object,0);if(own>0&&own<width)width=own;
    if(width<=0)return font;
    const lv_font_t *choices[]={font,&tab5_font_30,&tab5_font_24,&tab5_font_20,&tab5_font_18,&tab5_font_14};
    for(unsigned i=0;i<sizeof(choices)/sizeof(choices[0]);i++) {
        if(choices[i]->line_height>font->line_height)continue;
        lv_point_t measured;lv_text_get_size(&measured,value,choices[i],0,0,LV_COORD_MAX,LV_TEXT_FLAG_NONE);
        if(measured.x<=width)return choices[i];
    }
    return &tab5_font_14;
}
static const char *locale_bind_text(lv_obj_t *object,const char *value,int kind) {
    unsigned id=ui_locale_id(value);ui_locale_binding *b=locale_binding(object,id!=UI_LOCALE_NONE);
    if(b){locale_clear_format(b);b->id=id;b->kind=id==UI_LOCALE_NONE?0:kind;}
    return id==UI_LOCALE_NONE?value:ui_locale_text(id);
}
static void locale_label_text(lv_obj_t *object,const char *value) {
    value=locale_bind_text(object,value,1);lv_label_set_text(object,value);
}
static void locale_dropdown_options(lv_obj_t *object,const char *value) {
    value=locale_bind_text(object,value,2);lv_dropdown_set_options(object,value);
}
static void locale_checkbox_text(lv_obj_t *object,const char *value) {
    value=locale_bind_text(object,value,3);lv_checkbox_set_text(object,value);
}
static void locale_record_format(lv_obj_t *object,unsigned id,va_list args) {
    if(id==UI_LOCALE_NONE){ui_locale_binding *old=locale_binding(object,false);if(old){locale_clear_format(old);old->kind=0;old->id=UI_LOCALE_NONE;}return;}
    ui_locale_binding *b=locale_binding(object,true);if(!b)return;
    if(b->kind==4&&b->id==id&&!strcmp(b->formatted[ui_locale_english()],lv_label_get_text(object)))return;
    char *values[2]={0};size_t pending=0;
    for(int language=0;language<2;language++) {
        va_list copy;va_copy(copy,args);int length=vsnprintf(NULL,0,ui_locale_language_text(id,language),copy);va_end(copy);
        if(length<0||locale_binding_bytes+pending+(size_t)length+1>128*1024)goto failed;
        values[language]=heap_caps_malloc((size_t)length+1,MALLOC_CAP_SPIRAM|MALLOC_CAP_8BIT);
        if(!values[language])goto failed;
        pending+=(size_t)length+1;
        va_copy(copy,args);vsnprintf(values[language],(size_t)length+1,ui_locale_language_text(id,language),copy);va_end(copy);
    }
    locale_clear_format(b);b->formatted[0]=values[0];b->formatted[1]=values[1];b->id=id;b->kind=4;
    locale_binding_bytes+=strlen(values[0])+strlen(values[1])+2;return;
failed:
    free(values[0]);free(values[1]);locale_binding_failed=true;
}
static const lv_font_t *locale_font(lv_obj_t *object,const lv_font_t *font,lv_style_selector_t selector) {
    if(selector)return font;
    ui_locale_binding *b=locale_binding(object,false);if(!b||!b->kind)return font;
    b->font=font;
    const char *value=b->kind==4?b->formatted[ui_locale_english()]:ui_locale_text(b->id);
    return locale_fitted_font(object,font,value?value:"");
}
static void locale_refresh(void) {
    for(unsigned i=0;i<128;i++)for(ui_locale_binding *b=locale_bindings[i];b;b=b->next) {
        if(!b->kind)continue;
        const char *value=b->kind==4?b->formatted[ui_locale_english()]:ui_locale_text(b->id);
        if(b->kind==2){unsigned selected=lv_dropdown_get_selected(b->object);lv_dropdown_set_options(b->object,value);lv_dropdown_set_selected(b->object,selected);}
        else if(b->kind==3)lv_checkbox_set_text(b->object,value);
        else lv_label_set_text(b->object,value);
        if(b->font)lv_obj_set_style_text_font(b->object,locale_fitted_font(b->object,b->font,value),0);
    }
}

#if defined(__GNUC__) && !defined(__clang__)
#pragma GCC pop_options
#endif
