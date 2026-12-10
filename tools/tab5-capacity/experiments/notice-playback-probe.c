/* Host-only differential execution of the actual R2/R3 production functions.
 * Codec, RTOS queue, logical time and I2S writes are mocked; not a P4 timing test. */
#include <assert.h>
#include <stdbool.h>
#include <stdint.h>
#include <stddef.h>
#include <stdlib.h>
#include <stdio.h>
#include <string.h>
#include <stdarg.h>
#include <stdatomic.h>
#include <setjmp.h>
#include <math.h>
#include "notice_delta.h"
#include "agenda_chime.h"

enum { ESP_OK=0,ESP_CODEC_DEV_OK=0,ESP_FAIL=-1,MALLOC_CAP_INTERNAL=1,MALLOC_CAP_8BIT=2,pdTRUE=1 };
#define pdMS_TO_TICKS(n) (n)
typedef struct { int sample_rate,bits_per_sample,channel; } esp_codec_dev_sample_info_t;
typedef int voice_job;
static void *voice_jobs=(void *)1,*notification_speaker;
static const uint8_t *reply_notice_start,*reply_notice_end,*claude_notice_start,*claude_notice_end,*health_notice_start,*health_notice_end;
static atomic_uint notification_requested,claude_notification_requested,health_requested,preview_requested,timer_requested,agenda_requested;
static atomic_bool mic_stop;
enum { VOL=1,AMP,HEAP,INIT,OPEN,MUTE_GET,MUTE_SET,VOLUME,WRITE,DELAY,QUEUE,CLOSE,LOG,RECEIVE,SESSION };
typedef struct {uint32_t tag;int a,b,c;} event;
typedef struct {
    event events[2048];unsigned events_used;
    uint8_t samples[256][1280];unsigned writes;
    unsigned fallible,received,session;
    bool opened,amp,muted;
} trace;
static trace traces[2],*t;
typedef struct {int kind,queue_after,mute_after,fail_at;bool existing,previous_mute,low_heap,worker,initial_queue;int corrupt;} scenario;
static scenario sc;static int64_t tick;static jmp_buf worker_stop;static unsigned worker_limit;
static void mark(unsigned tag,int a,int b,int c) {
    assert(t->events_used<2048);t->events[t->events_used++]=(event){tag,a,b,c};
}
static bool failed(void) {return ++t->fallible==(unsigned)sc.fail_at;}
static int device_sound_volume(void) {int n=sc.mute_after>=0&&(int)t->writes>=sc.mute_after?0:70;mark(VOL,n,0,0);return n;}
static int bsp_set_speaker_enable(bool v) {mark(AMP,v,0,0);if(failed())return ESP_FAIL;t->amp=v;return ESP_OK;}
static size_t heap_caps_get_largest_free_block(int caps) {mark(HEAP,caps,0,0);return sc.low_heap?16383:32768;}
static void *bsp_audio_codec_speaker_init(void) {mark(INIT,0,0,0);return failed()?NULL:(void*)2;}
static int esp_codec_dev_open(void *handle,esp_codec_dev_sample_info_t *format) {
    assert(handle&&!t->opened);mark(OPEN,format->sample_rate,format->bits_per_sample,format->channel);
    if(failed())return ESP_FAIL;
    t->opened=true;return ESP_CODEC_DEV_OK;
}
static int esp_codec_dev_get_out_mute(void *handle,bool *mute) {
    assert(handle&&t->opened);mark(MUTE_GET,0,0,0);if(failed())return ESP_FAIL;*mute=t->muted;return ESP_CODEC_DEV_OK;
}
static int esp_codec_dev_set_out_mute(void *handle,bool mute) {
    assert(handle&&t->opened);mark(MUTE_SET,mute,0,0);if(failed())return ESP_FAIL;t->muted=mute;return ESP_CODEC_DEV_OK;
}
static int esp_codec_dev_set_out_vol(void *handle,int volume) {
    assert(handle&&t->opened);mark(VOLUME,volume,0,0);return failed()?ESP_FAIL:ESP_CODEC_DEV_OK;
}
static int esp_codec_dev_write(void *handle,void *pcm,int length) {
    assert(handle&&t->opened&&length==1280&&t->writes<256);
    mark(WRITE,length,0,0);memcpy(t->samples[t->writes++],pcm,length);
    tick+=20000; /* logical DMA block period, not real elapsed time */
    return failed()?ESP_FAIL:ESP_CODEC_DEV_OK;
}
static int esp_codec_dev_close(void *handle) {
    assert(handle&&t->opened);mark(CLOSE,0,0,0);t->opened=false;return ESP_CODEC_DEV_OK;
}
static void vTaskDelay(int ms) {mark(DELAY,ms,0,0);tick+=(int64_t)ms*1000;}
static bool queued(void) {return sc.initial_queue|| (sc.queue_after>=0&&(int)t->writes>=sc.queue_after);}
static unsigned uxQueueMessagesWaiting(void *q) {assert(q);unsigned n=queued()?1:0;mark(QUEUE,(int)n,0,0);return n;}
static int64_t esp_timer_get_time(void) {return tick;}
static int mock_printf(const char *fmt,...) {
    char line[128];va_list ap;va_start(ap,fmt);int n=vsnprintf(line,sizeof(line),fmt,ap);va_end(ap);
    assert(n>=0&&(size_t)n<sizeof(line));uint32_t hash=2166136261u;
    for(int i=0;i<n;i++)hash=(hash^(uint8_t)line[i])*16777619u;
    mark(LOG,(int)hash,n,0);return n;
}
static int xQueueReceive(void *q,void *job,int timeout) {
    assert(q);
    if(t->received>=worker_limit)longjmp(worker_stop,1);
    t->received++;
    int ready=queued();mark(RECEIVE,ready,timeout,0);if(ready)*(voice_job*)job=1;
    return ready?pdTRUE:0;
}
static void run_session(voice_job *job) {assert(*job==1&&!t->opened);t->session++;mark(SESSION,0,0,0);sc.initial_queue=false;sc.queue_after=-1;}
#define printf mock_printf
#include "reply-r2.inc"
#include "reply-r3.inc"
static void (*selected_reply)(bool,bool,bool,bool);
#define reply_chime selected_reply
#include "worker.inc"
#undef reply_chime
#include "ready.inc"
#undef printf

