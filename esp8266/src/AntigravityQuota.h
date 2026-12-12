#pragma once
#include <ArduinoJson.h>
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <time.h>
#include "DisplayLanguage.h"
#include "ResetCountdown.h"
#include "StarlightPet.h"
#include "SingleQuotaTypography.h"
#include "DualQuotaLayout.h"

// Bounded, device-owned subscription display. Never accept arbitrary names,
// credentials, project balances or durations that aren't in the wire contract.
namespace AntigravityQuota {
enum class Status : uint8_t { Unknown, Ok, NotInstalled, OldVersion, Unavailable, UnsupportedFormat };
enum class Kind : uint8_t { Unknown, Disabled, Percent, Count };
struct Window {
  Kind kind = Kind::Unknown;
  double remaining = 0;
  int64_t reset = -1;
};
struct Group {
  bool present = false;
  Window window[2];
};
struct Snapshot {
  Status status = Status::Unknown;
  bool stale = true;
  Group group[3];
  bool hasGroups() const { return group[0].present || group[1].present || group[2].present; }
};
inline Status parseStatus(const char* status) {
  if (!status) return Status::Unknown;
  if (!strcmp(status, "ok")) return Status::Ok;
  if (!strcmp(status, "not_installed")) return Status::NotInstalled;
  if (!strcmp(status, "unsupported_version")) return Status::OldVersion;
  if (!strcmp(status, "unavailable")) return Status::Unavailable;
  if (!strcmp(status, "unsupported_format")) return Status::UnsupportedFormat;
  return Status::Unknown;
}
inline int groupIndex(const char* id) {
  if (!id) return -1;
  if (!strcmp(id,"gemini")) return 0;
  if (!strcmp(id,"claude_gpt")) return 1;
  if (!strcmp(id,"gemini_argon")) return 2;
  return -1;
}
inline const char* groupLabel(int index) {
  const char* const labels[] = {"Gemini", "Claude + GPT", "Gemini Argon"};
  return labels[index];
}
inline Window readWindow(JsonObjectConst value) {
  Window result;
  if (!value["disabled"].isNull() && !value["disabled"].is<bool>()) return result;
  if (value["disabled"].as<bool>()) { result.kind = Kind::Disabled; return result; }
  const auto percent = value["remainingPercent"];
  const auto count = value["remainingCount"];
  // A quota window reports a remaining percentage OR count, never both.
  // JSON null/omission is unknown; zero is a valid numeric measurement.
  if (!percent.isNull() && count.isNull() && percent.is<double>()) {
    const double n = percent.as<double>();
    if (isfinite(n) && n >= 0 && n <= 100) { result.kind=Kind::Percent; result.remaining=n; }
  } else if (percent.isNull() && !count.isNull() && count.is<double>()) {
    const double n = count.as<double>();
    if (isfinite(n) && n >= 0) { result.kind=Kind::Count; result.remaining=n; }
  }
  const char* resetAt = value["resetAt"].as<const char*>();
  if (resetAt && strlen(resetAt) <= 40 && strlen(resetAt) >= 20) {
    bool valid=true;
    for(int i=0;i<19;++i) {
      const char separator=i==4||i==7?'-':i==10?'T':i==13||i==16?':':0;
      if(separator?resetAt[i]!=separator:resetAt[i]<'0'||resetAt[i]>'9') valid=false;
    }
    const char* zone=resetAt+19;
    if(*zone=='.') { ++zone; const char* digits=zone;while(*zone>='0'&&*zone<='9')++zone; if(zone==digits)valid=false; }
    if(strcmp(zone,"Z")) {
      if(strlen(zone)!=6 || (*zone!='+'&&*zone!='-') || zone[3]!=':')valid=false;
      else for(int i:{1,2,4,5})if(zone[i]<'0'||zone[i]>'9')valid=false;
    }
    if(valid)result.reset = quotaResetEpoch(resetAt);
  }
  return result;
}
inline Snapshot parse(JsonObjectConst value) {
  Snapshot result;
  const char* source = value["source"].as<const char*>();
  if (!source || strcmp(source,"agy_usage")) return result;
  result.status = parseStatus(value["status"].as<const char*>());
  if (result.status==Status::Unknown) return result;
  result.stale = value["stale"] | true;
  if (result.status!=Status::Ok && !result.stale) return result;
  if (value["groups"].isNull()) return result;
  if (!value["groups"].is<JsonArrayConst>()) {
    result.status = Status::UnsupportedFormat;
    result.stale = true;
    return result;
  }
  const auto groups = value["groups"].as<JsonArrayConst>();
  if (groups.size()>3) { result.status=Status::UnsupportedFormat;result.stale=true;return result; }
  bool seen[3] = {};
  for (JsonObjectConst group : groups) {
    int index=groupIndex(group["id"].as<const char*>());
    if (index < 0) continue;
    auto& target=result.group[index];
    if (seen[index]) { target=Group{}; continue; }
    seen[index] = true;
    if (!group["windows"].is<JsonArrayConst>()) continue;
    const auto windows=group["windows"].as<JsonArrayConst>();
    if (windows.size()>2) continue;
    target.present=true;
    bool windowSeen[2] = {};
    for (JsonObjectConst window : windows) {
      if (!window["durationSeconds"].is<uint32_t>()) continue;
      uint32_t seconds=window["durationSeconds"].as<uint32_t>();
      int slot=seconds==18000?0:seconds==604800?1:-1;
      if (slot<0) continue;
      if (windowSeen[slot]) { target.window[slot]=Window{};continue; }
      windowSeen[slot]=true;
      target.window[slot]=readWindow(window);
    }
  }
  return result;
}
inline bool equal(const Snapshot& a,const Snapshot& b) {
  if (a.status!=b.status || a.stale!=b.stale) return false;
  for(int i=0;i<3;++i) {
    if(a.group[i].present!=b.group[i].present) return false;
    for(int j=0;j<2;++j) {
      const auto& w=a.group[i].window[j];const auto& v=b.group[i].window[j];
      if(w.kind!=v.kind || w.remaining!=v.remaining || w.reset!=v.reset) return false;
    }
  }
  return true;
}
// Fixed 1-bit strokes for these device-specific Chinese labels. They are
// original drawings, not a copied font or an arbitrary UTF-8 text renderer.
template<class Line> void zhGlyph(uint16_t cp,int x,int y,Line line) {
  auto s=[&](int a,int b,int c,int d){ line(x+a,y+b,x+c,y+d); };
  switch(cp) {
  case 0x672A: // 未
    s(4,4,12,4);s(1,8,15,8);s(8,1,8,16);s(8,8,1,15);s(8,8,15,15);break;
  case 0x88C5: // 装
    s(2,2,4,4);s(1,7,4,5);s(5,1,5,8);s(7,3,15,3);s(11,1,11,6);s(8,6,14,6);s(8,7,10,9);s(1,10,15,10);s(8,10,2,13);s(5,12,5,17);s(5,17,9,15);s(8,10,10,14);s(13,11,10,14);s(10,14,15,17);break;
  case 0x65E7: // 旧
    s(2,2,2,16);s(6,3,14,3);s(6,3,6,16);s(14,3,14,16);s(6,9,14,9);s(6,16,14,16);break;
  case 0x7248: // 版
    s(1,2,1,8);s(5,1,5,7);s(1,6,5,6);s(1,8,1,15);s(1,15,0,17);s(1,10,5,10);s(5,10,5,16);s(8,3,15,1);s(8,3,8,11);s(8,11,6,16);s(8,7,15,7);s(15,7,13,13);s(13,13,9,17);s(9,7,12,13);s(12,13,15,17);break;
  case 0x4E0D: // 不
    s(1,3,15,3);s(9,3,2,12);s(8,6,8,17);s(10,8,15,13);break;
  case 0x53EF: // 可
    s(1,2,15,2);s(13,2,13,16);s(13,16,10,16);s(3,6,9,6);s(3,6,3,12);s(9,6,9,12);s(3,12,9,12);break;
  case 0x7528: // 用
    s(3,2,14,2);s(3,2,3,11);s(3,11,1,17);s(14,2,14,16);s(14,16,12,16);s(3,7,14,7);s(3,12,14,12);s(8,2,8,16);break;
  case 0x683C: // 格
    s(1,5,7,5);s(4,1,4,17);s(4,5,0,12);s(4,6,7,9);s(11,1,8,5);s(10,3,15,3);s(15,3,12,7);s(9,4,15,9);s(12,7,7,9);s(8,11,15,11);s(8,11,8,16);s(15,11,15,16);s(8,16,15,16);break;
  case 0x5F0F: // 式
    s(1,5,15,5);s(10,1,10,8);s(10,8,12,14);s(12,14,15,16);s(15,16,15,13);s(13,1,15,3);s(1,9,8,9);s(5,9,5,15);s(1,16,9,13);break;
  case 0x77E5: // 知
    s(3,1,1,6);s(3,3,8,3);s(5,3,5,9);s(1,8,8,8);s(5,9,4,13);s(4,13,1,16);s(5,10,8,14);s(10,4,15,4);s(10,4,10,15);s(15,4,15,15);s(10,15,15,15);break;
  case 0x7F13: // 缓
    s(4,1,1,6);s(1,6,5,6);s(6,3,1,11);s(1,11,6,9);s(1,15,6,13);s(8,3,15,1);s(8,4,9,6);s(11,3,11,5);s(15,3,13,6);s(7,7,15,7);s(7,10,15,10);s(11,7,10,12);s(10,12,7,17);s(10,12,15,12);s(15,12,12,15);s(12,15,9,17);s(10,12,12,15);s(12,15,15,17);break;
  case 0x5B58: // 存
    s(1,4,15,4);s(7,1,5,6);s(5,6,1,11);s(4,8,4,17);s(7,8,14,8);s(14,8,11,11);s(11,11,11,16);s(11,16,9,16);s(6,12,15,12);break;
  }
}
inline int zhWidth(const char* text) { return static_cast<int>(strlen(text)/3)*18; }
template<class Display> void zhText(Display& d,const char* text,int x,int y,uint16_t color) {
  for(const unsigned char* p=reinterpret_cast<const unsigned char*>(text);*p;p+=3,x+=18) {
    const uint16_t cp=((p[0]&15)<<12)|((p[1]&63)<<6)|(p[2]&63);
    zhGlyph(cp,x,y,[&](int a,int b,int c,int e){d.drawLine(a,b,c,e,color);});
  }
}
// Only the official Gemini quota group is displayed on this page. Other
// groups remain in the normalized snapshot for the existing desktop details.
inline bool hasValue(const Window& w) {
  return w.kind==Kind::Percent || w.kind==Kind::Count;
}
inline bool hasGeminiData(const Snapshot& sample) {
  const auto& g=sample.group[0];
  return g.present && (g.window[0].kind!=Kind::Unknown || g.window[1].kind!=Kind::Unknown);
}
inline bool cachedGemini(const Snapshot& sample) {
  return sample.stale && hasGeminiData(sample);
}
inline const char* statusLabel(const Snapshot& sample,bool chinese) {
  if(cachedGemini(sample)) return chinese ? "缓存" : "Cached";
  switch(sample.status) {
  case Status::Ok: if(hasGeminiData(sample) && !sample.stale) return "";break;
  case Status::NotInstalled: return chinese?"未装":"No CLI";
  case Status::OldVersion: return chinese?"旧版":"CLI old";
  case Status::Unavailable: return chinese?"不可用":"Unavailable";
  case Status::UnsupportedFormat: return chinese?"格式未知":"Format?";
  default: break;
  }
  return chinese?"未知":"Unknown";
}
inline void formatRemaining(const Window& w,char* out,size_t size) {
  if(w.kind==Kind::Percent) snprintf(out,size,"%d%%",static_cast<int>(w.remaining));
  else if(w.kind==Kind::Count) snprintf(out,size,"%.10g#",w.remaining);
  else if(w.kind==Kind::Disabled) snprintf(out,size,"Off");
  else snprintf(out,size,"--");
}
// The official usage response does not guarantee an account plan. Keep
// the badge absent until a reliable official optional tier is available.
inline const char* membershipLabel(bool) { return nullptr; }

// Reset countdown uses the same ceil-to-minute convention as the existing
// Codex quota page. A missing clock/reset or unknown/disabled window stays --.
inline int64_t countdownMinutes(const Window& w,uint32_t nowUtc) {
  if(!nowUtc || !hasValue(w) || w.reset<=0) return -1;
  int64_t remaining=w.reset-static_cast<int64_t>(nowUtc);
  return remaining>0?(remaining+59)/60:0;
}
inline void formatCountdown(int64_t minutes,char* out,size_t size) {
  if(minutes<0) snprintf(out,size,"--");
  else if(minutes>=1440) snprintf(out,size,"%ldd %ldh",static_cast<long>(minutes/1440),static_cast<long>(minutes%1440/60));
  else if(minutes>=60) snprintf(out,size,"%ldh %ldm",static_cast<long>(minutes/60),static_cast<long>(minutes%60));
  else snprintf(out,size,"%ldm",static_cast<long>(minutes));
}
inline int quotaPixels(const Window& w,int available) {
  // Count, unknown and disabled windows have no known denominator.
  // Real zero is represented by its explicit 0% value, never by guesswork.
  if(w.kind!=Kind::Percent) return 0;
  return static_cast<int>(w.remaining*available/100);
}
inline constexpr bool blinkFrame(uint32_t millisNow) {
  // Idle decorative animation only; not a representation of agent activity.
  return millisNow%5000>=4820;
}
constexpr uint16_t Bg=0,White=0xFFFF,Cyan=0x07FF,Gray=0x9492,Track=0x2104,
                   Green=0x07E0,Orange=0xFDA0,Panel=0x1082,Outline=0x29A5;
using DualQuotaLayout::PetX;
using DualQuotaLayout::PetY;
constexpr int BarLeft=27,BarWidth=186;
// Same geometry as the existing 232x10 Codex perimeter. The exact same valid
// 5H value drives the perimeter and horizontal 5H bar; Weekly is independent.
template<class Display> void renderRing(Display& d,const Window& w,bool cached) {
  d.fillRect(4,4,232,10,Track);d.fillRect(226,4,10,232,Track);
  d.fillRect(4,226,232,10,Track);d.fillRect(4,4,10,232,Track);
  int remaining=quotaPixels(w,928);
  const uint16_t color=cached?Orange:Green;
  auto take=[&](){int n=remaining<0?0:remaining>232?232:remaining;remaining-=232;return n;};
  int n=take();if(n)d.fillRect(4,4,n,10,color);
  n=take();if(n)d.fillRect(226,4,10,n,color);
  n=take();if(n)d.fillRect(236-n,226,n,10,color);
  n=take();if(n)d.fillRect(4,236-n,10,n,color);
}
template<class Display> void quotaText(Display& d,const char* value,int x,int y,int font,uint16_t color,uint16_t background=Bg) {
  d.setTextColor(color,background);d.drawString(value,x,y,font);
}
template<class Display> void quotaCentered(Display& d,const char* value,int x,int y,int font,uint16_t color,uint16_t background=Bg) {
  quotaText(d,value,x-d.textWidth(value,font)/2,y,font,color,background);
}
template<class Display> void renderHeader(Display& d,const Snapshot& sample,DisplayLanguage::Language language) {
  const bool zh=language==DisplayLanguage::Language::Chinese;
  SingleQuotaTypography::brand(d,"Gemini",Cyan,Bg);
  const int width=zh?48:74;
  // Reserved placement for a future verified tier; no frame or placeholder now.
  if(const char* membership=membershipLabel(zh); membership && *membership) {
    d.drawRoundRect(61,29,width,18,5,Gray);
    if(zh) zhText(d,membership,61+(width-zhWidth(membership))/2,29,Gray);
    else SingleQuotaTypography::badgeText(d,membership,width,2,Gray,Bg);
  }
  const char* label=statusLabel(sample,zh);
  if(!*label) return; // No redundant "Updated"/"有效" in healthy state.
  const uint16_t color=sample.status==Status::Unknown&&!cachedGemini(sample)?Gray:Orange;
  if(zh) zhText(d,label,221-zhWidth(label),29,color);
  else {
    const int font=d.textWidth(label,2)<=221-(61+width+5)?2:1;
    quotaText(d,label,221-d.textWidth(label,font),font==2?30:34,font,color);
  }
}
template<class Display> void renderRows(Display& d,const Snapshot& sample,uint32_t nowUtc) {
  const auto& group=sample.group[0];
  const bool cached=cachedGemini(sample);
  for(int row=0;row<2;++row) {
    const int y=DualQuotaLayout::panelTop(row);
    const auto& w=group.window[row];
    d.fillRoundRect(20,y,200,DualQuotaLayout::PanelHeight,6,Panel);
    d.drawRoundRect(20,y,200,DualQuotaLayout::PanelHeight,6,Outline);
    // Same TFT font and two-pass face as Codex/Claude. The center is
    // three pixels above the old text-only rows. One pixel above the
    // previous Gemini text origin keeps Weekly descenders clear of the
    // existing 3px progress strip.
    const int centerY=y+8;
    SingleQuotaTypography::boldCentered(d,row==0?"5H":"Weekly",53,centerY,2,Gray);
    char value[24],reset[24];
    formatRemaining(w,value,sizeof(value));
    // Very large valid counts use compact scientific notation rather than
    // clipping or substituting a percentage without a denominator.
    if(w.kind==Kind::Count && d.textWidth(value,1)+1>68)
      snprintf(value,sizeof(value),"%.3g#",w.remaining);
    formatCountdown(countdownMinutes(w,nowUtc),reset,sizeof(reset));
    const uint16_t valueColor=cached&&hasValue(w)?Orange:hasValue(w)?White:Gray;
    const uint16_t resetColor=countdownMinutes(w,nowUtc)<0?Gray:cached?Orange:Cyan;
    const int valueFont=d.textWidth(value,2)+1<=68?2:1,resetFont=d.textWidth(reset,2)+1<=64?2:1;
    SingleQuotaTypography::boldCentered(d,value,120,centerY,valueFont,valueColor);
    SingleQuotaTypography::boldCentered(d,reset,187,centerY,resetFont,resetColor);
    d.fillRect(BarLeft,y+16,BarWidth,3,Track);
    const int fill=quotaPixels(w,BarWidth);
    if(fill)d.fillRect(BarLeft,y+16,fill,3,cached?Orange:Green);
  }
}
template<class Display> void renderPet(Display& d,bool blink) {
  StarlightPet::render(d,PetX,PetY,blink);
}
// Actual production layout, used also by the native RGB565 fixture.
template<class Display> void render(Display& d,const Snapshot& sample,DisplayLanguage::Language language,uint32_t nowUtc,bool blink=false) {
  d.fillRect(0,0,240,240,Bg);
  renderRing(d,sample.group[0].window[0],cachedGemini(sample));
  renderHeader(d,sample,language);
  renderPet(d,blink);
  renderRows(d,sample,nowUtc);
}
// Partial redraws: full chrome for a changed page/data boundary, rows for a
// real countdown change, pet only for the decorative blink. Other model groups
// are retained in the parser but changes there cannot disturb this page.
inline bool sameGemini(const Snapshot& a,const Snapshot& b) {
  if(a.status!=b.status || a.stale!=b.stale || a.group[0].present!=b.group[0].present) return false;
  for(int i=0;i<2;++i) {
    const auto& w=a.group[0].window[i];const auto& v=b.group[0].window[i];
    if(w.kind!=v.kind || w.remaining!=v.remaining || w.reset!=v.reset) return false;
  }
  return true;
}
struct PaintState {
  uint32_t generation=0;
  bool painted=false;
  Snapshot previous;
  DisplayLanguage::Language language=DisplayLanguage::Language::Chinese;
  int64_t minutes[2]={-1,-1};
  bool blink=false;
  template<class Display> void update(Display& d,const Snapshot& shown,DisplayLanguage::Language lang,uint32_t nowUtc,uint32_t tick,uint32_t gen) {
    const bool nextBlink=blinkFrame(tick);
    const int64_t a=countdownMinutes(shown.group[0].window[0],nowUtc),b=countdownMinutes(shown.group[0].window[1],nowUtc);
    if(!painted || gen!=generation || lang!=language || !sameGemini(previous,shown)) {
      render(d,shown,lang,nowUtc,nextBlink);
      previous=shown;language=lang;generation=gen;painted=true;
    } else {
      if(minutes[0]!=a || minutes[1]!=b) renderRows(d,shown,nowUtc);
      if(blink!=nextBlink) renderPet(d,nextBlink);
    }
    minutes[0]=a;minutes[1]=b;blink=nextBlink;
  }
};
}
