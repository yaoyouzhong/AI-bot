#include <cassert>
#include <cstring>
#include <string>
#include "../src/SingleQuotaTypography.h"
#include "native_tft_frame.h"

using namespace SingleQuotaTypography;
constexpr uint16_t gray=0x9492, white=0xFFFF, cyan=0x07FF, orange=0xFDA0, black=0, panel=0x1082, outline=0x29A5;
// Before-refactor text calls copied from the frozen drawSingleQuota().
// Test the original layout (including older weekly-only mode), exact
// driver glyph data, MC datum and transparent x+1 second pass.
void renderSingle(Frame& d,bool claude,bool weeklyOnly,bool shared) {
  const uint16_t brandColor=claude?orange:cyan;
  const char* title=claude?"CLAUDE":"CODEX";
  if(shared)brand(d,title,brandColor,black);
  else {
    d.setTextDatum(0);d.setTextColor(brandColor,black);
    d.drawString(title,14,31,1);
  }
  const char* plan=claude?"MAX":"PLUS";
  const int available=98;
  const int font=d.textWidth(plan,2)+12<=available?2:1;
  const int width=std::clamp(d.textWidth(plan,font)+12,34,available);
  d.drawRoundRect(61,29,width,18,5,brandColor);
  if(shared)badgeText(d,plan,width,font,brandColor,black);
  else {
    d.setTextDatum(4);d.setTextColor(brandColor,black);d.drawString(plan,61+width/2,38,font);
    d.setTextDatum(0);
  }
  for(int row=weeklyOnly?1:0;row<2;++row) {
    int y=weeklyOnly?191:178+row*23,h=weeklyOnly?24:21,r=weeklyOnly?7:6;
    d.fillRoundRect(20,y,200,h,r,panel);d.drawRoundRect(20,y,200,h,r,outline);
    int centerY=y+(weeklyOnly?12:11);
    d.setTextDatum(4);
    auto draw=[&](const char* text,int centerX,uint16_t color) {
      if(shared)boldCentered(d,text,centerX,centerY,2,color);
      else {
        d.setTextColor(color);
        d.drawString(text,centerX,centerY,2);d.drawString(text,centerX+1,centerY,2);
      }
    };
    draw(row==0?"5H":"WK",53,gray);
    draw(row==0?"94%":"98%",120,white);
    draw(row==0?"2h 0m":"3d 0h",187,cyan);
  }
  d.setTextDatum(0);
}

int main(int argc,char** argv) {
  assert(argc==2);const std::string dir=argv[1];
  for(bool claude:{false,true})for(bool weeklyOnly:{false,true}) {
    Frame before,after;
    renderSingle(before,claude,weeklyOnly,false);renderSingle(after,claude,weeklyOnly,true);
    assert(!memcmp(before.pixels,after.pixels,sizeof(before.pixels)));
    assert(before.datum==0 && after.datum==0);
    auto path=dir+(claude?"/claude-":"/codex-")+(weeklyOnly?"weekly":"two");
    before.save(path+"-baseline.ppm");after.save(path+"-shared.ppm");
  }
  // All matched row faces fit their existing text columns and stay above
  // the 3px progress strip. Include proper descenders in Weekly and reset
  // and the font1 fallback for a long scientific count.
  for(const char* label:{"5H","Weekly","94%","98%","0%","100%","2h 0m","3d 0h","--","Off","99d 23h","12003#"}) {
    Frame ink;
    int font=ink.textWidth(label,2)+1<=64?2:1;
    boldCentered(ink,label,120,178+8,font,white);
    int drawn=0;
    for(int y=0;y<240;++y)for(int x=0;x<240;++x)if(ink.pixels[y*240+x]) {
      ++drawn;assert(x>=86 && x<154 && y>=178 && y<194);
    }
    assert(drawn>0);
  }
  puts("QUOTA_TYPOGRAPHY_OK shared title/badge/bold; 4 old-page full RGB565 parity cases; 12 row strings fit the original progress-row strip and columns");
}
