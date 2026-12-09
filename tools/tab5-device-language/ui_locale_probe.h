#pragma once
static void locale_test_select(int value) {
    lv_dropdown_set_selected(display_language_selector,value);
    lv_obj_send_event(display_language_selector,LV_EVENT_VALUE_CHANGED,NULL);
}
static void locale_cache_compare(void) {
    extern bool (*tab5_lvgl_cache_ready)(const lv_obj_t *);
    extern bool (*tab5_lvgl_cache_draw)(lv_layer_t *,lv_obj_t *);
    bool (*ready)(const lv_obj_t *)=tab5_lvgl_cache_ready;
    bool (*draw)(lv_layer_t *,lv_obj_t *)=tab5_lvgl_cache_draw;
    lv_draw_buf_t *cached=lv_snapshot_take(lv_screen_active(),LV_COLOR_FORMAT_RGB565);assert(cached);
    tab5_lvgl_cache_ready=NULL;tab5_lvgl_cache_draw=NULL;
    lv_draw_buf_t *plain=lv_snapshot_take(lv_screen_active(),LV_COLOR_FORMAT_RGB565);assert(plain);
    assert(cached->data_size==plain->data_size&&!memcmp(cached->data,plain->data,cached->data_size));
    lv_draw_buf_destroy(cached);lv_draw_buf_destroy(plain);
    tab5_lvgl_cache_ready=ready;tab5_lvgl_cache_draw=draw;
    puts("TAB5_LANGUAGE_CACHE_PIXELS_OK cached_equals_uncached");
}
static void locale_probe(void) {
    assert(ui_locale_available()&&locale_bindings_complete&&!ui_locale_english());
    for(unsigned id=0;id<1110;id++) {
        if((id>=590&&id<=597)||(id>=799&&id<=808)||id==810||id==812)continue; // original content uses its original dedicated fonts
        const char *value=ui_locale_language_text(id,1);uint32_t at=0;
        while(value[at]){uint32_t ch=lv_text_encoded_next(value,&at);lv_font_glyph_dsc_t glyph;
            if(ch=='\n'||ch=='\r')continue;
            assert(lv_font_get_glyph_dsc(&tab5_font_24,&glyph,ch,0)&&!glyph.is_placeholder);
        }
    }
    puts("TAB5_LANGUAGE_GLYPHS_OK full_catalog_existing_vector_font");
    ui_preferences before=prefs;device_config device_before=preview_config;
    unsigned pref_saves=preview_preferences_saves,ota_starts=preview_ota_starts,flash_starts=preview_flash_starts;
    lv_obj_t *scratch=lv_obj_create(lv_screen_active());lv_obj_set_size(scratch,800,200);
    lv_obj_t *owned=label(scratch,UI_L(9),0,0,200,false);
    lv_obj_t *original=label(scratch,"",0,50,600,false);char user_text[]="设置 / 原始作品 / AAPL / user 123";ui_text(original,user_text);
    lv_obj_t *formatted=label(scratch,"",0,100,600,false);ui_text_fmt(formatted,UI_L(46),user_text);
    lv_obj_t *options=dropdown(scratch,UI_L(311),420,0,350,2,NULL,0);
    unsigned events=lv_obj_get_event_count(owned);
    assert(!strcmp(lv_label_get_text(owned),"设置"));
    preview_language_save_fail=true;locale_test_select(1);
    assert(!ui_locale_english()&&preview_display_language==0&&lv_dropdown_get_selected(display_language_selector)==0);
    assert(!strcmp(lv_label_get_text(owned),"设置"));
    preview_language_save_fail=false;locale_test_select(1);
    assert(ui_locale_english()&&preview_display_language==1);
    assert(!strcmp(lv_label_get_text(owned),"Settings"));
    assert(!strcmp(lv_label_get_text(original),user_text));
    char expected[200];snprintf(expected,sizeof(expected),"Project · %s",user_text);
    assert(!strcmp(lv_label_get_text(formatted),expected));
    assert(lv_dropdown_get_selected(options)==2&&!strcmp(lv_dropdown_get_options(options),"Automatic\nUSB only\nWi-Fi only\nBluetooth only"));
    lv_obj_t *input=lv_textarea_create(scratch);lv_textarea_set_text(input,"原始草稿 / draft");lv_textarea_set_cursor_pos(input,3);
    int cursor=lv_textarea_get_cursor_pos(input);
    size_t stable=locale_binding_bytes;
    for(int i=0;i<200;i++)locale_test_select(i%2);
    locale_test_select(1);
    assert(lv_obj_get_event_count(owned)==events&&locale_binding_bytes==stable);
    assert(!strcmp(lv_textarea_get_text(input),"原始草稿 / draft")&&lv_textarea_get_cursor_pos(input)==cursor);
    assert(!memcmp(&prefs,&before,sizeof(before))&&!memcmp(&preview_config,&device_before,sizeof(device_before)));
    assert(preview_preferences_saves==pref_saves&&preview_ota_starts==ota_starts&&preview_flash_starts==flash_starts);
    lv_obj_delete(scratch);assert(locale_binding_bytes<stable);
    locale_cache_compare();
    int previous_page=current_page;int64_t previous_alert_until=alert_until;bool previous_health=health_banner_active;
    health_banner_active=false;alert_until=esp_timer_get_time()/1000+1000;int banner_width=lv_obj_get_width(banner);lv_obj_set_width(banner,120);ui_text(banner,UI_L(588));lv_obj_update_layout(banner);assert(locale_has_resource(banner,588));
    codex_notice_open(NULL);assert(current_page==12);lv_obj_set_width(banner,banner_width);page(previous_page);alert_until=previous_alert_until;health_banner_active=previous_health;
    puts("TAB5_LANGUAGE_BIRTHDAY_ACTION_OK English_notice_opens_same_calendar");
    page(9);settings_select(1);lv_obj_scroll_to_y(settings_scroll,0,LV_ANIM_OFF);capture("language-en-display-top");
    lv_obj_scroll_to_y(settings_scroll,300,LV_ANIM_OFF);capture("language-en-display-language");
    saver_style=UI_SAVER_COUNTDOWN;date_settings_refresh();lv_obj_scroll_to_y(settings_scroll,400,LV_ANIM_OFF);capture("language-en-countdown-row");
    for(int i=0;i<6;i++){settings_select(i);char name[64];snprintf(name,sizeof(name),"language-en-settings-%d",i);capture(name);}
    page(12);calendar_set_today(2026,12,8);calendar_render();capture("language-en-calendar");
    page(2);capture("language-en-weather-empty");
    cJSON *saved_snapshot=shown;
    shown=cJSON_Parse("{\"epochUtc\":1796731200,\"utcOffsetSeconds\":28800,\"weather\":{\"city\":\"北京\",\"condition\":\"晴\",\"weatherCode\":0,\"temperature\":23,\"humidity\":57,\"high\":26,\"low\":15,\"source\":\"open-meteo\",\"daily\":[{\"date\":\"2026-12-09\",\"condition\":\"多云\",\"low\":15,\"high\":26,\"rainProbability\":4}]}}");
    char *weather_before=cJSON_PrintUnformatted(shown);render();weather_forecast_render(item(shown,"weather"));
    assert(!strcmp(lv_label_get_text(weather_condition),"Clear")&&weather_icon_type==1);
    locale_test_select(0);assert(!strcmp(lv_label_get_text(weather_condition),"晴")&&weather_icon_type==1);
    locale_test_select(1);assert(!strcmp(lv_label_get_text(weather_condition),"Clear")&&weather_icon_type==1);
    assert(!strcmp(lv_label_get_text(day_condition[0]),"Partly cloudy"));
    char *weather_after=cJSON_PrintUnformatted(shown);assert(!strcmp(weather_before,weather_after));free(weather_before);free(weather_after);
    capture("language-en-weather-current");
    lv_obj_send_event(weather_nav[2],LV_EVENT_CLICKED,NULL);capture("language-en-weather-forecast");
    cJSON_Delete(shown);shown=saved_snapshot;

    page(4);health_open=true;health_render();capture("language-en-health");health_open=false;
    struct tm local={.tm_year=126,.tm_mon=11,.tm_mday=8,.tm_hour=18,.tm_min=36,.tm_sec=12};
    saver_style=4;saver_enter(false);monthly_update(&local);capture("language-en-monthly");saver_leave();
    char lunar[48],term[96];const char *lunar_value="旧值",*term_value="旧节气";
    locale_clock_calendar(2026,12,8,&lunar_value,&term_value,lunar,sizeof(lunar),term,sizeof(term));
    assert(!strncmp(lunar_value,"Lunar ",6));assert(strcmp(term_value,"旧节气"));
    assert(!strcmp(lunar_value,"Lunar 10-30"));
    locale_clock_calendar(2026,12,9,&lunar_value,&term_value,lunar,sizeof(lunar),term,sizeof(term));
    assert(!strcmp(lunar_value,"Lunar 11-1"));puts("TAB5_LANGUAGE_OFFLINE_DATE_OK midnight_lunar_month_rollover_same_calendar_math");
    cJSON *weather=cJSON_Parse("{\"city\":\"北京\",\"condition\":\"原始天气\",\"weatherCode\":95}");
    char *snapshot=cJSON_PrintUnformatted(weather);assert(!strcmp(locale_weather_condition(weather),"Thunderstorm"));
    char *after=cJSON_PrintUnformatted(weather);assert(!strcmp(snapshot,after));free(snapshot);free(after);cJSON_Delete(weather);
    page(9);settings_select(1);locale_test_select(0);lv_obj_scroll_to_y(settings_scroll,400,LV_ANIM_OFF);capture("language-zh-restored");
    locale_cache_compare();
    assert(!ui_locale_english()&&preview_display_language==0);
    for(int n=0;n<4;n++){lv_obj_t *l=lv_obj_get_child(workbench_nav[n],0);ui_locale_binding *b=locale_binding(l,false);printf("NAV n=%d text=%s id=%u kind=%u\n",n,lv_label_get_text(l),b?b->id:65535,b?b->kind:0);}
    assert(!memcmp(&prefs,&before,sizeof(before))); // all language work leaves cycle/order untouched
    printf("TAB5_LANGUAGE_UI_OK switch_attempts=206 resources=%d catalog_psram=%zu binding_psram=%zu user_text_preserved=1 indices_preserved=1 no_control_actions=1\n",1110,ui_locale_memory_bytes(),locale_binding_bytes);
}

static void locale_cold_probe(void) {
    assert(ui_locale_available()&&ui_locale_english()&&preview_display_language==1);
    assert(lv_dropdown_get_selected(display_language_selector)==1);
    assert(!strcmp(lv_label_get_text(lv_obj_get_child(workbench_nav[0],0)),"Overview"));
    page(9);settings_select(1);lv_obj_scroll_to_y(settings_scroll,300,LV_ANIM_OFF);capture("language-en-cold-start");
    screen_orientation_apply(2);capture("language-en-orientation-180");screen_orientation_apply(0);
    printf("TAB5_LANGUAGE_COLD_UI_OK persisted_en=1 selector=1 rotation_0_180=1 no_device_io=1\n");
}
