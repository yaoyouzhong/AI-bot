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
  formatReset(sample.group[0].window[0],8*3600,buffer,sizeof(buffer));assert(!strcmp(buffer,"12-12 07:00"));
  formatReset(sample.group[0].window[0],-5*3600,buffer,sizeof(buffer));assert(!strcmp(buffer,"12-11 18:00"));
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
  std::vector<std::pair<std::string,Snapshot>> cases={{"all-groups",sample},{"cached",cached},{"old-host",Snapshot{}}};
  for(const char* status:{"not_installed","unsupported_version","unavailable","unsupported_format","ok"}) {
    auto state=parseData((std::string(R"({"source":"agy_usage","stale":true,"groups":[],"status":")")+status+"\"}").c_str());
    assert(!state.hasGroups() && state.status!=Status::Unknown);
    cases.push_back({status,state});
  }
  auto extremes=sample;extremes.group[0].window[0].remaining=99.9999;extremes.group[1].window[0].remaining=1.234567890123e100;
  extremes.group[2].window[1].remaining=0;cases.push_back({"extremes",extremes});
  for(const auto& c:cases) for(auto language:{DisplayLanguage::Language::English,DisplayLanguage::Language::Chinese}) {
    Frame frame;const bool zh=language==DisplayLanguage::Language::Chinese;
    const int subWidth=frame.textWidth("Subscription left",2),statusWidth=frame.textWidth(statusLabel(c.second,false),2);
    assert(subWidth+statusWidth<=216); // Header has 8px edge margins and a minimum 8px gap.
    const int cliWidth=frame.textWidth("CLI",2)+2;
    assert(zhWidth("订阅剩余")+zhWidth(statusLabel(c.second,true))+cliWidth<=216);
    render(frame,c.second,language,8*3600);
    frame.save(output+"/"+c.first+(zh?"-zh.ppm":"-en.ppm"));
  }
  puts("ANTIGRAVITY_ESP_OK bounded parser, unknown/disabled/zero/count/percent, invalid inputs, cache, reset offsets, 18 bilingual exact-font renders");
}
