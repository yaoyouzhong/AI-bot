#pragma once
#include <algorithm>
#include <cassert>
#include <cstdlib>
#include <fstream>
#include <string>
#include <stdint.h>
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
  uint8_t datum=0;
  int left=240,top=240,right=0,bottom=0;
  uint32_t drawOperations=0;
  void setTextColor(uint16_t fg,uint16_t) { color=fg; }
  void setTextColor(uint16_t fg) { color=fg; }
  void setTextDatum(uint8_t value) { assert(value==0 || value==4);datum=value; }
  void fillRect(int x,int y,int w,int h,uint16_t value) {
    assert(x>=0 && y>=0 && w>=0 && h>=0 && x+w<=240 && y+h<=240);
    ++drawOperations;
    for(int row=y;row<y+h;++row)for(int col=x;col<x+w;++col)pixels[row*240+col]=value;
  }
  static bool inRoundRect(int x,int y,int w,int h,int r) {
    if(x<0 || y<0 || x>=w || y>=h) return false;
    int u=x<r?r-x-1:x>=w-r?x-(w-r):0;
    int v=y<r?r-y-1:y>=h-r?y-(h-r):0;
    return u*u+v*v<=r*r;
  }
  void fillRoundRect(int x,int y,int w,int h,int r,uint16_t value) {
    assert(x>=0 && y>=0 && w>=2*r && h>=2*r && x+w<=240 && y+h<=240);
    ++drawOperations;
    for(int j=0;j<h;++j)for(int i=0;i<w;++i)
      if(inRoundRect(i,j,w,h,r))pixels[(y+j)*240+x+i]=value;
  }
  void drawRoundRect(int x,int y,int w,int h,int r,uint16_t value) {
    assert(x>=0 && y>=0 && r>=1 && w>=2*r && h>=2*r && x+w<=240 && y+h<=240);
    ++drawOperations;
    for(int j=0;j<h;++j)for(int i=0;i<w;++i)
      if(inRoundRect(i,j,w,h,r)&&!inRoundRect(i-1,j-1,w-2,h-2,r-1))
        pixels[(y+j)*240+x+i]=value;
  }
  void pushImage(int x,int y,int w,int h,const uint16_t* values) {
    assert(x>=0 && y>=0 && w>=0 && h>=0 && x+w<=240 && y+h<=240);
    ++drawOperations;
    for(int j=0;j<h;++j)for(int i=0;i<w;++i)pixels[(y+j)*240+x+i]=values[j*w+i];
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
  void drawLine(int x0,int y0,int x1,int y1,uint16_t fg) {
    ++drawOperations;
    const uint16_t previous=color;color=fg;
    const int dx=std::abs(x1-x0),sx=x0<x1?1:-1,dy=-std::abs(y1-y0),sy=y0<y1?1:-1;
    int error=dx+dy;
    for(;;) {
      point(x0,y0);if(x0==x1&&y0==y1)break;
      int e2=2*error;if(e2>=dy){error+=dy;x0+=sx;}if(e2<=dx){error+=dx;y0+=sy;}
    }
    color=previous;
  }
  void drawString(const char* text,int x,int y,int f) {
    ++drawOperations;
    const int height=f==1?8:f==2?16:26,width=textWidth(text,f);
    if(datum==4) { x-=width/2;y-=height/2; }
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
