#include <cassert>
#include <climits>
#include <fstream>
#include <string>
#include <vector>
#include "../include/DisplayLanguage.h"
#include "../include/LunarCalendar.h"
#define PROGMEM
#include <Fonts/Font16.h>
#include <Fonts/Font32rle.h>
namespace Glcd {
#include <Fonts/glcdfont.c>
}

// Native RGB565 framebuffer using the exact pinned TFT_eSPI glyph data.
// This tests changed production renderer templates, not an entire ESP emulator.
struct Frame {
  uint16_t pixels[240*240] = {};
  uint16_t color=0xFFFF;
  int left=240,top=240,right=0,bottom=0;
  void setTextColor(uint16_t fg,uint16_t) { color=fg; }
  void fillRect(int x,int y,int w,int h,uint16_t value) {
    assert(x>=0 && y>=0 && x+w<=240 && y+h<=240);
    for(int row=y;row<y+h;++row)for(int col=x;col<x+w;++col)pixels[row*240+col]=value;
  }
  int textWidth(const char* text,int f) {
    int result=0;
    for(const unsigned char* p=(const unsigned char*)text;*p;++p) {
      assert(*p>=32 && *p<=126);
      result+=f==1?6:f==2?widtbl_f16[*p-32]:widtbl_f32[*p-32];
    }
    return result;
  }
  void point(int x,int y) { assert(x>=0 && y>=0 && x<240 && y<240);pixels[y*240+x]=color; }
  void drawString(const char* text,int x,int y,int f) {
    const int height=f==1?8:f==2?16:26,width=textWidth(text,f);
    assert(x>=0 && y>=0 && x+width<=240 && y+height<=240);
    left=std::min(left,x);top=std::min(top,y);right=std::max(right,x+width);bottom=std::max(bottom,y+height);
    for(const unsigned char* p=(const unsigned char*)text;*p;++p) {
      int w=f==1?6:f==2?widtbl_f16[*p-32]:widtbl_f32[*p-32];
      if(f==1) {
        for(int col=0;col<5;++col)for(int row=0;row<8;++row)
          if(Glcd::font[*p*5+col]&(1<<row))point(x+col,y+row);
      } else if(f==2) {
        const auto* glyph=chrtbl_f16[*p-32];int stride=(w+6)/8;
        for(int row=0;row<16;++row)for(int col=0;col<std::min(w,stride*8);++col)
          if(glyph[row*stride+col/8]&(0x80>>(col%8)))point(x+col,y+row);
      } else {
        const auto* glyph=chrtbl_f32[*p-32];int count=0;
        while(count<w*26) { uint8_t run=*glyph++;int length=(run&127)+1;
          assert(count+length<=w*26);
          for(int i=0;i<length;++i,++count)if(run&128)point(x+count%w,y+count/w);
        }
      }
      x+=w;
    }
  }
  void save(const std::string& path) {
    std::ofstream out(path,std::ios::binary);out<<"P6\n240 240\n255\n";
    for(auto p:pixels) { char rgb[]={char(((p>>11)&31)*255/31),char(((p>>5)&63)*255/63),char((p&31)*255/31)};out.write(rgb,3); }
    assert(out.good());
  }
};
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
