if (i == 5) {
    for (int offset = 0; offset < 3; offset++) {
        sample.tm_sec = 42 + offset;
        ui_text(clock_seconds, offset == 0 ? ":42" : offset == 1 ? ":43" : ":44");
        ui_text(clock_label, offset == 0 ? "10:08:42" : offset == 1 ? "10:08:43" : "10:08:44");
        analog_update(&sample, 500);
        snprintf(name, sizeof name, "film-clock-%d", offset);
        capture(name);
    }
    sample.tm_sec = 42;
    ui_text(clock_seconds, ":42");
    ui_text(clock_label, "10:08:42");
    analog_update(&sample, 500);
}
