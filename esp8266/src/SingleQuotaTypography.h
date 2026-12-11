#pragma once
#include <stdint.h>

// Shared typography for the existing 240x240 single-provider quota pages.
// TFT_eSPI's pinned TL_DATUM=0 and MC_DATUM=4 are reproduced by the host
// fixture; explicit values keep this template independent of a device driver.
namespace SingleQuotaTypography {
constexpr uint8_t TopLeft = 0, MiddleCenter = 4;
#if defined(TL_DATUM) && defined(MC_DATUM)
static_assert(TopLeft == TL_DATUM && MiddleCenter == MC_DATUM, "TFT datum contract");
#endif

template<class Display,class Text> void brand(Display& d,const Text& title,uint16_t color,uint16_t background) {
  d.setTextDatum(TopLeft);
  d.setTextColor(color,background);
  d.drawString(title,14,31,1);
}
template<class Display,class Text> void badgeText(Display& d,const Text& text,int width,int font,uint16_t color,uint16_t background) {
  d.setTextDatum(MiddleCenter);
  d.setTextColor(color,background);
  d.drawString(text,61+width/2,38,font);
  d.setTextDatum(TopLeft);
}
template<class Display,class Text> void boldCentered(Display& d,const Text& text,int centerX,int centerY,int font,uint16_t color) {
  // Preserve Codex/Claude's exact transparent two-pass weight. Do not draw
  // an opaque background on the second pass: it would erase the first pass.
  d.setTextDatum(MiddleCenter);
  d.setTextColor(color);
  d.drawString(text,centerX,centerY,font);
  d.drawString(text,centerX+1,centerY,font);
  d.setTextDatum(TopLeft);
}
}
