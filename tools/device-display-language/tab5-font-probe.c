#include <assert.h>
#include <stdio.h>
#include "tab5_vector_font.h"
int main(void) {
  lv_init();assert(tab5_vector_font_init());
  for(int c=32;c<127;c++) { lv_font_glyph_dsc_t glyph;assert(lv_font_get_glyph_dsc(&tab5_font_24,&glyph,c,0)); }
  const char* labels[]={"Device language","Connection settings","Waiting for bridge","Freezing drizzle","Cached - check app","View progress"};
  const lv_font_t* fonts[]={&tab5_font_24,&tab5_font_30,&tab5_font_40};
  puts("TAB5_EXISTING_ASCII_OK 95 printable characters, existing fallback faces");
  for(int i=0;i<6;i++) {printf("%s",labels[i]);for(int f=0;f<3;f++){lv_point_t size;lv_text_get_size(&size,labels[i],fonts[f],0,0,LV_COORD_MAX,LV_TEXT_FLAG_NONE);printf(" | %d:%d",fonts[f]->line_height,size.x);}puts("");}
}
