cmake_minimum_required(VERSION 3.20)
project(tab5_host_preview_subset C)
set(CMAKE_C_STANDARD 11)
set(ROOT "${TAB5_SOURCE_ROOT}")
set(LVGL "${TAB5_LVGL_ROOT}")
set(IDF "${TAB5_IDF_ROOT}")
if(NOT EXISTS "${ROOT}/firmware/CMakeLists.txt" OR NOT EXISTS "${LVGL}/lvgl.h" OR NOT EXISTS "${IDF}/tools/cmake/project.cmake")
 message(FATAL_ERROR "Set TAB5_SOURCE_ROOT, TAB5_LVGL_ROOT and TAB5_IDF_ROOT to the real source roots")
endif()
set(TESTS "${ROOT}/tests/ui-preview")
if(TAB5_NATIVE_LVGL_LIBRARY)
 add_library(lvgl STATIC IMPORTED)
 set_target_properties(lvgl PROPERTIES IMPORTED_LOCATION "${TAB5_NATIVE_LVGL_LIBRARY}")
 target_include_directories(lvgl INTERFACE "${LVGL}" "${TESTS}")
 target_compile_definitions(lvgl INTERFACE LV_CONF_INCLUDE_SIMPLE LV_USE_STDLIB_STRING=LV_STDLIB_CLIB LV_DRAW_SW_SUPPORT_L8=0 LV_DRAW_SW_SUPPORT_AL88=0 LV_DRAW_SW_SUPPORT_I1=0)
else()
file(GLOB_RECURSE LV_SRC "${LVGL}/src/*.c")
add_library(lvgl STATIC ${LV_SRC})
set_source_files_properties("${LVGL}/src/draw/sw/lv_draw_sw_transform.c" PROPERTIES COMPILE_DEFINITIONS "lv_draw_sw_transform=tab5_lvgl_reference_transform")
target_sources(lvgl PRIVATE "${ROOT}/firmware/main/draw_orthogonal.c")
target_compile_definitions(lvgl PRIVATE TAB5_TRANSFORM_PREVIEW)
target_include_directories(lvgl PUBLIC "${LVGL}" "${TESTS}")
target_compile_definitions(lvgl PUBLIC LV_CONF_INCLUDE_SIMPLE LV_USE_STDLIB_STRING=LV_STDLIB_CLIB LV_DRAW_SW_SUPPORT_L8=0 LV_DRAW_SW_SUPPORT_AL88=0 LV_DRAW_SW_SUPPORT_I1=0)
endif()
add_executable(display-rotation-test "${TESTS}/rotation_test.c")
add_executable(ui-orientation-test "${TESTS}/ui_orientation_test.c")
add_executable(camera-compositor-test "${TESTS}/camera_compositor_test.c" "${ROOT}/firmware/main/camera_compositor.c")
target_include_directories(camera-compositor-test PRIVATE "${ROOT}/firmware/main")
enable_testing()
foreach(target display-rotation-test ui-orientation-test camera-compositor-test)
  target_link_libraries(${target} PRIVATE lvgl m)
  target_compile_options(${target} PRIVATE -UNDEBUG)
  add_test(NAME ${target} COMMAND ${target})
endforeach()

# Full offscreen renderer from the archived source, using the repository's
# existing POSIX-compatible pinyin and monotonic timing helpers.
set(MAIN "${ROOT}/firmware/main")
get_filename_component(HELPERS "${CMAKE_CURRENT_LIST_DIR}/../../tab5-preview-macos" ABSOLUTE)
set(UI_SHA_ROOT "${IDF}/components/mbedtls/mbedtls")
add_executable(ui-preview "${TESTS}/preview.c" "${MAIN}/tab5_vector_font.c"
  "${MAIN}/link_state.c" "${MAIN}/ui_locale.c" "${IDF}/components/json/cJSON/cJSON.c"
  "${UI_SHA_ROOT}/library/sha256.c" "${UI_SHA_ROOT}/library/platform_util.c"
  "${MAIN}/codex_companion.c" "${MAIN}/claude_companion.c"
  "${HELPERS}/native_pinyin.c" "${MAIN}/tab5_ime.c" "${MAIN}/tab5_pinyin_data.c"
  "${MAIN}/gallery_buffer.c" "${TESTS}/calendar_compare_regular_24.c" "${TESTS}/calendar_compare_running_26.c"
  "${MAIN}/tab5_digits_72.c" "${MAIN}/tab5_timer_digits_192.c"
  "${MAIN}/tab5_annual_digits_144.c" "${MAIN}/tab5_annual_text_26.c"
  "${MAIN}/tab5_calendar_month_48.c" "${MAIN}/tab5_calendar_verse_24.c"
  "${MAIN}/tab5_calendar_meta_18.c" "${MAIN}/tab5_calendar_brush_24.c"
  "${MAIN}/tab5_calendar_running_28.c" "${MAIN}/tab5_calendar_text_20.c"
  "${MAIN}/tab5_date_serif_data.c" "${MAIN}/tab5_saver_text_24.c"
  "${MAIN}/tab5_saver_text_30.c" "${MAIN}/agenda_core.c" "${MAIN}/wifi_profiles.c"
  "${MAIN}/reply_document.c" "${MAIN}/draw_cache.c")
target_include_directories(ui-preview PRIVATE "${MAIN}" "${IDF}/components/json/cJSON"
  "${UI_SHA_ROOT}/include" "${ROOT}/tests/pinyin/heap-stubs"
  "${IDF}/components/esp_rom/include" "${IDF}/components/esp_rom/esp32p4")
target_compile_definitions(ui-preview PRIVATE TAB5_VECTOR_UI_FONT=1 TAB5_LOCAL_ART=1
  MBEDTLS_CONFIG_FILE="${TESTS}/photo-crypto-stubs/photo-crypto-config.h")
if(EXISTS "${MAIN}/codex_pet_data.inc")
  target_compile_definitions(ui-preview PRIVATE TAB5_CODEX_PET_ASSET=1)
endif()
target_compile_options(ui-preview PRIVATE -UNDEBUG -include "${HELPERS}/native_timing.h")
target_link_libraries(ui-preview PRIVATE lvgl z m)
