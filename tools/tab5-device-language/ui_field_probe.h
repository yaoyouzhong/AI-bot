#pragma once
static unsigned field_fit_failures;
static void field_fits(lv_obj_t *o) {
    lv_obj_update_layout(o);
    const char *s=lv_label_get_text(o);const lv_font_t *f=lv_obj_get_style_text_font(o,0);
    int pixels=lv_text_get_width(s,strlen(s),f,lv_obj_get_style_text_letter_space(o,0));
    printf("FIELD_TEXT %s width=%d available=%d font=%u\n",s,pixels,(int)lv_obj_get_width(o),(unsigned)f->line_height);
    if(pixels>lv_obj_get_width(o)||strstr(s,"..."))field_fit_failures++;
}
static lv_obj_t *field_resource(lv_obj_t *parent,unsigned id) {
    for(unsigned i=0;i<lv_obj_get_child_count(parent);i++){lv_obj_t *o=lv_obj_get_child(parent,i);if(locale_has_resource(o,id))return o;}
    assert(!"missing field resource");return NULL;
}
static void locale_field_probe(void) {
    assert(ui_locale_available());unsigned controls=preview_computer_commands;
    ui_preferences before=prefs;locale_test_select(1);
    shown=cJSON_Parse("{\"epochUtc\":1796817600,\"utcOffsetSeconds\":28800,\"connectionHealth\":{\"computerControlVersion\":1},\"weather\":{\"city\":\"北京\",\"condition\":\"晴\",\"weatherCode\":0,\"temperature\":23,\"humidity\":57,\"high\":26,\"low\":15}}");assert(shown);
    cJSON *calendar=cJSON_AddObjectToObject(shown,"calendar"),*detail=cJSON_AddObjectToObject(calendar,"detail");
    cJSON *terms=cJSON_AddArrayToObject(detail,"terms"),*term_year=cJSON_CreateObject();cJSON_AddItemToArray(terms,term_year);cJSON_AddNumberToObject(term_year,"year",2026);
    const int term_dates[]={105,120,204,218,305,320,405,420,505,521,605,621,707,723,807,823,907,923,1008,1023,1107,1122,1207,1222};cJSON_AddItemToObject(term_year,"dates",cJSON_CreateIntArray(term_dates,24));
    cJSON *years=cJSON_AddArrayToObject(detail,"holidayYears"),*holidays_year=cJSON_CreateObject();cJSON_AddItemToArray(years,holidays_year);cJSON_AddNumberToObject(holidays_year,"year",2027);cJSON *holidays=cJSON_AddArrayToObject(holidays_year,"holidays"),*holiday=cJSON_CreateObject();cJSON_AddItemToArray(holidays,holiday);cJSON_AddNumberToObject(holiday,"start",101);cJSON_AddNumberToObject(holiday,"end",103);cJSON_AddStringToObject(holiday,"name","New Year");
    char *original=cJSON_PrintUnformatted(shown);page(0);render();
    for(int i=138;i<=144;i++){ui_text(home_weekday,UI_L(i));field_fits(home_weekday);}
    lv_obj_set_width(model_state[1],HOME_COMPANION_STATUS_WIDTH);
    for(int i=0;i<9;i++){ui_text(model_state[1],UI_L(1101+i));field_fits(model_state[1]);}
    lv_obj_t *weather=lv_obj_get_parent(home_temperature.reading);
    field_fits(field_resource(weather,700));field_fits(field_resource(weather,701));
    ui_text(home_weekday,UI_L(141));ui_text(model_state[1],UI_L(1109));capture("field-overview-en");
    page(12);calendar_set_today(2026,12,9);calendar_render();field_fits(calendar_weekday_label);
    capture("field-calendar-en");
    for(int i=0;i<24;i++){ui_text(calendar_notes[0],ui_locale_owned(calendar_terms[i]));ui_text_font(calendar_notes[0],&tab5_font_24,0);field_fits(calendar_notes[0]);}
    ui_text(calendar_marks[0],UI_L(572));ui_text_font(calendar_marks[0],&tab5_font_24,0);field_fits(calendar_marks[0]);
    calendar_render();
    lv_obj_t *heading=field_resource(quick_layer,873);field_fits(heading);assert(lv_obj_get_y(heading)+lv_obj_get_height(heading)<86);
    visible(quick_layer,true);capture("field-codex-access-en");visible(quick_layer,false);
    lv_obj_t *scratch=shape(lv_screen_active(),32,150,500,260,0x293236,0);
    const char *ids[]={"unknown","claude.terminal","multiple","claude.background","custom"};const char *kinds[]={"unknown","terminal","unknown","harness","terminal"};const char *labels[]={"来源未知","原生终端","多端打开","后台会话","原生终端"};
    const char *expect[]={"Unknown source","Terminal","Multiple apps","Background","原生终端"};
    for(int i=0;i<5;i++) {
        cJSON *task=cJSON_CreateObject(),*source=cJSON_AddObjectToObject(task,"source");cJSON_AddStringToObject(source,"id",ids[i]);cJSON_AddStringToObject(source,"kind",kinds[i]);cJSON_AddStringToObject(source,"label",labels[i]);char *raw=cJSON_PrintUnformatted(task);
        lv_obj_t *badge=session_source_create(scratch);session_source_pos(badge,12,10+i*44);session_source_update(badge,task);lv_obj_t *caption=lv_obj_get_child(badge,0);printf("SOURCE_BADGE id=%s actual=%s expected=%s\n",ids[i],lv_label_get_text(caption),expect[i]);assert(!strcmp(lv_label_get_text(caption),expect[i]));field_fits(caption);
        char *after=cJSON_PrintUnformatted(task);assert(!strcmp(raw,after));free(raw);free(after);cJSON_Delete(task);
    }
    capture("field-source-badges-en");lv_obj_delete(scratch);
    preview_usb_connected=true;last_received=esp_timer_get_time()/1000;preview_computer.ready=true;preview_computer.updated=last_received;snprintf(preview_computer.message,sizeof(preview_computer.message),"电脑已连接");page(14);computer_refresh();assert(strstr(lv_label_get_text(computer_status),"Computer connected"));assert(!strcmp(preview_computer.message,"电脑已连接"));capture("field-computer-en");
    preview_tf_state=1;tf_cache_enabled=true;preview_gallery_storage_enabled=true;preview_gallery_storage_complete=true;page(9);settings_select(SETTINGS_STORAGE);tf_storage_refresh();assert(lv_obj_is_visible(tf_storage_value));assert(!strcmp(lv_label_get_text(tf_storage_value),"Saved · Paintings 366 · Calligraphy 366"));field_fits(tf_storage_value);capture("field-storage-en");
    settings_select(3);lv_obj_t *version_label=field_resource(settings_panels[3],350);field_fits(version_label);assert(lv_obj_is_visible(version_label));
    lv_obj_t *version_value=NULL;for(unsigned n=0;n<lv_obj_get_child_count(settings_panels[3]);n++){lv_obj_t *child=lv_obj_get_child(settings_panels[3],n);if(lv_obj_check_type(child,&lv_label_class)&&strstr(lv_label_get_text(child),"0.2.327-ui"))version_value=child;}assert(version_value);field_fits(version_value);assert(strstr(lv_label_get_text(version_value),"R3"));capture("field-firmware-en");settings_select(SETTINGS_STORAGE);
    char *after=cJSON_PrintUnformatted(shown);assert(!strcmp(original,after));free(original);free(after);
    locale_test_select(0);tf_storage_refresh();assert(strstr(lv_label_get_text(tf_storage_value),"保存完成"));capture("field-storage-zh");page(12);calendar_render();capture("field-calendar-zh");
    assert(field_fit_failures==0);
    assert(preview_computer_commands==controls&&!memcmp(&prefs,&before,sizeof(before)));
    puts("TAB5_FIELD_FIX_OK weekday_states_metrics_calendar_terms_marks_quick_heading_owned_source_badges_computer_storage_firmware_version_raw_city_and_custom_labels_preserved_zero_controls");
}
