#!/usr/bin/env python3
"""Apply the explicit TAB5 language overlay to a fresh capacity source dependency."""
import argparse,hashlib,json,re,shutil
from pathlib import Path
from generate import generate
BASE_UI_SHA='89aefc7157a5e2a02c9b708ec8689b92f2002b2cfad42d87491d4bed20ae82c2'
def change(path,old,new,count=1):
 s=path.read_text(encoding='utf-8');assert s.count(old)==count,(path,old,s.count(old));path.write_text(s.replace(old,new),encoding='utf-8',newline='\n')
def apply(source):
 main=source/'firmware/main';tools=Path(__file__).parent
 if (main/'ui_locale.c').exists():raise ValueError('Locale output already exists; use a fresh capacity source tree')
 baseline=json.loads((tools/'source-baseline.json').read_text(encoding='utf-8'))
 for name,expected in baseline.items():
  if hashlib.sha256((source/name).read_bytes()).hexdigest()!=expected:raise ValueError('Wrong or modified baseline input: '+name)
 if hashlib.sha256((main/'tab5_ui_outline.zlib').read_bytes()).hexdigest()!='c8a7bd110b22b075944db2767cdff70afc57262d1a76cec4bec6bda3b481193b':raise ValueError('Apply the independent lossless capacity dependency first')
 rows=json.loads((tools/'catalog.json').read_text(encoding='utf-8'));sites=json.loads((tools/'sites.json').read_text(encoding='utf-8'));byraw={}
 for site in sites:
  if site['compare']:continue
  raw=site['raw']
  if raw not in byraw:byraw[raw]=len(byraw)
 groups={}
 for site in sites:
  if site['compare']:continue
  i=byraw[site['raw']]
  if rows[i]['ownership']!='device-ui' or i in (322,323):continue
  if site['global'] and site['file']=='ui_monthly_saver.h':
   i=next((r['id'] for r in rows[1089:1101] if r['zh']==rows[i]['zh']),i)
  # C arrays require constant initialization. Their copied value is localized at assembly sites below.
  if (site['file'],site['line']) in {('ui.c',4143),('ui_agenda.h',100),('ui_agenda.h',71)}:continue
  groups.setdefault(site['file'],[]).append((site['start'],site['end'],f'UI_K({i})' if site['global'] else f'UI_L({i})'))
 for name,edits in groups.items():
  path=main/name;b=path.read_bytes()
  for start,end,value in sorted(edits,reverse=True):b=b[:start]+value.encode()+b[end:]
  text=b.decode();text=text.replace('static const char *days[]={','const char *days[]={').replace('static const char *week[]={','const char *week[]={').replace('static const char *weekdays[]={','const char *weekdays[]={').replace('static const char *cn_grade[]={','const char *cn_grade[]={').replace('static const char *us_grade[]={','const char *us_grade[]={')
  path.write_text(text.replace('\r\n','\n'),encoding='utf-8',newline='\n')
 for name in ['ui_locale.h','ui_locale.c','ui_locale_ui.h','ui_locale_content.h']:shutil.copyfile(tools/name,main/name)
 manifest=generate(main/'ui_locale_data.inc')
 ui=main/'ui.c'
 # Central UI text paths retain provenance; no change to control callbacks.
 change(ui,'#include "ui_style.h"','#define UI_LOCALE_UI 1\n#include "ui_style.h"\n#include "ui_locale_ui.h"')
 change(ui,'} ui_voice_workspace;','    ui_locale_state locale;ui_locale_ui_state locale_ui;\n    lv_obj_t *language_selector,*language_row,*language_feedback;\n} ui_voice_workspace;')
 change(ui,'static ui_voice_workspace *ui_voice_work;','static ui_voice_workspace *ui_voice_work;\nui_locale_state *ui_locale_state_get(void){return &ui_voice_work->locale;}\nstatic ui_locale_ui_state *ui_locale_ui_state_get(void){return &ui_voice_work->locale_ui;}\n#define display_language_selector (ui_voice_work->language_selector)\n#define display_language_row (ui_voice_work->language_row)\n#define display_language_feedback (ui_voice_work->language_feedback)')
 change(ui,'static void ui_text(lv_obj_t *object,const char *value) {','static void ui_text_raw(lv_obj_t *object,const char *value) {')
 change(ui,'static void ui_text_fmt(lv_obj_t *object,const char *format,...) {','static void ui_text(lv_obj_t *object,const char *value) {\n    ui_text_raw(object,locale_bind_text(object,value,1));\n}\nstatic void ui_text_fmt(lv_obj_t *object,const char *format,...) {\n    unsigned locale_id=ui_locale_id(format);format=ui_locale_owned(format);')
 change(ui,'if(size>=0&&(size_t)size<sizeof(local))ui_text(object,local);','if(size>=0&&(size_t)size<sizeof(local))ui_text_raw(object,local);')
 change(ui,'ui_text(object,full);free(full);','ui_text_raw(object,full);free(full);')
 change(ui,'    va_end(copy);\n}\nvolatile unsigned','    if(size>=0)locale_record_format(object,locale_id,record);\n    va_end(record);va_end(copy);\n}\nvolatile unsigned')
 change(ui,'int size=vsnprintf(local,sizeof(local),format,args);','va_list record;va_copy(record,copy);\n    int size=vsnprintf(local,sizeof(local),format,args);')
 change(ui,'if(previous&&lv_label_get_text(previous)[0])lv_label_set_text(previous,"");','if(previous&&lv_label_get_text(previous)[0])locale_label_text(previous,"");')
 # Direct text/widget setters after the locale header use the same explicit bindings.
 s=ui.read_text(encoding='utf-8');a,b=s.split('volatile unsigned tab5_backlight_changes',1)
 b=b.replace('lv_label_set_text(', 'locale_label_text(').replace('lv_dropdown_set_options(', 'locale_dropdown_options(').replace('lv_checkbox_set_text(', 'locale_checkbox_text(')
 s=a+'volatile unsigned tab5_backlight_changes'+b
 # Global UI arrays are translated only at their explicit use sites, never by matching user buffers.
 for expr in ['names[index]','names[prefs.order[i]]','names[primary_pages[i]]']:s=s.replace(expr,'ui_locale_owned('+expr+')')
 s=s.replace('char ota_state[160]="未开始";','char ota_state[160];snprintf(ota_state,sizeof(ota_state),"%s",UI_L(238));')
 # Conditional original option list is kept intact for non-art builds.
 start=s.index('    saver_selector=dropdown(screen_options,');end=s.index(',452,316,270',start)
 s=s[:start]+'    saver_selector=dropdown(screen_options,\n#if TAB5_LOCAL_ART\n        UI_L(1087)\n#else\n        UI_L(1088)\n#endif\n        '+s[end:]
 needle='    screen_orientation_mode=ui_orientation_load();';assert needle in s
 s=s.replace(needle,'    ui_locale_init();ui_locale_select(ui_display_language_load());\n'+needle)
 ui.write_text(s,encoding='utf-8',newline='\n')
 # Global error arrays have constant pointer identity and remain explicitly owned.
 for key in ['read','save','limit']:
  path=main/'ui_session_notifications.h';s2=path.read_text(encoding='utf-8');s2=s2.replace('static const char reminder_'+key+'_error[] =','static const char *const reminder_'+key+'_error =');path.write_text(s2,encoding='utf-8',newline='\n')
 # Explicit owned global arrays assembled through printf retain data indexes.
 for filename,names in {'ui_calendar.h':['calendar_terms','calendar_month_names','calendar_day_names'],'ui_clock_faces.h':['clock_style_names'],'ui_dashboard.h':['home_provider_names'],'ui_markets.h':['market_names']}.items():
  path=main/filename;s=path.read_text(encoding='utf-8')
  for name in names:
   # Uses have a single non-nested index in these helpers; leave declarations untouched.
   s=re.sub(r'\b'+name+r'\[([^\[\]]+)\]',lambda m:m.group(0) if m.group(1).isdigit() or m.group(1).isupper() else 'ui_locale_owned('+m.group(0)+')',s)
  path.write_text(s,encoding='utf-8',newline='\n')
 for path in main.glob('ui_*.h'):
  if path.name in ('ui_locale_ui.h',):continue
  original=path.read_text(encoding='utf-8');s=original.replace('lv_label_set_text(', 'locale_label_text(').replace('lv_dropdown_set_options(', 'locale_dropdown_options(').replace('lv_checkbox_set_text(', 'locale_checkbox_text(')
  if s!=original:path.write_text(s,encoding='utf-8',newline='\n')
 change(main/'ui_agenda.h','char remaining[64]="等待校时";','char remaining[64];snprintf(remaining,sizeof(remaining),"%s",UI_L(399));')
 change(main/'ui_agenda.h','char when[80]="待办",day[40]="";','char when[80],day[40]="";snprintf(when,sizeof(when),"%s",UI_L(405));')
 # Keep both optional rows and the new language row inside the scrolling panel.
 change(main/'ui_date_countdown.h','lv_obj_set_height(lv_obj_get_parent(date_settings_row),selected?536:456);','if(display_language_row)lv_obj_set_y(display_language_row,selected?560:480);\n    lv_obj_set_height(lv_obj_get_parent(date_settings_row),selected?646:566);')
 # Locale callbacks are UI-only and persist one independent preference key.
 needle='static void first_frame_light(lv_timer_t *timer) {'
 callback='''static void locale_views_refresh(void);
static void display_language_action(lv_event_t *e) {
    int before=ui_locale_english()?1:0;
    int wanted=lv_dropdown_get_selected(lv_event_get_target(e));
    if(wanted==before)return;
    if(!locale_bindings_complete||!ui_locale_available()) {
        lv_dropdown_set_selected(display_language_selector,before);ui_text(display_language_feedback,UI_L(1085));return;
    }
    if(!ui_display_language_save(wanted)) {
        lv_dropdown_set_selected(display_language_selector,before);ui_text(display_language_feedback,UI_L(1084));return;
    }
    ui_locale_select(wanted);locale_refresh();locale_views_refresh();ui_text(display_language_feedback,UI_L(1086));tab5_draw_cache_drop();lv_obj_invalidate(lv_screen_active());
}
'''
 change(ui,needle,callback+needle)
 needle='    date_settings_row=shape(screen_options,'
 # Add the row after date_settings_row has been created; before final date refresh.
 s=ui.read_text(encoding='utf-8');needle='    date_settings_refresh();';at=s.rfind(needle);assert at>0
 s=s[:at]+'''    display_language_row=shape(screen_options,0,480,898,86,0x2B3539,0);
    label(display_language_row,UI_L(1082),0,0,430,false);
    display_language_feedback=label(display_language_row,"",0,36,430,false);ui_text_font(display_language_feedback,&tab5_font_18,0);
    display_language_selector=dropdown(display_language_row,UI_L(1083),452,20,430,ui_locale_english()?1:0,display_language_action,0);
    if(!ui_locale_available()||!locale_bindings_complete){lv_obj_add_state(display_language_selector,LV_STATE_DISABLED);ui_text(display_language_feedback,UI_L(1085));}
'''+s[at:];ui.write_text(s,encoding='utf-8',newline='\n')
 # ui_style is included before the implementation, so a forward declaration avoids recursion.
 style=main/'ui_style.h';s=style.read_text(encoding='utf-8');needle='static inline void ui_text_font(lv_obj_t *obj,const lv_font_t *font,lv_style_selector_t selector) {'
 s=s.replace(needle,'#ifdef UI_LOCALE_UI\nstatic const lv_font_t *locale_font(lv_obj_t *,const lv_font_t *,lv_style_selector_t);\n#endif\n'+needle+'\n#ifdef UI_LOCALE_UI\n    font=locale_font(obj,font,selector);\n#endif');style.write_text(s,encoding='utf-8',newline='\n')
 # Keep semantic classification in the original language.
 health=main/'ui_runtime_health.h';s=health.read_text(encoding='utf-8').replace('strlen(UI_L(922))','strlen("资源服务")').replace('strstr(reason,','strstr(ui_locale_original(reason),')
 s=s.replace('!strncmp(lv_label_get_text(banner),"系统监控：",strlen(UI_L(999)))','!strncmp(lv_label_get_text(banner),UI_L(999),strlen(UI_L(999)))')
 s=s.replace('!strcmp(lv_label_get_text(banner),"桥接连接已中断")','!strcmp(lv_label_get_text(banner),UI_L(875))').replace('!strcmp(lv_label_get_text(banner),"监控数据已过期")','!strcmp(lv_label_get_text(banner),UI_L(874))');health.write_text(s,encoding='utf-8',newline='\n')
 change(ui,'const char *today_prefix=UI_L(146);','const char *today_prefix="今日";')
 change(ui,'!strcmp(lv_label_get_text(banner),"生日提醒 · 点击查看日历")','(locale_has_resource(banner,588)||!strcmp(lv_label_get_text(banner),UI_L(588)))')
 s=ui.read_text(encoding='utf-8');at=s.rfind('    bsp_display_unlock();');assert at>0;s=s[:at]+'    locale_refresh();\n'+s[at:];ui.write_text(s,encoding='utf-8',newline='\n')
 change(ui,'#include "ui_calendar.h"','#include "ui_calendar.h"\n#include "ui_locale_content.h"')
 s=ui.read_text(encoding='utf-8').replace('codex_companion_label(', 'locale_companion_label(')
 s=s.replace('overview_weather_footer(w,condition_text,position,positioned);','overview_weather_footer(w,locale_weather_condition(w),position,positioned);').replace('ui_text(weather_condition,text(w,"condition"));','ui_text(weather_condition,locale_weather_condition(w));')
 needle='    const char *days[] = {UI_L(138)'
 at=s.index(needle);s=s[:at]+'    char locale_lunar[48],locale_term[96];\n    locale_clock_calendar(local.tm_year+1900,local.tm_mon+1,local.tm_mday,&lunar,&term,locale_lunar,sizeof(locale_lunar),locale_term,sizeof(locale_term));\n'+s[at:]
 # Preserve the original ui_start optimization attribute on ui_start.
 pos=s.rfind('#if defined(__GNUC__)',0,s.index('void ui_start(void) {'));assert pos>0
 s=s[:pos]+'static void locale_views_refresh(void) {\n    for(int i=0;i<8;i++)ui_text_fmt(order_rows[i],"%d. %s",i+1,ui_locale_owned(names[prefs.order[i]]));\n    monthly_received=-2;\n    if(shown) {\n        cJSON *weather_data=item(shown,"weather");double position=0;\n        bool positioned=weather_temperature_position(weather_data,&position);\n        overview_weather_footer(weather_data,locale_weather_condition(weather_data),position,positioned);\n        ui_text(weather_condition,locale_weather_condition(weather_data));\n        cJSON *humidity=item(weather_data,"humidity");\n        bool known=cJSON_IsNumber(humidity)&&humidity->valuedouble>=0&&humidity->valuedouble<=100;\n        weather_facts_render(weather_data,known,known?(int)lround(humidity->valuedouble):0);\n        weather_forecast_render(weather_data);render_quota();\n    }\n}\n'+s[pos:]
 ui.write_text(s,encoding='utf-8',newline='\n')
 companion=main/'ui_claude_companion.h';s=companion.read_text(encoding='utf-8').replace('codex_companion_label(', 'locale_companion_label(');companion.write_text(s,encoding='utf-8',newline='\n')
 weather=main/'ui_weather.h';s=weather.read_text(encoding='utf-8').replace('ui_text(day_condition[i],text(d,"condition"));','ui_text(day_condition[i],locale_weather_condition(d));');weather.write_text(s,encoding='utf-8',newline='\n')

 unlock=main/'ui_unlock.h';s=unlock.read_text(encoding='utf-8').replace('strcmp(message,','strcmp(ui_locale_original(message),');unlock.write_text(s,encoding='utf-8',newline='\n')
 prefs=main/'ui_prefs.h';prefs.write_text(prefs.read_text(encoding='utf-8')+'\nint ui_display_language_load(void);\nbool ui_display_language_save(int language);\n',encoding='utf-8',newline='\n')
 prefs=main/'ui_prefs.c';prefs.write_text(prefs.read_text(encoding='utf-8')+'''\nint ui_display_language_load(void) {
    nvs_handle_t h;uint8_t language=0;
    if(nvs_open("aibot_tab5",NVS_READONLY,&h)==ESP_OK) {
        if(nvs_get_u8(h,"display_lang",&language)!=ESP_OK)language=0;
        nvs_close(h);
    }
    return language<=1?language:0;
}
bool ui_display_language_save(int language) {
    if(language<0||language>1)return false;
    nvs_handle_t h;if(nvs_open("aibot_tab5",NVS_READWRITE,&h)!=ESP_OK)return false;
    esp_err_t result=nvs_set_u8(h,"display_lang",(uint8_t)language);
    if(result==ESP_OK)result=nvs_commit(h);
    uint8_t actual=255;
    if(result==ESP_OK)result=nvs_get_u8(h,"display_lang",&actual);
    nvs_close(h);return result==ESP_OK&&actual==language;
}
''',encoding='utf-8',newline='\n')
 change(main/'CMakeLists.txt','"ui_prefs.c"','"ui_prefs.c" "ui_locale.c"')
 preview_cmake=source/'tests/ui-preview/CMakeLists.txt'
 preview_cmake.write_text(preview_cmake.read_text(encoding='utf-8')+'\ntarget_sources(ui-preview PRIVATE "${ROOT}/firmware/main/ui_locale.c")\n',encoding='utf-8',newline='\n')
 cmake=main/'CMakeLists.txt';cmake.write_text(cmake.read_text(encoding='utf-8')+'\nset_property(SOURCE ui.c ui_locale.c APPEND PROPERTY COMPILE_OPTIONS -fstack-usage)\n',encoding='utf-8',newline='\n')
 stubs=source/'tests/ui-preview/ui_preview_stubs.h';stubs.write_text(stubs.read_text(encoding='utf-8')+'''\nstatic int preview_display_language;
static bool preview_language_save_fail;
int ui_display_language_load(void){return preview_display_language;}
bool ui_display_language_save(int language){if(preview_language_save_fail||language<0||language>1)return false;preview_display_language=language;return true;}
''',encoding='utf-8',newline='\n')
 probe=source/'tests/ui-preview/ui_locale_probe.h';shutil.copyfile(tools/'ui_locale_probe.h',probe)
 preview=source/'tests/ui-preview/preview.c'
 change(preview,'int main(void) {','#include "ui_locale_probe.h"\nint main(void) {')
 change(preview,'    lv_init(); ui_start();','    if(getenv("TAB5_LANGUAGE_BOOT_EN"))preview_display_language=1;\n    lv_init(); ui_start();\n    if(getenv("TAB5_LANGUAGE_ONLY")){locale_probe();return 0;}\n    if(getenv("TAB5_LANGUAGE_BOOT_EN")){locale_cold_probe();return 0;}')
 # Field acceptance: bounded English labels and owned bridge status projections.
 change(main/'build_revision.h','AIBOT_INTERNAL_REVISION=R2','AIBOT_INTERNAL_REVISION=R4')
 change(main/'ui_quick_console.h','lv_obj_t *quick_heading=label(quick_layer,UI_L(873),94,21,260,false);','lv_obj_t *quick_heading=label(quick_layer,UI_L(873),94,21,260,false);\n    lv_obj_set_height(quick_heading,39);lv_label_set_long_mode(quick_heading,LV_LABEL_LONG_CLIP);')
 source_ui=main/'ui_session_source.h'
 change(source_ui,'    return s;\n}', '    cJSON *source=item(task,"source");\n    const char *id=text(source,"id"),*kind=text(source,"kind");\n    if(!strcmp(id,"unknown")&&!strcmp(kind,"unknown")&&!strcmp(s,"来源未知"))return UI_L(1014);\n    if(!strcmp(id,"claude.terminal")&&!strcmp(kind,"terminal")&&!strcmp(s,"原生终端"))return UI_L(1110);\n    if(!strcmp(id,"multiple")&&!strcmp(kind,"unknown")&&!strcmp(s,"多端打开"))return UI_L(1111);\n    if(!strcmp(id,"claude.background")&&!strcmp(kind,"harness")&&!strcmp(s,"后台会话"))return UI_L(1112);\n    return s;\n}')
 change(source_ui,'session_source_width(label,width-16);session_source_text(label,caption);','session_source_width(label,width-16);\n    lv_label_set_long_mode(label,ui_locale_id(caption)!=UI_LOCALE_NONE?LV_LABEL_LONG_CLIP:LV_LABEL_LONG_DOT);if(lv_obj_get_width(label)!=width-16)lv_obj_update_layout(box);session_source_text(label,caption);')
 computer=main/'ui_computer.h'
 change(computer,'    if(computer_pending_click.active&&!computer_pending_click.media)status=', '    if(computer_view->ready&&!strcmp(status,"电脑已连接"))status=UI_L(673);\n    if(computer_pending_click.active&&!computer_pending_click.media)status=')
 # Calendar cells have 100/28px captions; fit each translated note/mark within its own width.
 change(main/'ui_calendar.h','ui_text(calendar_notes[i],note);int kind;', 'ui_text(calendar_notes[i],note);ui_text_font(calendar_notes[i],&tab5_font_24,0);int kind;')
 change(main/'ui_calendar.h','tint(calendar_marks[i],birthday?PLAN_GOLD:', 'ui_text_font(calendar_marks[i],&tab5_font_24,0);\n        tint(calendar_marks[i],birthday?PLAN_GOLD:')
 # Storage has a worker-owned formatter outside the UI translation sites.
 gallery=main/'gallery_remote.c';g=gallery.read_text(encoding='utf-8')
 old='void gallery_storage_status(char *out,size_t size) {';assert g.count(old)==1
 g=g.replace(old,'void gallery_storage_status_language(char *out,size_t size,bool english) {')
 phrases={"使用设备缓存":"Device cache","等待 TF 卡就绪":"Waiting for TF card","保存暂停，请检查 TF 卡":"Save paused; check TF card","保存完成 · 名画 %u · 书法 %u":"Saved · Paintings %u · Calligraphy %u","%s详情更新 %u/%u":"%s details %u/%u","书法":"Calligraphy","名画":"Paintings","正在保存":"Saving","等待电脑连接":"Waiting for computer","等待可用内存":"Waiting for memory","等待图库目录":"Waiting for catalog","等待继续保存":"Waiting to resume","%s · 名画 %u/%u · 书法 %u/%u":"%s · Paintings %u/%u · Calligraphy %u/%u"}
 start=g.index('void gallery_storage_status_language(');end=g.index('enum { CATALOG_RECHECK_MS',start)
 body=g[start:end]
 for zh,en in phrases.items():
  body=body.replace('"'+zh+'"','(english?"'+en+'":"'+zh+'")')
 g=g[:start]+body+'void gallery_storage_status(char *out,size_t size){gallery_storage_status_language(out,size,false); }\n'+g[end:];gallery.write_text(g,encoding='utf-8',newline='\n')
 header=main/'gallery_remote.h';header.write_text(header.read_text(encoding='utf-8')+'\nvoid gallery_storage_status_language(char *out,size_t size,bool english);\n',encoding='utf-8',newline='\n')
 change(ui,'gallery_storage_status(storage,sizeof(storage));','gallery_storage_status_language(storage,sizeof(storage),ui_locale_english());')
 preview_gallery=main/'ui_gallery_saver.h';needle='static gallery_guide preview_guide;'
 change(preview_gallery,needle,'static bool preview_gallery_storage_complete;\nvoid gallery_storage_status_language(char *out,size_t size,bool english){if(preview_gallery_storage_complete){snprintf(out,size,english?"Saved · Paintings %u · Calligraphy %u":"保存完成 · 名画 %u · 书法 %u",366u,366u);}else gallery_storage_status(out,size); }\n'+needle)
 # R4 only projects owned receipt/status text; OTA worker/control code stays byte-identical.
 change(ui,'ui_locale_state locale;ui_locale_ui_state locale_ui;','ui_locale_state locale;ui_locale_ui_state locale_ui;char ota_translation[160];')
 change(ui,'ui_text(codex_receipt,task_running?"":receipt->valuestring);','ui_text(codex_receipt,task_running?"":locale_receipt(receipt->valuestring));')
 change(ui,'ui_text(codex_reply_status,receipt->valuestring);','ui_text(codex_reply_status,locale_receipt(receipt->valuestring));')
 change(ui,'ui_text(codex_reply_status,text(codex_inline_reply,"receipt"));','ui_text(codex_reply_status,locale_receipt(text(codex_inline_reply,"receipt")));')
 change(ui,'bool running=strstr(lv_label_get_text(status_labels[i]),"运行")!=NULL;','bool running=locale_has_resource(status_labels[i],292)||strstr(lv_label_get_text(status_labels[i]),"运行")!=NULL;')
 change(ui,'ota_update_completed()||verifying_now)ui_text(ota_progress,status);','ota_update_completed()||verifying_now)ui_text(ota_progress,locale_ota_status(status,ui_voice_work->ota_translation,sizeof(ui_voice_work->ota_translation)));')
 change(ui,'ui_text_fmt(ota_progress,UI_L(227),status,percent);','ui_text_fmt(ota_progress,UI_L(227),locale_ota_status(status,ui_voice_work->ota_translation,sizeof(ui_voice_work->ota_translation)),percent);')
 change(ui,'ota_feedback_set(status);','ota_feedback_set(locale_ota_status(status,ui_voice_work->ota_translation,sizeof(ui_voice_work->ota_translation)));')
 change(ui,'?"":ota_state);','?"":locale_ota_status(ota_state,ui_voice_work->ota_translation,sizeof(ui_voice_work->ota_translation)));')
 # Extra probe is selected alone: no broad suite or device traffic.
 shutil.copyfile(tools/'ui_field_probe.h',main.parent.parent/'tests/ui-preview/ui_field_probe.h')
 change(preview,'#include "ui_locale_probe.h"','#include "ui_locale_probe.h"\n#include "ui_field_probe.h"')
 change(preview,'    if(getenv("TAB5_LANGUAGE_ONLY"))','    if(getenv("TAB5_REMAINING_ONLY")){locale_remaining_probe();return 0;}\n    if(getenv("TAB5_FIELD_ONLY")){locale_field_probe();return 0;}\n    if(getenv("TAB5_LANGUAGE_ONLY"))')
 return manifest
if __name__=='__main__':
 p=argparse.ArgumentParser();p.add_argument('source',type=Path);p.add_argument('--release-version');a=p.parse_args();result=apply(a.source)
 if a.release_version:
  declared=(Path(__file__).resolve().parents[2]/'versions/TAB5').read_text(encoding='utf-8').strip()
  if a.release_version!=declared or not re.fullmatch(r'0\.2\.(0|[1-9]\d*)-ui',declared):raise ValueError('Release version must match versions/TAB5')
  change(a.source/'firmware/CMakeLists.txt','set(PROJECT_VER "0.2.327-ui")',f'set(PROJECT_VER "{declared}")')
  result['releaseVersion']=declared
 print(json.dumps(result,indent=2))
