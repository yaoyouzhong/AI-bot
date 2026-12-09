#pragma once
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <time.h>

// Device-owned presentation only. Never use translated text as a protocol ID.
namespace DisplayLanguage {
enum class Language : uint8_t { Chinese, English };
inline const char* name(Language value) { return value == Language::English ? "en" : "zh-CN"; }
inline bool parse(const char* text, Language& value) {
  if (!text) return false;
  if (!strcmp(text, "en")) { value = Language::English; return true; }
  if (!strcmp(text, "zh-CN")) { value = Language::Chinese; return true; }
  return false;
}
template<class Persist,class Invalidate> bool change(Language& current,const char* requested,Persist persist,Invalidate invalidate) {
  Language next;
  if (!parse(requested,next)) return false;
  if (next == current) return true;
  if (!persist(name(next))) return false;
  current = next;invalidate();return true;
}
inline const char* weekday(int day) {
  static const char* const names[] = {"Sun","Mon","Tue","Wed","Thu","Fri","Sat"};
  return day >= 0 && day < 7 ? names[day] : "---";
}
inline const char* condition(int code) {
  if (code == 0) return "Clear";
  if (code == 1) return "Mostly clear";
  if (code == 2) return "Partly cloudy";
  if (code == 3) return "Overcast";
  if (code == 45 || code == 48) return "Fog";
  if (code == 51 || code == 53 || code == 55) return "Drizzle";
  if (code == 56 || code == 57) return "Freezing drizzle";
  if (code == 61 || code == 63 || code == 65) return "Rain";
  if (code == 66 || code == 67) return "Freezing rain";
  if (code == 71 || code == 73 || code == 75 || code == 77) return "Snow";
  if (code == 80 || code == 81 || code == 82) return "Rain showers";
  if (code == 85 || code == 86) return "Snow showers";
  if (code == 95 || code == 96 || code == 99) return "Thunderstorm";
  return "Unknown";
}
inline void date(char* out, size_t size, const tm* parts) {
  if (!parts) { snprintf(out,size,"Date unavailable"); return; }
  snprintf(out,size,"%s %04d-%02d-%02d",weekday(parts->tm_wday),parts->tm_year+1900,parts->tm_mon+1,parts->tm_mday);
}
inline void lunar(char* out, size_t size, int month, int day, bool leap) {
  if (month < 1 || month > 12 || day < 1 || day > 30) { if (size) out[0]=0; return; }
  snprintf(out,size,"Lunar %s%02d-%02d",leap?"leap ":"",month,day);
}
// These templates are shared by firmware and the native framebuffer fixture.
// Use existing TFT fonts 1/2 and line-sized values, never a screen-sized sprite.
template<class Display> void weatherAir(Display& display,int code,int aqi,bool stale) {
  display.fillRect(136,2,100,48,0);
  display.setTextColor(0xC618,0);
  char value[20];
  if (aqi < 0) snprintf(value,sizeof(value),"AQI --");
  else snprintf(value,sizeof(value),"AQI %d",aqi);
  display.drawString(value,136,2,display.textWidth(value,2)<=100 ? 2 : 1);
  display.drawString(stale ? "Cached" : "",136,22,1);
  display.drawString(condition(code),136,36,1);
}
template<class Display> void weatherDate(Display& display,const tm* parts) {
  display.fillRect(14,117,190,30,0);
  display.setTextColor(0xC618,0);
  char value[32];date(value,sizeof(value),parts);
  display.drawString(value,14,120,2);
}
template<class Display> void saverWeekday(Display& display,int day,int x,int y) {
  display.setTextColor(0xFFE0,0);
  display.drawString(weekday(day),x,y,4);
}
template<class Display> void saverLunar(Display& display,int month,int day,bool leap,int center,int y) {
  char value[24];lunar(value,sizeof(value),month,day,leap);
  display.setTextColor(0xC618,0);
  display.drawString(value,center-display.textWidth(value,2)/2,y,2);
}

}
