#pragma once
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include "ui_locale_keys.h"
#define UI_L(n) ui_locale_text(n)
#define UI_LOCALE_NONE 65535u
bool ui_locale_init(void);
bool ui_locale_available(void);
bool ui_locale_english(void);
bool ui_locale_select(int language);
const char *ui_locale_text(unsigned id);
const char *ui_locale_language_text(unsigned id,int language);
unsigned ui_locale_id(const char *owned_pointer);
const char *ui_locale_owned(const char *owned_pointer);
size_t ui_locale_memory_bytes(void);

typedef struct {const char *pointer;uint16_t id;} ui_locale_pointer;
typedef struct {char *english;ui_locale_pointer *pointers;bool selected_english;} ui_locale_state;
// Owned by the UI's existing PSRAM workspace; this module adds no static SRAM.
ui_locale_state *ui_locale_state_get(void);
const char *ui_locale_original(const char *owned_pointer);