typedef struct {uint8_t *bytes;size_t size;} asset;
static asset raw[3],packed[3];
static asset read_file(const char *path) {
    FILE *f=fopen(path,"rb");assert(f&&!fseek(f,0,SEEK_END));long n=ftell(f);assert(n>0);rewind(f);
    uint8_t *p=malloc((size_t)n);assert(p&&fread(p,1,(size_t)n,f)==(size_t)n&&!fclose(f));return(asset){p,(size_t)n};
}
static void bind_assets(asset a[3],int corrupt) {
    reply_notice_start=a[0].bytes;reply_notice_end=a[0].bytes+(corrupt==1?1:a[0].size);
    claude_notice_start=a[1].bytes;claude_notice_end=a[1].bytes+(corrupt==2?1:a[1].size);
    health_notice_start=a[2].bytes;health_notice_end=a[2].bytes+(corrupt==3?1:a[2].size);
}
static void execute(scenario s,int mode) {
    t=&traces[mode];memset(t,0,sizeof(*t));sc=s;tick=1000000;
    t->muted=s.previous_mute;notification_speaker=s.existing?(void*)2:NULL;
    bind_assets(mode?packed:raw,s.corrupt);
    selected_reply=mode?reply_chime_r3:reply_chime_r2;
    if(s.worker){
        worker_limit=s.initial_queue?1u:2u;
        atomic_store(&notification_requested,950);atomic_store(&claude_notification_requested,950);
        atomic_store(&health_requested,950);atomic_store(&preview_requested,950);atomic_store(&timer_requested,950);atomic_store(&agenda_requested,950);
        if(!setjmp(worker_stop))run_task(NULL);
    }else if(s.kind==5){
        atomic_store(&mic_stop,false);
        if(ready_speaker_open()){ready_chime();esp_codec_dev_close(notification_speaker);}
    }else selected_reply(s.kind==0||s.kind==1,s.kind==2,s.kind==3,s.kind==1);
}
static unsigned cases=0;
static void compare(scenario s) {
    execute(s,0);execute(s,1);
    trace *a=&traces[0],*b=&traces[1];
    if(a->events_used!=b->events_used||a->writes!=b->writes||a->fallible!=b->fallible||
       a->received!=b->received||a->session!=b->session||a->opened!=b->opened||a->amp!=b->amp||a->muted!=b->muted||
       memcmp(a->events,b->events,a->events_used*sizeof(event))||memcmp(a->samples,b->samples,a->writes*1280u)){
        fprintf(stderr,"DIFFERENCE kind=%d queue=%d mute=%d fail=%d worker=%d writes=%u/%u events=%u/%u\n",
                s.kind,s.queue_after,s.mute_after,s.fail_at,s.worker,a->writes,b->writes,a->events_used,b->events_used);
        abort();
    }
    cases++;
}
static void full_output(scenario s) {
    compare(s);trace *b=&traces[1];assert(!b->opened&&!b->amp&&b->muted==s.previous_mute);
    if(s.kind<3){
        int n=s.kind;unsigned first=n==2?4:28;size_t count=raw[n].size/2;
        assert(b->writes==first+(count+319)/320+2);
        for(size_t i=0;i<((count+319)/320)*320;i++){
            size_t q=first+i/320,off=(i%320)*4;
            uint8_t lo=i<count?raw[n].bytes[i*2]:0,hi=i<count?raw[n].bytes[i*2+1]:0;
            assert(b->samples[q][off]==lo&&b->samples[q][off+1]==hi&&b->samples[q][off+2]==lo&&b->samples[q][off+3]==hi);
        }
    }
}
int main(int argc,char **argv) {
    assert(argc==7);
    for(int i=0;i<3;i++){raw[i]=read_file(argv[1+i]);packed[i]=read_file(argv[4+i]);}
    scenario s={.queue_after=-1,.mute_after=-1};
    /* Normal notices, agenda, timer/preview and recording-ready cue. */
    for(int kind=0;kind<6;kind++){
        s.kind=kind;full_output(s);unsigned writes=traces[1].writes,fallible=traces[1].fallible;
        /* Inject a capture arrival or mute on every logical output boundary,
         * including prime, note, decoded speech and drain. */
        for(unsigned at=0;at<=writes;at++){s.queue_after=(int)at;compare(s);s.queue_after=-1;s.mute_after=(int)at;compare(s);s.mute_after=-1;}
        /* Every codec/amp failure point (modeled write failures include DMA
         * failure/underflow indication; no claim about analog real-time). */
        for(unsigned at=1;at<=fallible;at++){s.fail_at=(int)at;compare(s);}s.fail_at=0;
        s.low_heap=true;compare(s);s.low_heap=false;s.existing=true;compare(s);s.previous_mute=true;compare(s);s.previous_mute=false;s.existing=false;
    }
    /* Actual worker branch prioritizes queued recording over pending notices.
     * Limit fake scheduler to two receive decisions; no actual RTOS. */
    s.kind=0;s.worker=true;s.initial_queue=true;compare(s);assert(traces[1].events[0].tag==RECEIVE&&traces[1].events[1].tag==SESSION);
    s.initial_queue=false;s.queue_after=30;compare(s);assert(traces[1].session==1);s.worker=false;s.queue_after=-1;
    /* Malformed stored stream must not hand a partially decoded block to
     * codec; full decoder truncation verification already exists separately. */
    for(int kind=0;kind<3;kind++){
        s.kind=kind;s.corrupt=kind+1;execute(s,1);assert(traces[1].writes==(kind==2?4u:28u)&&!traces[1].opened&&!traces[1].amp);
    }
    printf("PRODUCTION_NOTICE_PLAYBACK_OK differentialCases=%u corruptCases=3 PCM_and_control_trace_byte_equal\n",cases);
    for(int i=0;i<3;i++){free(raw[i].bytes);free(packed[i].bytes);}
    return 0;
}
