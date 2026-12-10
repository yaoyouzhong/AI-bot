/* Focused actual overview/saver entry, independent of the old layout assertion. */
static void capacity_codex_preview(void) {
    assert(codex_companion_asset_available());
    cJSON_Delete(shown);shown=cJSON_Parse("{\"codex\":{\"state\":\"working\"},\"codexTasks\":{\"overviewTask\":{\"id\":\"11111111-1111-1111-1111-111111111111\",\"title\":\"Codex 萌宠状态与屏保动作设计\",\"folder\":\"AI-bot\",\"state\":\"working\",\"companionState\":\"working\",\"turnId\":\"turn-one\"},\"tasks\":[]}}");assert(shown);
    cJSON *task=item(item(shown,"codexTasks"),"overviewTask");
    cJSON_AddItemToArray(item(item(shown,"codexTasks"),"tasks"),cJSON_Duplicate(task,true));
    last_link=LINK_USB;last_received=preview_now_us/1000;offline_since=-1;
    page(0);render_home_task();companion_tick(preview_now_us/1000,true,false);
    assert(!lv_obj_has_flag(home_companion,LV_OBJ_FLAG_HIDDEN));
    assert(lv_image_get_src(home_companion)==lv_image_get_src(companion_saver_image));
    uint8_t *allocation=companion_pixels;assert(allocation);
    for(unsigned state=0;state<=CODEX_COMPANION_UNKNOWN;state++) {
        codex_companion_value value={.state=(codex_companion_state)state};strcpy(value.task,"11111111-1111-1111-1111-111111111111");strcpy(value.turn,"turn-one");
        companion_set_value(value,1000);companion_tick(1250,true,false);
        ui_text(model_state[1],codex_companion_label(value.state));tint(model_state[1],companion_color(value.state));
        char name[80];snprintf(name,sizeof(name),"capacity-codex-overview-%u",state);capture(name);
        saver_style=UI_SAVER_CODEX;saver_enter(false);companion_tick(1250,false,true);
        struct tm local={.tm_hour=10,.tm_min=15};companion_saver_time(&local);
        assert(!lv_obj_has_flag(companion_saver_layer,LV_OBJ_FLAG_HIDDEN));
        assert(!lv_obj_has_flag(companion_saver_image,LV_OBJ_FLAG_HIDDEN)&&lv_obj_has_flag(companion_saver_fallback,LV_OBJ_FLAG_HIDDEN));
        assert(companion_animation.value.state==value.state&&companion_pixels==allocation);
        snprintf(name,sizeof(name),"capacity-codex-saver-%u",state);capture(name);saver_leave();
    }
    puts("CAPACITY_CODEX_OVERVIEW_SAVER_OK nine states, shared pixel allocation, real overview and screensaver objects");
}
