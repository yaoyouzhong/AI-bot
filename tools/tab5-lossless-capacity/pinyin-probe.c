#include "tab5_ime.h"
#include "tab5_pinyin_data.h"
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
void pinyin_lifecycle_test(void);
unsigned pinyin_allocations(void);
static FILE *record;
static unsigned queries;
static uint32_t u24(const uint8_t *p){return p[0]|(uint32_t)p[1]<<8|(uint32_t)p[2]<<16;}
static void number(uint32_t value){for(int i=0;i<4;i++)fputc((int)((value>>(i*8))&255),record);}
static void query(const char *input,size_t capacity){
 tab5_pinyin_candidate items[TAB5_PINYIN_CANDIDATES]={0};size_t count=tab5_pinyin_lookup(input,items,capacity);
 fwrite(input,1,strlen(input)+1,record);number((uint32_t)capacity);number((uint32_t)count);
 for(size_t i=0;i<count;i++){fwrite(items[i].text,1,strlen(items[i].text)+1,record);number(items[i].weight);number(items[i].consumed);}
 queries++;
}
int main(int argc,char **argv){
 assert(argc==3);pinyin_lifecycle_test();assert(tab5_pinyin_init());
 tab5_pinyin_data data={0};assert(tab5_pinyin_data_init(&data));assert(data.count==55365&&data.raw_bytes==1293559);
 FILE *raw=fopen(argv[1],"rb");assert(raw);uint8_t *bytes=malloc(data.raw_bytes);assert(bytes);assert(fread(bytes,1,data.raw_bytes,raw)==data.raw_bytes&&fgetc(raw)==EOF);fclose(raw);assert(!memcmp(bytes,data.keys,data.raw_bytes));free(bytes);
 record=fopen(argv[2],"wb");assert(record);const char *prior=NULL;unsigned allocations=pinyin_allocations();
 for(size_t row=0;row<data.count;row++){
  const uint8_t *entry=data.rows[row];uint32_t ki=u24(entry),wi=u24(entry+3);assert(ki<301142&&wi<383402);
  const char *key=data.keys+ki,*word=data.words+wi;assert(memchr(key,0,301142-ki)&&memchr(word,0,383402-wi));
  if(!prior||strcmp(key,prior)){
   query(key,1);query(key,4);query(key,TAB5_PINYIN_CANDIDATES);char upper[33];size_t n=strlen(key);assert(n<=32);for(size_t i=0;i<=n;i++)upper[i]=key[i]>='a'&&key[i]<='z'?key[i]-32:key[i];query(upper,TAB5_PINYIN_CANDIDATES);prior=key;
  }
  uint32_t boundaries=entry[9]|(uint32_t)entry[10]<<8;
  if(boundaries){char spelling[66];size_t at=0;for(size_t i=0;key[i];i++){if(i&&(boundaries&(1u<<i)))spelling[at++]='\'';spelling[at++]=key[i];}spelling[at]=0;query(spelling,TAB5_PINYIN_CANDIDATES);}
 }
 for(char a='a';a<='z';a++)for(int b=0;b<=26;b++){char prefix[]={a,b?(char)('a'+b-1):0,0};query(prefix,TAB5_PINYIN_CANDIDATES);}
 const char *invalid[]={"","'ni","ni'","ni''hao","ni1","中文","0123","abcdefghijklmnopqrstuvwxyzabcdefg"};
 for(size_t i=0;i<sizeof(invalid)/sizeof(*invalid);i++)query(invalid[i],TAB5_PINYIN_CANDIDATES);
 query("nihao",48);query("zhongguo",48);assert(pinyin_allocations()==allocations);assert(!ferror(record));fclose(record);
 printf("PINYIN_NATIVE_EQUIVALENCE_OK rows=%zu raw=%zu queries=%u immutable_allocations=%u\n",data.count,data.raw_bytes,queries,allocations);
}
