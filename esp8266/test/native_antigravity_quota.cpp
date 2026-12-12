#include <cassert>
#include <string>
#include <vector>
#include <ArduinoJson.h>
#include "../src/AntigravityQuota.h"
#include "native_tft_frame.h"
using namespace AntigravityQuota;
static Snapshot parseData(const char* raw) {
  JsonDocument doc;
  const auto error=deserializeJson(doc,raw);assert(!error);
  return AntigravityQuota::parse(doc.as<JsonObjectConst>());
}
static Snapshot oneWindow(const std::string& window) {
  return parseData((std::string(R"({"source":"agy_usage","status":"ok","stale":false,"groups":[{"id":"gemini","windows":[)")+window+"]}]}").c_str());
}
int main(int argc,char** argv) {
  assert(argc==2);std::string output=argv[1];
  // No source, unknown source or status, wrong top-level shape and no quota.
  assert(!parseData("null").hasGroups() && !parseData("{}").hasGroups());
  assert(!parseData(R"({"source":"gemini_api","status":"ok","groups":[{"id":"gemini","windows":[]}]})").hasGroups());
  assert(!parseData(R"({"source":"agy_usage","status":"bogus","groups":[{"id":"gemini","windows":[]}]})").hasGroups());
  assert(parseData(R"({"source":"agy_usage","status":"ok","groups":{}})").status==Status::UnsupportedFormat);
  const char* synthetic=R"({"source":"agy_usage","status":"ok","stale":false,"groups":[{"id":"gemini","name":"ignored provider text","windows":[{"durationSeconds":18000,"remainingPercent":0,"resetAt":"2026-12-11T23:00:00Z"},{"durationSeconds":604800,"remainingPercent":83.5,"disabled":false,"resetAt":"2026-12-18T23:00:00+00:00"}]},{"id":"claude_gpt","windows":[{"durationSeconds":18000,"remainingCount":12003,"disabled":null,"resetAt":"2026-12-12T03:30:00Z"},{"durationSeconds":604800,"remainingPercent":90,"disabled":true}]},{"id":"gemini_argon","windows":[{"durationSeconds":18000,"remainingPercent":null,"remainingCount":null,"disabled":null},{"durationSeconds":604800,"remainingCount":830,"resetAt":"bogus"}]}]})";
  auto sample=parseData(synthetic);
  assert(sample.status==Status::Ok && sample.hasGroups() && !sample.stale);
  assert(sample.group[0].window[0].kind==Kind::Percent && sample.group[0].window[0].remaining==0);
  assert(sample.group[0].window[1].kind==Kind::Percent && sample.group[0].window[1].remaining==83.5);
  assert(sample.group[1].window[0].kind==Kind::Count && sample.group[1].window[0].remaining==12003);
  assert(sample.group[1].window[1].kind==Kind::Disabled && sample.group[1].window[1].reset==-1);
  assert(sample.group[2].window[0].kind==Kind::Unknown && sample.group[2].window[1].reset==-1);
  char buffer[24];formatRemaining(sample.group[0].window[0],buffer,sizeof(buffer));assert(!strcmp(buffer,"0%"));
  formatRemaining(sample.group[1].window[0],buffer,sizeof(buffer));assert(!strcmp(buffer,"12003#"));
  const auto now=static_cast<uint32_t>(quotaResetEpoch("2026-12-11T21:00:00Z"));
  assert(now>0 && sample.group[0].window[0].reset==quotaResetEpoch("2026-12-12T07:00:00+08:00"));
  assert(sample.group[0].window[0].reset==quotaResetEpoch("2026-12-11T18:00:00-05:00"));
  formatCountdown(countdownMinutes(sample.group[0].window[0],now),buffer,sizeof(buffer));assert(!strcmp(buffer,"2h 0m"));
  assert(countdownMinutes(sample.group[0].window[0],0)==-1);
  assert(countdownMinutes(sample.group[0].window[0],now+7200)==0);
  assert(countdownMinutes(sample.group[0].window[0],now+8000)==0);
  assert(countdownMinutes(sample.group[0].window[0],now+59)==120);
  assert(countdownMinutes(sample.group[0].window[0],now+60)==119);
  // Missing and null optional fields are equivalent. Wrong scalar types and
  // out-of-range values must not masquerade as 0%, a count, or a disabled flag.
  const char* invalid[]={R"({"durationSeconds":18000})",R"({"durationSeconds":18000,"remainingPercent":null})",
    R"({"durationSeconds":18000,"remainingPercent":"0"})",R"({"durationSeconds":18000,"remainingPercent":true})",
    R"({"durationSeconds":18000,"remainingPercent":100.01})",R"({"durationSeconds":18000,"remainingPercent":-1})",
    R"({"durationSeconds":18000,"remainingCount":-1})",R"({"durationSeconds":18000,"remainingCount":"1"})",
    R"({"durationSeconds":18000,"remainingCount":true})",R"({"durationSeconds":18000,"remainingPercent":0,"remainingCount":0})",
    R"({"durationSeconds":18000,"remainingCount":1,"disabled":"false"})",R"({"durationSeconds":100,"remainingCount":0})",
    R"({"durationSeconds":"18000","remainingCount":0})"};
  for(const auto* raw:invalid) assert(oneWindow(raw).group[0].window[0].kind==Kind::Unknown);
  assert(oneWindow(R"({"durationSeconds":18000,"remainingCount":0})").group[0].window[0].kind==Kind::Count);
  assert(oneWindow(R"({"durationSeconds":18000,"remainingPercent":100})").group[0].window[0].kind==Kind::Percent);
  assert(oneWindow(R"({"durationSeconds":18000,"remainingCount":0,"disabled":true})").group[0].window[0].kind==Kind::Disabled);
  for(const char* date:{"2026-2-12T03:20:05Z","2026-02-30T03:20:05Z","2026-12-12T24:20:05Z","2026-12-12T03:20:05.Z","2026-12-12T03:20:05+aa:00","2026-12-12T03:20:05Zjunk"}) {
    auto w=oneWindow(std::string(R"({"durationSeconds":18000,"remainingCount":0,"resetAt":")")+date+"\"}");
    assert(w.group[0].window[0].reset==-1);
  }
  assert(!parseData(R"({"source":"agy_usage","status":"ok","groups":[{"id":"gemini","windows":[]},{"id":"gemini","windows":[]}]})").hasGroups());
  auto duplicate=parseData(R"({"source":"agy_usage","status":"ok","groups":[{"id":"gemini","windows":[{"durationSeconds":18000,"remainingCount":5},{"durationSeconds":18000,"remainingCount":2}]}]})");
  assert(duplicate.group[0].window[0].kind==Kind::Unknown);
  assert(!parseData(R"({"source":"agy_usage","status":"ok","groups":[{"id":"gemini","windows":[{},{},{}]}]})").hasGroups());
  assert(parseData(R"({"source":"agy_usage","status":"ok","groups":[{},{},{},{}]})").status==Status::UnsupportedFormat);
  // Error+cache uses the same bounded data and marks the remaining values cached.
  auto cached=sample;cached.stale=true;cached.status=Status::Unavailable;
  assert(!equal(cached,sample) && equal(sample,parseData(synthetic)));
  assert(!strcmp(statusLabel(cached,false),"Cached"));
  // A fresh error may not present even synthetically supplied values as fresh quota.
  assert(!parseData(R"({"source":"agy_usage","status":"unavailable","stale":false,"groups":[{"id":"gemini","windows":[{"durationSeconds":18000,"remainingCount":55}]}]})").hasGroups());
  auto fresh=sample;
  fresh.group[0].window[0].remaining=94.679;
  fresh.group[0].window[1].remaining=98.67;
  fresh.group[0].window[1].reset=now+3*86400;
  const auto& five=fresh.group[0].window[0];
  const auto& weekly=fresh.group[0].window[1];
  assert(!*statusLabel(fresh,false) && !*statusLabel(fresh,true));
  assert(membershipLabel(false)==nullptr && membershipLabel(true)==nullptr);
  formatRemaining(five,buffer,sizeof(buffer));assert(!strcmp(buffer,"94%"));
  formatRemaining(weekly,buffer,sizeof(buffer));assert(!strcmp(buffer,"98%"));
  assert(quotaPixels(five,928)==878 && quotaPixels(five,BarWidth)==176);
  assert(quotaPixels(weekly,BarWidth)==183);
  formatCountdown(countdownMinutes(weekly,now),buffer,sizeof(buffer));assert(!strcmp(buffer,"3d 0h"));
  auto zero=fresh;zero.group[0].window[0].remaining=0;zero.group[0].window[1].remaining=0;
  auto cachedFresh=fresh;cachedFresh.stale=true;cachedFresh.status=Status::Unavailable;
  auto onlyOther=fresh;onlyOther.group[0]=Group{};
  assert(onlyOther.hasGroups() && !hasGeminiData(onlyOther));
  assert(!strcmp(statusLabel(onlyOther,false),"Unknown"));
  auto counts=fresh;counts.group[0].window[0].kind=Kind::Count;counts.group[0].window[0].remaining=12003;
  counts.group[0].window[1].kind=Kind::Count;counts.group[0].window[1].remaining=1.234567890123e100;
  auto disabled=fresh;disabled.group[0].window[0].kind=Kind::Disabled;
  auto missingWeek=fresh;missingWeek.group[0].window[1]=Window{};
  auto missingFive=fresh;missingFive.group[0].window[0]=Window{};
  auto missingReset=fresh;missingReset.group[0].window[0].reset=-1;
  auto extremes=fresh;extremes.group[0].window[0].remaining=99.9999;extremes.group[0].window[1].remaining=100;
  assert(quotaPixels(counts.group[0].window[0],928)==0 && quotaPixels(disabled.group[0].window[0],928)==0 && quotaPixels(missingFive.group[0].window[0],928)==0);
  formatRemaining(extremes.group[0].window[0],buffer,sizeof(buffer));assert(!strcmp(buffer,"99%"));
  formatRemaining(extremes.group[0].window[1],buffer,sizeof(buffer));assert(!strcmp(buffer,"100%"));
  formatRemaining(counts.group[0].window[0],buffer,sizeof(buffer));assert(!strcmp(buffer,"12003#"));
  formatRemaining(disabled.group[0].window[0],buffer,sizeof(buffer));assert(!strcmp(buffer,"Off"));
  formatRemaining(missingFive.group[0].window[0],buffer,sizeof(buffer));assert(!strcmp(buffer,"--"));
  assert(countdownMinutes(disabled.group[0].window[0],now)==-1 && countdownMinutes(missingReset.group[0].window[0],now)==-1);
  std::vector<std::pair<std::string,Snapshot>> cases={{"all-groups",fresh},{"cached",cachedFresh},{"zero",zero},{"old-host",Snapshot{}},
    {"only-other-groups",onlyOther},{"count",counts},{"disabled",disabled},{"missing-weekly",missingWeek},{"missing-5h",missingFive},{"missing-reset",missingReset},{"extremes",extremes}};
  for(const char* status:{"not_installed","unsupported_version","unavailable","unsupported_format","ok"}) {
    auto state=parseData((std::string(R"({"source":"agy_usage","stale":true,"groups":[],"status":")")+status+"\"}").c_str());
    assert(!state.hasGroups() && state.status!=Status::Unknown);
    cases.push_back({status,state});
  }
  auto pixel=[](const Frame& f,int x,int y){return f.pixels[y*240+x];};
  auto inRegion=[](int x,int y,int x0,int y0,int x1,int y1){return x>=x0&&x<x1&&y>=y0&&y<y1;};
  auto changesOnly=[&](const Frame& a,const Frame& b,int x0,int y0,int x1,int y1) {
    int count=0;
    for(int y=0;y<240;++y)for(int x=0;x<240;++x)if(pixel(a,x,y)!=pixel(b,x,y)){
      assert(inRegion(x,y,x0,y0,x1,y1));++count;
    }
    return count;
  };
  for(auto language:{DisplayLanguage::Language::English,DisplayLanguage::Language::Chinese}) {
    const bool zh=language==DisplayLanguage::Language::Chinese;
    for(const auto& c:cases) {
      Frame frame;
      render(frame,c.second,language,now);
      const auto& g=c.second.group[0];
      const bool cached=cachedGemini(c.second);
      const uint16_t progress=cached?Orange:Green;
      // The entire horizontal progress strip must have exactly the same
      // normalized percentage, independently for each window. No count/unknown fill.
      for(int row=0;row<2;++row) for(int x=0;x<BarWidth;++x)
        assert(pixel(frame,BarLeft+x,172+row*29+17)==(x<quotaPixels(g.window[row],BarWidth)?progress:Track));
      // Both outlines must be visible with exactly eight clear scanlines.
      assert(pixel(frame,120,172)==Outline && pixel(frame,120,192)==Outline);
      assert(pixel(frame,120,201)==Outline && pixel(frame,120,221)==Outline);
      for(int y=193;y<201;++y)for(int x=20;x<220;++x)assert(pixel(frame,x,y)==Bg);
      // The 5H perimeter, including all four sides, never sees Weekly or
      // another model group. Validate with a separately drawn ring-only frame.
      Frame ring;renderRing(ring,g.window[0],cached);
      for(int y=4;y<236;++y)for(int x=4;x<236;++x)
        if(x<14 || x>=226 || y<14 || y>=226)assert(pixel(frame,x,y)==pixel(ring,x,y));
      // Former badge bounds must be entirely black: no text or empty outline.
      for(int y=28;y<49;++y)for(int x=60;x<(zh?110:136);++x)assert(pixel(frame,x,y)==Bg);
      if(!*statusLabel(c.second,zh)){
        // Fresh state has no right-hand "Updated"/"有效" pixels.
        for(int y=24;y<51;++y)for(int x=140;x<222;++x)assert(pixel(frame,x,y)==Bg);
      }
      frame.save(output+"/"+c.first+(zh?"-zh.ppm":"-en.ppm"));
    }
    // Production partial-redraw state machine. It must not repaint unchanged
    // snapshots, must blink only the mascot slot, tick only the two cards, and
    // refresh the page after its generation/language changes.
    Frame dynamic;PaintState paint;
    paint.update(dynamic,fresh,language,now,0,1);
    const Frame initial=dynamic;
    const auto originalOps=dynamic.drawOperations;
    paint.update(dynamic,fresh,language,now+1,100,1);
    assert(dynamic.drawOperations==originalOps);
    auto differentOther=fresh;differentOther.group[1].window[0].remaining++;
    paint.update(dynamic,differentOther,language,now+1,200,1);
    assert(dynamic.drawOperations==originalOps);
    paint.update(dynamic,fresh,language,now+2,4880,1);
    assert(dynamic.drawOperations>originalOps && changesOnly(initial,dynamic,64,54,176,166)==96);
    dynamic.save(output+(zh?"/blink-zh.ppm":"/blink-en.ppm"));
    paint.update(dynamic,fresh,language,now+2,5020,1);
    assert(changesOnly(initial,dynamic,64,54,176,166)==0);
    paint.update(dynamic,fresh,language,now+60,6000,1);
    assert(changesOnly(initial,dynamic,20,172,220,222)>0);
    dynamic.save(output+(zh?"/countdown-zh.ppm":"/countdown-en.ppm"));
    auto weeklyChange=fresh;weeklyChange.group[0].window[1].remaining=13.75;
    Frame onlyWeekly;render(onlyWeekly,weeklyChange,language,now);
    assert(changesOnly(initial,onlyWeekly,20,201,220,222)>0);
    paint.update(dynamic,cachedFresh,language,now,6100,1);
    Frame expectedCached;render(expectedCached,cachedFresh,language,now);
    assert(!memcmp(dynamic.pixels,expectedCached.pixels,sizeof(dynamic.pixels)));
    paint.update(dynamic,fresh,language,now,6200,2);
    assert(!memcmp(dynamic.pixels,initial.pixels,sizeof(dynamic.pixels)));
    paint.update(dynamic,Snapshot{},language,0,6400,2);
    Frame expectedUnknown;render(expectedUnknown,Snapshot{},language,0);
    assert(!memcmp(dynamic.pixels,expectedUnknown.pixels,sizeof(dynamic.pixels)));
  }
  printf("ANTIGRAVITY_ESP_OK bounded parser, real 0/count/percent, 5H perimeter, weekly independent, no healthy status, hidden membership, countdown/partial blink; %zu bilingual exact-font render files\n",cases.size()*2+4);
}
