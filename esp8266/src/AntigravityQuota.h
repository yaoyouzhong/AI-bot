#pragma once
#include <ArduinoJson.h>
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <time.h>
#include "DisplayLanguage.h"
#include "ResetCountdown.h"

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
  case 0x8BA2: // 订
    s(2,2,4,4);s(1,7,4,7);s(4,7,4,15);s(4,15,7,12);s(8,3,15,3);s(12,3,12,15);s(12,15,10,16);break;
  case 0x9605: // 阅
    s(1,4,1,16);s(2,1,4,3);s(5,2,15,2);s(15,2,15,16);s(15,16,13,16);s(6,4,7,6);s(11,4,10,6);s(5,7,12,7);s(5,7,5,11);s(12,7,12,11);s(5,11,12,11);s(8,11,5,15);s(10,11,10,15);s(10,15,12,14);break;
  case 0x5269: // 剩
    s(3,3,10,1);s(2,5,11,5);s(6,3,6,16);s(2,8,10,8);s(3,10,3,12);s(10,10,10,12);s(6,11,1,16);s(6,11,10,15);s(12,5,12,12);s(15,2,15,16);s(15,16,13,16);break;
  case 0x4F59: // 余
    s(8,1,1,7);s(8,1,15,7);s(4,7,12,7);s(2,10,14,10);s(8,7,8,16);s(8,16,6,16);s(5,12,2,15);s(11,12,14,15);break;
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
  case 0x6709: // 有
    s(1,4,15,4);s(8,1,5,8);s(5,8,1,12);s(5,7,13,7);s(5,7,5,17);s(13,7,13,17);s(13,17,11,17);s(5,10,13,10);s(5,13,13,13);break;
  case 0x6548: // 效
    s(4,1,6,3);s(1,4,9,4);s(4,6,1,9);s(6,6,9,9);s(2,10,8,15);s(8,10,5,14);s(5,14,1,17);s(12,1,10,7);s(11,5,15,5);s(14,5,13,12);s(13,12,9,17);s(10,7,12,13);s(12,13,15,17);break;
  case 0x7F13: // 缓
    s(4,1,1,6);s(1,6,5,6);s(6,3,1,11);s(1,11,6,9);s(1,15,6,13);s(8,3,15,1);s(8,4,9,6);s(11,3,11,5);s(15,3,13,6);s(7,7,15,7);s(7,10,15,10);s(11,7,10,12);s(10,12,7,17);s(10,12,15,12);s(15,12,12,15);s(12,15,9,17);s(10,12,12,15);s(12,15,15,17);break;
  case 0x5B58: // 存
    s(1,4,15,4);s(7,1,5,6);s(5,6,1,11);s(4,8,4,17);s(7,8,14,8);s(14,8,11,11);s(11,11,11,16);s(11,16,9,16);s(6,12,15,12);break;
  case 0x5C0F: // 小
    s(8,1,8,16);s(8,16,6,16);s(4,6,1,13);s(12,6,15,13);break;
  case 0x65F6: // 时
    s(1,3,6,3);s(1,3,1,15);s(6,3,6,15);s(1,9,6,9);s(1,15,6,15);s(8,5,15,5);s(13,1,13,16);s(13,16,11,16);s(8,8,10,11);break;
  case 0x6BCF: // 每
    s(5,1,2,6);s(5,3,15,3);s(4,6,13,6);s(4,6,2,15);s(13,6,12,17);s(12,17,10,17);s(1,10,15,10);s(2,15,15,15);s(7,7,9,9);s(6,12,8,14);break;
  case 0x5468: // 周
    s(2,2,14,2);s(2,2,2,12);s(2,12,0,17);s(14,2,14,16);s(14,16,12,16);s(8,3,8,8);s(5,5,11,5);s(4,8,12,8);s(5,11,11,11);s(5,11,5,15);s(11,11,11,15);s(5,15,11,15);break;
  case 0x505C: // 停
    s(4,1,0,8);s(3,5,3,17);s(9,1,11,3);s(6,4,15,4);s(7,6,14,6);s(7,6,7,9);s(14,6,14,9);s(7,9,14,9);s(5,11,15,11);s(5,11,5,13);s(15,11,15,13);s(7,13,13,13);s(10,13,10,17);s(10,17,8,17);break;
  case 0x672C: // 本
    s(1,5,15,5);s(8,1,8,17);s(8,5,1,14);s(8,5,15,14);s(4,13,12,13);break;
  case 0x5730: // 地
    s(1,7,6,7);s(3,2,3,14);s(1,15,6,12);s(8,4,8,16);s(8,16,15,16);s(15,16,15,14);s(7,8,15,6);s(15,6,14,12);s(11,2,11,13);break;
  case 0x91CD: // 重
    s(3,3,13,1);s(1,5,15,5);s(4,7,12,7);s(4,7,4,12);s(12,7,12,12);s(4,10,12,10);s(4,12,12,12);s(8,2,8,17);s(2,14,14,14);s(1,17,15,17);break;
  case 0x7F6E: // 置
    s(2,1,14,1);s(2,1,2,5);s(14,1,14,5);s(2,5,14,5);s(6,1,6,5);s(10,1,10,5);s(1,7,15,7);s(8,5,8,9);s(4,9,12,9);s(4,9,4,17);s(12,9,12,17);s(4,12,12,12);s(4,14,12,14);s(1,17,15,17);break;
  case 0x6B21: // 次
    s(1,3,4,5);s(1,15,5,10);s(9,1,6,7);s(8,4,15,4);s(15,4,13,8);s(10,6,10,11);s(10,11,8,14);s(8,14,5,17);s(10,11,12,14);s(12,14,15,17);break;
  case 0x975E: // 非
    s(6,1,6,17);s(10,1,10,17);s(1,5,6,5);s(1,9,6,9);s(1,13,6,13);s(10,5,15,5);s(10,9,15,9);s(10,13,15,13);break;
  }
}
inline int zhWidth(const char* text) { return static_cast<int>(strlen(text)/3)*18; }
template<class Display> void zhText(Display& d,const char* text,int x,int y,uint16_t color) {
  for(const unsigned char* p=reinterpret_cast<const unsigned char*>(text);*p;p+=3,x+=18) {
    const uint16_t cp=((p[0]&15)<<12)|((p[1]&63)<<6)|(p[2]&63);
    zhGlyph(cp,x,y,[&](int a,int b,int c,int e){d.drawLine(a,b,c,e,color);});
  }
}
inline const char* statusLabel(const Snapshot& sample,bool chinese) {
  if(sample.stale && sample.hasGroups()) return chinese ? "缓存" : "Cached";
  switch(sample.status) {
  case Status::Ok: if(sample.hasGroups()) return chinese?"有效":"Updated";break;
  case Status::NotInstalled: return chinese?"未装":"No CLI";
  case Status::OldVersion: return chinese?"旧版":"CLI too old";
  case Status::Unavailable: return chinese?"不可用":"Unavailable";
  case Status::UnsupportedFormat: return chinese?"格式未知":"Unknown format";
  default: break;
  }
  return chinese?"未知":"Unknown";
}
inline void formatRemaining(const Window& w,char* out,size_t size) {
  if(w.kind==Kind::Percent) {
    if(w.remaining<100 && w.remaining>=99.995) snprintf(out,size,"<100%%");
    else snprintf(out,size,"%.4g%%",w.remaining);
  } else if(w.kind==Kind::Count) snprintf(out,size,"%.10g#",w.remaining);
  else snprintf(out,size,"--");
}
inline void formatReset(const Window& w,int32_t utcOffset,char* out,size_t size) {
  snprintf(out,size,"--");
  if(w.kind==Kind::Disabled || w.reset<=0) return;
  int64_t seconds=w.reset+utcOffset;
  time_t local=static_cast<time_t>(seconds);
  if(static_cast<int64_t>(local)!=seconds) return;
  tm parts{};
  if(!gmtime_r(&local,&parts)) return;
  snprintf(out,size,"%02d-%02d %02d:%02d",parts.tm_mon+1,parts.tm_mday,parts.tm_hour,parts.tm_min);
}
// Production layout also used by the native RGB565 fixture (no mock strings).
template<class Display> void render(Display& d,const Snapshot& sample,DisplayLanguage::Language language,int32_t offset) {
  constexpr uint16_t bg=0,white=0xFFFF,cyan=0x07FF,gray=0xAD55,dark=0x3186,orange=0xFDA0;
  const bool zh=language==DisplayLanguage::Language::Chinese;
  auto text=[&](const char* value,int x,int y,int font,uint16_t color) {
    d.setTextColor(color,bg);d.drawString(value,x,y,font);
  };
  auto center=[&](const char* value,int x,int y,int font,uint16_t color) {
    text(value,x-d.textWidth(value,font)/2,y,font,color);
  };
  auto right=[&](const char* value,int x,int y,int font,uint16_t color) {
    text(value,x-d.textWidth(value,font),y,font,color);
  };
  auto centerZh=[&](const char* value,int x,int y,uint16_t color) {
    zhText(d,value,x-zhWidth(value)/2,y,color);
  };
  d.fillRect(0,0,240,240,bg);
  center("Antigravity",120,4,4,cyan);
  const uint16_t statusColor=sample.status==Status::Ok && !sample.stale && sample.hasGroups()?cyan:
      (sample.status==Status::Unknown?gray:orange);
  const char* state=statusLabel(sample,zh);
  // Source means subscription only; the API-project meter is intentionally not shown.
  if(zh) {
    zhText(d,"订阅剩余",8,34,gray);
    const int stateX=232-zhWidth(state);
    if(!sample.hasGroups() && (sample.status==Status::NotInstalled || sample.status==Status::OldVersion))
      text("CLI",stateX-d.textWidth("CLI",2)-2,35,2,statusColor);
    zhText(d,state,stateX,34,statusColor);
  } else {
    text("Subscription left",8,35,2,gray);
    right(state,232,35,2,statusColor);
  }
  d.fillRect(8,53,224,1,dark);
  if(sample.hasGroups()) {
    if(zh) {
      const int w=d.textWidth("5",2)+zhWidth("小时");
      text("5",60-w/2,57,2,gray);zhText(d,"小时",60-w/2+d.textWidth("5",2),55,gray);
      centerZh("每周",180,55,gray);
    } else { center("5H",60,57,2,gray);center("Weekly",180,57,2,gray); }
    int y=76;
    for(int i=0;i<3;++i) if(sample.group[i].present) {
      text(groupLabel(i),12,y,2,gray);
      for(int j=0;j<2;++j) {
        const auto& w=sample.group[i].window[j];int x=60+j*120;
        const bool known=w.kind==Kind::Percent || w.kind==Kind::Count;
        const uint16_t color=known?(sample.stale?orange:cyan):gray;
        char amount[24],reset[24];
        if(w.kind==Kind::Disabled && zh) centerZh("停用",x,y+16,gray);
        else {
          if(w.kind==Kind::Disabled) snprintf(amount,sizeof(amount),"Off");
          else formatRemaining(w,amount,sizeof(amount));
          center(amount,x,y+17,d.textWidth(amount,2)<=108?2:1,color);
        }
        formatReset(w,offset,reset,sizeof(reset));
        center(reset,x,y+35,1,gray);
      }
      d.fillRect(8,y+44,224,1,dark);
      y+=46;
    }
  } else {
    center("--",120,95,4,white);
    if(zh) centerZh("未知",120,136,gray); else center("No quota data",120,137,2,gray);
  }
  if(zh) {
    zhText(d,"本地重置",8,219,gray);text("#=",91,221,2,gray);zhText(d,"次",109,219,gray);
    zhText(d,"非",177,219,gray);text("API",195,221,2,gray);
  } else {
    center("Reset: local time | # = count",120,217,1,gray);
    center("API project separate",120,229,1,gray);
  }
}
}
