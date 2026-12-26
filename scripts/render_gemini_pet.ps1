# Original AI-bot artwork. Rebuild the shared RGB565 sprites and mirror from vector primitives.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies @('System.Drawing.Common','System.Drawing.Primitives','System.ComponentModel.Primitives','System.Collections','System.Runtime.InteropServices','System.Windows.Extensions','System.Private.Windows.Core','System.Private.Windows.GdiPlus') -TypeDefinition @"
using System;
using System.Text;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
public static class OrbitPet {
 static Color C(int v)=>Color.FromArgb(255,v>>16,(v>>8)&255,v&255);
 static Graphics g;
 static void Dot(int c,float x,float y,float w,float h){
   using(var b=new SolidBrush(C(c)))g.FillEllipse(b,x,y,w,h);
 }
 static void Capsule(float x,float y,float w,float h,float r,int a,int b){
   using(var p=new GraphicsPath()){
    float d=r*2;
    p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);
    p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);p.CloseFigure();
    using(var fill=new LinearGradientBrush(new RectangleF(x,y,w,h),C(a),C(b),75))g.FillPath(fill,p);
   }
 }
 static void Line(int c,float size,params PointF[] pts){
   using(var pen=new Pen(C(c),size)){pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;g.DrawLines(pen,pts);}
 }
 static void Frame(int i){
   bool work=i==2||i==3, done=i>=4;
   float wave=(i%2==0?1:-1);
   // Magnetic feet, pearl shell, two articulated aurora vanes.
   Dot(0x30416a,37,104,38,4);
   g.TranslateTransform(0,done?-4:work?wave*1.4f:0);
   for(int j=0;j<2;j++){
    var saved=g.Save();if(j==1){g.TranslateTransform(112,0);g.ScaleTransform(-1,1);}
    g.TranslateTransform(29,37);g.RotateTransform(-26+(work?wave*10:done?-12:0));
    Capsule(-9,-32,18,38,9,0xf6fcff,0x7c8ef7);
    Capsule(-5,-28,10,29,5,j==0?0x45fff0:0xffa4d9,0x835bfd);
    g.Restore(saved);
   }
   Capsule(34,72,44,27,13,0xffffff,0x83a5f5);
   Capsule(40,77,32,15,7,0x273462,0x131839);
   for(int k=0;k<3;k++)Dot(k==(work?i-1:1)?0x62fff0:0x777cf8,46+k*8,83,4,4);
   for(int j=0;j<2;j++){
    float x=j==0?21:78,y=done?(j==1?65-wave*5:79):work?78+wave*(j==0?4:-4):78;
    Capsule(x,y,13,17,6,0xf5feff,0x7d94e4);
    Dot(0x67fdfa,x+3,y+8,7,4);
   }
   Capsule(9,35,94,31,13,0x76f5ff,0x7557e9);
   Capsule(14,19,84,60,27,0xffffff,0x8cb5ff);
   Capsule(17,20,78,52,24,0xffffff,0xd5e3ff);
   Capsule(20,26,72,46,22,0x39426a,0x4555a1);
   Capsule(22,28,68,41,20,0x18224a,0x09132f);
   Line(0x414e83,2,new PointF(32,35),new PointF(38,32),new PointF(49,32));
   for(int j=0;j<2;j++){
    int x=j==0?40:72;int c=j==0?0x57f8ff:0xb1acff;
    if(done)Line(c,3.8f,new PointF(x-5,49),new PointF(x,44),new PointF(x+5,49));
    else if(i==1)Line(c,3,new PointF(x-4,49),new PointF(x+4,49));
    else {x+=work?(int)(wave*3):0;Capsule(x-4,40,8,15,4,0xf6ffff,c);Dot(0xffffff,x-2,41,4,4);}
    Dot(0xf094bb,j==0?30:74,55,8,3);
   }
   Line(0x9ceeff,2,new PointF(52,54),new PointF(56,57),new PointF(60,54));
   if(done||work){
    int x=done?94:55,y=done?19:11;
    int size=i%2==0?5:7;
    Line(0xffdf85,2.6f,new PointF(x-size,y),new PointF(x+size,y));
    Line(0xffdf85,2.6f,new PointF(x,y-size),new PointF(x,y+size));
   }
 }
 public static void Render(string dir){
   var h=new StringBuilder("#pragma once\n// Generated from scripts/render_gemini_pet.ps1. Original AI-bot Orbit, 112 x 112.\n#ifndef PROGMEM\n#define PROGMEM\n#endif\nstatic const uint16_t orbit_runs[] PROGMEM = {\n");
   int[] offsets=new int[7];int n=0;
   using(var atlas=new Bitmap(672,112)){
    for(int i=0;i<6;i++){
     using(g=Graphics.FromImage(atlas)){
      g.SmoothingMode=SmoothingMode.AntiAlias;g.TranslateTransform(112*i,0);Frame(i);
     }
     offsets[i]=n;
     for(int y=0;y<112;y++){
      int last=-1,length=0;
      for(int x=0;x<=112;x++){
       int pix=-1;
       if(x<112){var c=atlas.GetPixel(i*112+x,y);pix=c.A<104?0:((c.R>>3)<<11)|((c.G>>2)<<5)|(c.B>>3);}
       if(pix!=last&&length>0){h.Append(length+","+last+",");n+=2;length=0;}
       length++;last=pix;
      }
      h.AppendLine();
     }
    }
    offsets[6]=n;atlas.Save(Path.Combine(dir,"resources/gemini-orbit.png"),ImageFormat.Png);
   }
   h.Append("};\nstatic const uint32_t orbit_offsets[]={"+string.Join(",",offsets)+"};\n");
   h.Append("static inline unsigned orbit_frame(uint32_t ms,bool working,bool done){return working?2+(ms/240)%2:done?4+(ms/360)%2:(ms%3400<150);}\n");
   File.WriteAllText(Path.Combine(dir,"esp8266/src/GeminiOrbit.h"),h.ToString().Replace("\r\n","\n"));
 }
}
"@
[OrbitPet]::Render((Split-Path $PSScriptRoot -Parent))
