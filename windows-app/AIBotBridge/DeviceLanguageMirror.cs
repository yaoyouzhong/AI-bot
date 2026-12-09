namespace AIBotBridge;
internal static class DeviceLanguageMirror
{
    internal static void Text(Graphics g,string text,int x,int y,int font,ushort color=0xC618) {
        var pixels=DeviceAscii.Raster(text,font,color);int width=DeviceAscii.Width(text,font);
        using var brush=new SolidBrush(Color.FromArgb(((color>>11)&31)*255/31,((color>>5)&63)*255/63,(color&31)*255/31));
        for(int py=0;py<DeviceAscii.Height(font);py++)for(int px=0;px<width;px++)if(pixels[py*width+px]!=0)g.FillRectangle(brush,x+px,y+py,1,1);
    }
    internal static void Weather(Graphics g,StatusSnapshot status) {
        g.FillRectangle(Brushes.Black,136,0,104,52);g.FillRectangle(Brushes.Black,0,115,240,32);
        if(status.Weather is not {} weather) {g.Clear(Color.Black);string empty="Set weather city in tray";Text(g,empty,(240-DeviceAscii.Width(empty,2))/2,102,2);return;}
        string aqi=weather.AirQualityIndex is int value?"AQI "+value.ToString(System.Globalization.CultureInfo.InvariantCulture):"AQI --";
        Text(g,aqi,136,2,DeviceAscii.Width(aqi,2)<=100?2:1);
        Text(g,weather.Stale?"Cached":"",136,22,1);Text(g,DeviceAscii.Condition(weather.WeatherCode),136,36,1);
        var local=WeatherMirrorRenderer.LocalTime(status);
        Text(g,status.EpochUtc>0?DeviceAscii.Weekday(local.DayOfWeek)+" "+local.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture):"Date unavailable",14,120,2);
    }
    internal static void Saver(Graphics g,StatusSnapshot status) {
        var local=DateTimeOffset.FromUnixTimeSeconds(status.EpochUtc).AddSeconds(status.UtcOffsetSeconds);var origin=ScreenSaverRenderer.Position(status.EpochUtc);
        g.FillRectangle(Brushes.Black,0,origin.Y+86,240,53);
        int center=origin.X+(204+(local.Hour/10==1?33:0))/2;
        string date=status.EpochUtc>0?local.ToString("MM-dd",System.Globalization.CultureInfo.InvariantCulture):"-- --";
        int dateWidth=DeviceAscii.Width(date,4),left=center-(dateWidth+10+50)/2;
        Text(g,date,left,origin.Y+86,4);Text(g,status.EpochUtc>0?DeviceAscii.Weekday(local.DayOfWeek):"---",left+dateWidth+10,origin.Y+86,4,0xFFE0);
        var lunar=status.EpochUtc>0?LunarDate.Format(local.Date,"en"):"";Text(g,lunar,center-DeviceAscii.Width(lunar,2)/2,origin.Y+115,2);
        if(status.EpochUtc==0){g.FillRectangle(Brushes.Black,origin.X,origin.Y,204,78);Text(g,"--:--",(240-DeviceAscii.Width("--:--",4))/2,origin.Y+20,4,0x07FF);}
    }
}
