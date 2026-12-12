#include <cassert>
#include <climits>
#include <fstream>
#include <string>
#include <vector>
#include "../include/DisplayLanguage.h"
#include "../include/LunarCalendar.h"
#include "native_tft_frame.h"

int main(int argc,char** argv) {
  assert(argc==2);std::string output=argv[1];
  using namespace DisplayLanguage;
  Language selected=Language::Chinese;
  int writes=0,invalidations=0;std::string persisted;
  auto persist=[&](const char* value){++writes;persisted=value;return true;};
  auto invalidate=[&]{++invalidations;};
  for(const char* invalid:{"","EN","fr","en\n","zh","{0}","ui_language"})
    assert(!change(selected,invalid,persist,invalidate));
  assert(!change(selected,nullptr,persist,invalidate));
  assert(writes==0 && invalidations==0);
  assert(change(selected,"zh-CN",persist,invalidate) && writes==0);
  assert(!change(selected,"en",[](const char*){return false;},invalidate));
  assert(selected==Language::Chinese && invalidations==0);
  assert(change(selected,"en",persist,invalidate) && writes==1 && invalidations==1 && persisted=="en");
  Language reloaded=Language::Chinese;assert(parse(persisted.c_str(),reloaded) && reloaded==selected);
  assert(change(selected,"en",persist,invalidate) && writes==1);
  assert(change(selected,"zh-CN",persist,invalidate) && writes==2 && invalidations==2);
  assert(!strcmp(condition(-1),"Unknown") && !strcmp(condition(100),"Unknown"));
  assert(!strcmp(condition(67),"Freezing rain"));
  Frame air;
  for(int code=-1;code<=100;++code)for(int aqi:{-1,0,50,100,301,10000,INT_MAX})for(bool stale:{false,true}) {
    DisplayLanguage::weatherAir(air,code,aqi,stale);
    assert(air.left>=136 && air.top>=2 && air.right<=236 && air.bottom<=50);
  }
  // Midnight/date rollover including negative offsets and leap day.
  char value[32];
  for(int64_t epoch:{1796687999LL,1796688000LL,1709251199LL,1709251200LL})
    for(int offset:{-50400,-18000,0,28800,50400}) {
      time_t local=epoch+offset;tm parts{};gmtime_r(&local,&parts);
      Frame frame;weatherDate(frame,&parts);assert(frame.right<=204 && frame.bottom<=147);
    }
  time_t midnight=1796774400;tm parts{};gmtime_r(&midnight,&parts);
  date(value,sizeof(value),&parts);assert(!strcmp(value,"Wed 2026-12-09"));
  Frame frame;weatherAir(frame,57,142,true);weatherDate(frame,&parts);frame.save(output+"/weather-english.ppm");
  Frame unknown;weatherAir(unknown,-1,-1,true);weatherDate(unknown,nullptr);unknown.save(output+"/weather-unknown.ppm");
  date(value,sizeof(value),nullptr);assert(!strcmp(value,"Date unavailable"));
  for(int year=2024;year<=2028;++year)for(int month=1;month<=12;++month) {
    auto converted=LunarCalendar::convert(year,month,1);assert(converted.month>0);
    for(bool leap:{false,true}) {
      Frame saver;saverWeekday(saver,month%7,130,112);
      saverLunar(saver,converted.month,converted.day,leap,120,146);
      assert(saver.bottom<=172);
    }
  }
  Frame saver;saverWeekday(saver,2,130,112);saverLunar(saver,10,30,true,120,146);saver.save(output+"/saver-english-calendar.ppm");
  lunar(value,sizeof(value),0,0,false);assert(value[0]==0);
  puts("DISPLAY_LANGUAGE_OK persistence/failure/idempotence, 1428 weather cases, midnight/timezones, lunar, exact-font bounds and PPM renders");
}
