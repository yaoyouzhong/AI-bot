{
    const char *mode = getenv("FILM");
    cJSON_DeleteItemFromObject(item(date, "detail"), "birthdays");
    cJSON *weekly = cJSON_GetArrayItem(details, 1);
    cJSON_DeleteItemFromObject(weekly, "stale");
    cJSON_DeleteItemFromObject(cJSON_GetArrayItem(details, 5), "stale");
    cJSON_DeleteItemFromObject(cJSON_GetArrayItem(details, 6), "stale");
    cJSON_ReplaceItemInObject(weekly, "weekly", cJSON_CreateNumber(88));
    cJSON_AddNumberToObject(weekly, "weeklyResetEpoch", num(shown, "epochUtc") + 482400);
    cJSON_AddNumberToObject(weekly, "weeklyWindowSeconds", 604800);
    cJSON_ReplaceItemInObject(weekly, "weeklyReset", cJSON_CreateString("12-03 01:13"));
    cJSON_ReplaceItemInObject(
        weekly, "creditExpiries",
        cJSON_Parse("[\"2026-12-04 11:26\",\"2026-12-05 13:38\",\"2026-12-23 00:27\"]"));
    cJSON *tasks = item(shown, "codexTasks");
    cJSON *task = cJSON_GetArrayItem(item(tasks, "tasks"), 0);
    cJSON_ReplaceItemInObject(task, "folder", cJSON_CreateString("AI-bot"));
    cJSON_ReplaceItemInObject(cJSON_GetArrayItem(item(tasks, "projects"), 0), "name",
                              cJSON_CreateString("AI-bot"));
    cJSON_ReplaceItemInObject(task, "title", cJSON_CreateString("整理本周的项目进展"));
    cJSON_AddStringToObject(task, "state", "working");
    cJSON_AddItemToObject(tasks, "overviewTask", cJSON_Duplicate(task, true));
    cJSON_ReplaceItemInObject(item(shown, "codex"), "state", cJSON_CreateString("working"));
    cJSON_ReplaceItemInObject(item(shown, "claude"), "state", cJSON_CreateString("idle"));
    last_link = LINK_USB;
    offline_since = -1;
    last_received = esp_timer_get_time() / 1000;
    cJSON_AddItemToObject(
        item(shown, "quotas"), "antigravity",
        cJSON_Parse(
            "{\"source\":\"agy_usage\",\"status\":\"ok\",\"stale\":false,\"groups\":[{\"id\":\"gemini\",\"windows\":[{\"durationSeconds\":18000,\"remainingPercent\":95,\"resetAt\":\"2026-11-27T04:13:00Z\"},{\"durationSeconds\":604800,\"remainingPercent\":99,\"resetAt\":\"2026-11-28T03:13:00Z\"}]},{\"id\":\"claude_gpt\",\"windows\":[{\"durationSeconds\":18000,\"remainingPercent\":75,\"resetAt\":\"2026-11-27T04:13:00Z\"},{\"durationSeconds\":604800,\"remainingPercent\":48,\"resetAt\":\"2026-11-28T03:13:00Z\"}]}]}"));
    home_models = (1u << 1) | (1u << 11) | (1u << 5);
    cJSON_ReplaceItemInObject(
        item(shown, "stocks"), "quotes",
        cJSON_Parse(
            "[{\"symbol\":\"usAAPL\",\"name\":\"苹果\",\"code\":\"AAPL\",\"price\":\"230.16\",\"changePercent\":\"+0.85%\"},{\"symbol\":\"hkHSI\",\"name\":\"恒生指数\",\"code\":\"HSI\",\"price\":\"24123.50\",\"changePercent\":\"-1.26%\"},{\"symbol\":\"sh000001\",\"name\":\"上证指数\",\"code\":\"000001\",\"price\":\"3280.16\",\"changePercent\":\"+0.85%\"},{\"symbol\":\"usMSFT\",\"name\":\"微软\",\"code\":\"MSFT\",\"price\":\"425.60\",\"changePercent\":\"-0.58%\"},{\"symbol\":\"hk00700\",\"name\":\"腾讯控股\",\"code\":\"00700\",\"price\":\"455.80\",\"changePercent\":\"+0.66%\"},{\"symbol\":\"sh600519\",\"name\":\"贵州茅台\",\"code\":\"600519\",\"price\":\"1423.50\",\"changePercent\":\"-1.26%\"},{\"symbol\":\"usNVDA\",\"name\":\"英伟达\",\"code\":\"NVDA\",\"price\":\"182.34\",\"changePercent\":\"+1.05%\"},{\"symbol\":\"hk01810\",\"name\":\"小米集团\",\"code\":\"01810\",\"price\":\"38.20\",\"changePercent\":\"+1.45%\"},{\"symbol\":\"sz399001\",\"name\":\"深证成指\",\"code\":\"399001\",\"price\":\"11820.60\",\"changePercent\":\"+0.67%\"}]"));
    for (int i = 0; i < 7; i++) {
        char label[10];
        snprintf(label, sizeof label, "11-%02d", 21 + i);
        cJSON_ReplaceItemInObject(cJSON_GetArrayItem(item(item(shown, "quotaTrend"), "days"), i), "label",
                                  cJSON_CreateString(label));
    }
    render();
    clock_music(last_received, true);
    if (!strcmp(mode, "home")) {
        for (int f = 0; f < 6; f++) {
            char name[32];
            for (int second = 0; second < 7; second++) {
                clock_music(last_received + second * 1000, true);
                snprintf(name, sizeof name, "film-home-%d-%d", second, f);
                companion_tick(companion_animation.started_at + f * 120, true, false);
                capture(name);
            }
        }
        clock_music(last_received, true);
        page(1);
        selected_quota = 1;
        render_quota();
        capture("film-quota");
        selected_quota = 11;
        render_quota();
        capture("film-gemini");
        page(2);
        capture("film-weather");
        page(4);
        capture("film-system");
        page(3);
        capture("film-market");
        page(6);
        capture("film-pet");
        return 0;
    }
    if (!strcmp(mode, "control")) {
        if (!item(shown, "connectionHealth"))
            cJSON_AddObjectToObject(shown, "connectionHealth");
        cJSON_AddNumberToObject(item(shown, "connectionHealth"), "computerControlVersion", 1);
        preview_computer = (computer_remote_state){.ready = true,
                                                   .lock_known = true,
                                                   .volume_available = true,
                                                   .can_lock = true,
                                                   .media_available = true,
                                                   .can_play_pause = true,
                                                   .can_previous = true,
                                                   .can_next = true,
                                                   .playing = true,
                                                   .volume = 38,
                                                   .count = 2,
                                                   .updated = last_received,
                                                   .lock_updated = last_received};
        strcpy(preview_computer.launchers[0].name, "记事本");
        strcpy(preview_computer.launchers[0].id, "11111111-1111-4111-8111-111111111111");
        strcpy(preview_computer.launchers[1].name, "工作文件夹");
        strcpy(preview_computer.launchers[1].id, "22222222-2222-4222-8222-222222222222");
        preview_computer.launchers[1].folder = true;
        page(14);
        computer_refresh();
        capture("film-control");
        preview_computer.volume = 45;
        preview_computer.muted = true;
        computer_refresh();
        capture("film-mute");
        preview_computer.volume = 50;
        preview_computer.muted = false;
        preview_computer.locked = true;
        preview_computer.can_lock = false;
        computer_refresh();
        capture("film-lock");
        cJSON_ReplaceItemInObject(
            shown, "music",
            cJSON_Parse(
                "{\"title\":\"桌面之光 · 示例曲目\",\"artist\":\"AI-bot 演示\",\"album\":\"桌面音乐\",\"playing\":true,\"durationSeconds\":260,\"elapsedSeconds\":96,\"hasArtwork\":true}"));
        pictures[2] = (asset_image){
            .width = 336, .height = 336, .frames = 1, .delays = {1000}, .revision = 3, .crc = 3};
        FILE *file = fopen("cover.rgb", "rb");
        assert(file);
        pictures[2].pixels = malloc(336 * 336 * 2);
        assert(fread(pictures[2].pixels, 2, 336 * 336, file) == 336 * 336);
        fclose(file);
        last_received += 1000;
        last_frame[2] = -1;
        render();
        page(5);
        images_tick(0);
        for (int i = 0; i < 4; i++) {
            char name[32];
            snprintf(name, sizeof name, "film-music-%d", i);
            clock_music(last_received + 1000 * i, true);
            capture(name);
        }
        return 0;
    }
    if (!strcmp(mode, "agenda")) {
        preview_gallery_clock_valid = true;
        preview_gallery_clock_time =
            (struct tm){.tm_year = 126, .tm_mon = 10, .tm_mday = 27, .tm_hour = 14, .tm_min = 50};
        preview_agenda.ready = true;
        strcpy(preview_agenda.message, "已同步，可离线提醒");
        page(13);
        agenda_today = false;
        agenda_render();
        capture("film-empty");
        const char *titles[] = {"客户会议", "整理会议纪要", "发送项目周报"};
        for (unsigned n = 0; n < 3; n++) {
            agenda_item *a = &preview_agenda.document.items[n];
            snprintf(a->id, 33, "%032x", 100 + n);
            strcpy(a->title, titles[n]);
            a->due = agenda_civil_now() + 600 + n * 3600;
            a->end = a->due + 3600;
            a->lead = 10;
        }
        preview_agenda.document.count = 3;
        agenda_render();
        lv_obj_send_event(agenda_rows[0], LV_EVENT_CLICKED, NULL);
        capture("film-agenda");
        preview_agenda_notice = true;
        agenda_ui_next = 0;
        agenda_tick(esp_timer_get_time() / 1000 + 1000);
        assert(lv_obj_is_visible(agenda_popup));
        capture("film-popup");
        return 0;
    }
    if (!strcmp(mode, "chat") || !strcmp(mode, "photo")) {
        bool photo = !strcmp(mode, "photo");
        if (photo)
            cJSON_ReplaceItemInObject(task, "title", cJSON_CreateString("分析桌宠的配色"));
        page(8);
        codex_select_task("01a0cc69-2782-7650-9903-303578a0296e");
        codex_load_waiting = codex_reading = codex_syncing = codex_nav_pending = false;
        cJSON *answers = cJSON_AddObjectToObject(tasks, "responses");
        cJSON_AddStringToObject(
            answers, codex_selected,
            "本周完成了三项更新，周报草稿已整理好。\n\n1. 新增中文九键和英文输入。\n2. 输入时可以查看最新回复。\n3. 整理了设备连接说明。");
        cJSON *view = cJSON_AddObjectToObject(tasks, "replyView");
        cJSON_AddStringToObject(view, "taskId", codex_selected);
        cJSON_AddStringToObject(view, "turnId", "11111111-2222-4333-8444-555555555555");
        cJSON_AddTrueToObject(view, "hasText");
        cJSON_AddNumberToObject(view, "pageCount", 1);
        cJSON_AddNumberToObject(view, "page", 0);
        cJSON_AddStringToObject(view, "state", "inProgress");
        cJSON_AddStringToObject(item(tasks, "receipts"), codex_selected, "运行中");
        render_codex();
        if (photo) {
            codex_draft *d = codex_draft_for(codex_selected, true);
            assert(d);
            codex_uuid(d->images[0]);
            d->thumbnails[0] = codex_alloc(96 * 54 * 2);
            FILE *file = fopen("photo.rgb", "rb");
            assert(file);
            assert(fread(d->thumbnails[0], 2, 96 * 54, file) == 96 * 54);
            fclose(file);
            codex_set_text("请分析这张照片的配色。");
            codex_keyboard_done(NULL);
            codex_images_refresh();
            capture("film-photo");
            return 0;
        }
        int sends = preview_submit_count;
        capture("film-session");
        lv_obj_send_event(codex_reply_button, LV_EVENT_CLICKED, NULL);
        codex_reading = codex_nav_pending = false;
        render_codex();
        capture("film-progress");
        visible(codex_reply_overlay, false);
        render_codex();
        lv_obj_send_event(codex_input, LV_EVENT_CLICKED, NULL);
        capture("film-start");
        type_spelling("ni");
        capture("film-ni");
        type_spelling("hao");
        capture("film-nihao");
        choose_word("你好");
        capture("film-greeting");
        assert(press_text(codex_keyboard, " "));
        assert(press_text(codex_keyboard, "中英"));
        capture("film-switch");
        type_spelling("hel");
        capture("film-hel");
        choose_word("hello");
        capture("film-hello");
        assert(!strcmp(lv_textarea_get_text(codex_input), "你好 hello") && sends == preview_submit_count);
        return 0;
    }
    return 2;
}
