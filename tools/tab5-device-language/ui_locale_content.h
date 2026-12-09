#pragma once
#if defined(__GNUC__) && !defined(__clang__)
#pragma GCC push_options
#pragma GCC optimize ("Os")
#endif
// Derived display projections only. Snapshot fields, provider values, IDs and
// original names remain untouched and continue to drive icons and controls.
static const char *locale_companion_label(codex_companion_state state) {
    return UI_L((unsigned)state<9?1101+(unsigned)state:1109);
}
static const char *locale_weather_condition(cJSON *weather) {
    const char *raw=text(weather,"condition");
    if(!ui_locale_english())return raw;
    cJSON *value=item(weather,"weatherCode");
    if(cJSON_IsNumber(value)&&isfinite(value->valuedouble)&&value->valuedouble==value->valueint) {
        switch(value->valueint) {
        case 0:return "Clear";
        case 1:case 2:return "Partly cloudy";
        case 3:return "Overcast";
        case 45:case 48:return "Fog";
        case 51:case 53:case 55:case 56:case 57:return "Drizzle";
        case 61:case 63:case 65:case 66:case 67:case 80:case 81:case 82:return "Rain";
        case 71:case 73:case 75:case 77:case 85:case 86:return "Snow";
        case 95:case 96:case 99:return "Thunderstorm";
        default:return "Unknown";
        }
    }
    // Old forecast rows carry the generated description but no numeric code.
    // Translate only the exact built-in descriptions; preserve all other values.
    static const char *const generated[]={"晴","多云","阴","雾","毛毛雨","雨","雪","雷雨","未知"};
    static const char *const english_names[]={"Clear","Partly cloudy","Overcast","Fog","Drizzle","Rain","Snow","Thunderstorm","Unknown"};
    for(unsigned i=0;i<9;i++)if(!strcmp(raw,generated[i]))return english_names[i];
    return raw;
}
static void locale_clock_calendar(int year,int month,int day,const char **lunar,const char **term,char *lunar_text,size_t lunar_size,char *term_text,size_t term_size) {
    if(!ui_locale_english())return;
    int ly,lm,ld;bool leap;
    if(cal_lunar(cal_serial(year,month,day),&ly,&lm,&ld,&leap)) {
        snprintf(lunar_text,lunar_size,"Lunar %s%d-%d",leap?"leap ":"",lm,ld);*lunar=lunar_text;
    }else *lunar=UI_L(576);
    const char *current=calendar_term(year,month*100+day);
    if(current[0]){*term=current;return;}
    const char *next="";int serial=cal_serial(year,month,day),next_day=calendar_next_term(serial,&next);
    if(next_day>=0){snprintf(term_text,term_size,"%s · %d days",next,next_day-serial);*term=term_text;}
    else *term=UI_L(585);
}

// Only owned bridge receipts and OTA worker status use these projections.
#if defined(__GNUC__) && !defined(__clang__)
#pragma GCC push_options
#pragma GCC optimize ("Os")
#endif
static const char *locale_receipt(const char *raw) {
    const uint16_t ids[]={1106,292,884};
    for(unsigned i=0;i<sizeof(ids)/sizeof(ids[0]);i++)if(!strcmp(raw,ui_locale_language_text(ids[i],0)))return UI_L(ids[i]);
    return raw;
}
static const char *locale_ota_status(const char *raw,char *out,size_t size) {
    if(!ui_locale_english()||!size)return raw;
    const uint16_t ids[]={1123,1124,1125,1118,1113,1119,1126,1114,1116,1117,228,1120,1121,1122,1127,1115};
    size_t used=0;
    while(*raw&&used+1<size) {
        const char *value=raw;size_t take=1,skip=1;
        for(unsigned i=0;i<sizeof(ids)/sizeof(ids[0]);i++) {
            const char *zh=ui_locale_language_text(ids[i],0);size_t length=strlen(zh);
            if(!strncmp(raw,zh,length)){value=UI_L(ids[i]);take=strlen(value);skip=length;break;}
        }
        // Preserve complete UTF-8 characters for any unrecognized status text.
        if(value==raw){unsigned char lead=(unsigned char)*raw;take=skip=lead<0x80?1:(lead&0xe0)==0xc0?2:(lead&0xf0)==0xe0?3:4;if(strlen(raw)<take)take=skip=1;}
        if(take>=size-used)break;
        memcpy(out+used,value,take);used+=take;raw+=skip;
    }
    out[used]=0;return out;
}
#if defined(__GNUC__) && !defined(__clang__)
#pragma GCC pop_options
#endif

#if defined(__GNUC__) && !defined(__clang__)
#pragma GCC pop_options
#endif
