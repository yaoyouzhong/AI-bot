#pragma once
#include <stdbool.h>
#include <stdint.h>
#include <stddef.h>
/* Bounded, independent 32-sample groups. Decode into existing stereo buffer. */
static bool notice_decode_block(const uint8_t **cursor,const uint8_t *end,unsigned n,int16_t pcm[640]) {
    if(n>320)return false;
    const uint8_t *p=*cursor;
    for(unsigned i=0;i<n;) {
        unsigned count=n-i<32?n-i:32;
        if(p==end)return false;
        unsigned bits=*p++;
        if(bits==255) {
            if((size_t)(end-p)<count*2u)return false;
            for(unsigned j=0;j<count;j++,i++) {
                int16_t sample=(int16_t)((unsigned)p[0]|(unsigned)p[1]<<8);p+=2;
                pcm[i*2]=pcm[i*2+1]=sample;
            }
            continue;
        }
        if(bits>16||(size_t)(end-p)<2u+((count-1u)*bits+7u)/8u)return false;
        uint16_t sample=(uint16_t)((unsigned)p[0]|(unsigned)p[1]<<8);p+=2;
        pcm[i*2]=pcm[i*2+1]=(int16_t)sample;i++;
        uint32_t reservoir=0;unsigned have=0;
        for(unsigned j=1;j<count;j++,i++) {
            while(have<bits){reservoir|=(uint32_t)*p++<<have;have+=8;}
            unsigned v=reservoir&((1u<<bits)-1u);reservoir>>=bits;have-=bits;
            int delta=(int)(v>>1)^-(int)(v&1u);sample=(uint16_t)(sample+delta);
            pcm[i*2]=pcm[i*2+1]=(int16_t)sample;
        }
    }
    for(unsigned i=n;i<320;i++)pcm[i*2]=pcm[i*2+1]=0;
    *cursor=p;return true;
}
