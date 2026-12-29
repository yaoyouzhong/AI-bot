namespace AIBotBridge;

internal static class PetGuideSelfTest
{
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var store=new PetAnimationStore(Path.Combine(directory,"fixtures"));
        var codex=store.Selection("codex");
        var claude=store.Selection("claude");
        int changes=0;
        UiText.Initialize("zh-CN");
        using var window=new DeviceAppearanceForm("plant",_=>changes++,_=>changes++,_=>changes++,_=>changes++,store);
        window.ShowInTaskbar=false;window.StartPosition=FormStartPosition.Manual;window.Location=new(-25000,-25000);
        window.Show();
        void Layout(){window.PerformLayout();for(int i=0;i<4;i++)Application.DoEvents();}
        Layout();
        T Find<T>(string name) where T:Control=>(T)window.Controls.Find(name,true).Single();
        var guide=Find<PetGuidePreview>("pet-guide");
        var pause=Find<Button>("guide-pause");
        void Check(bool ok,string what){if(!ok)throw new InvalidOperationException("Pet guide: "+what);}
        void Capture(string name){
            Layout();
            using var image=new Bitmap(window.Width,window.Height);
            window.DrawToBitmap(image,new(Point.Empty,window.Size));
            image.Save(Path.Combine(directory,name+".png"));
            Check(!((FlowLayoutPanel)guide.Parent!).HorizontalScroll.Visible,"horizontal scrolling "+name);
            Check(guide.Width>0&&guide.Right<=guide.Parent!.ClientSize.Width,"guide overflow "+name);
        }
        if(guide.Paused)pause.PerformClick();
        Capture("zh-live");
        Check(guide.Playing,"play");
        pause.PerformClick();Check(!guide.Playing&&guide.Paused,"pause");
        foreach(var lang in new[]{"zh-CN","en"}){
            UiText.Apply(lang);
            foreach(var pose in Enum.GetValues<PetGuidePreview.Pose>()){
                string key=pose.ToString().ToLowerInvariant();
                var option=Find<RadioButton>("guide-"+key);
                option.PerformClick();Layout();
                Check(guide.State==pose&&option.Checked&&guide.Paused&&option.Text==UiText.Get("appearance."+key),"selection "+key);
                Capture(lang+"-"+key);
                Check(TextRenderer.MeasureText(option.Text,option.Font).Width<=option.Width,"clipped "+key);
                using var a=new Bitmap(540,174);using var b=new Bitmap(540,174);
                using(var g=Graphics.FromImage(a))guide.Draw(g,a.Size,0);
                using(var g=Graphics.FromImage(b))guide.Draw(g,b.Size,pose==PetGuidePreview.Pose.Working?240:480);
                for(int i=0;i<3;i++){
                    bool changed=false;
                    for(int y=0;y<140&&!changed;y++)
                        for(int x=i*180;x<(i+1)*180;x++)if(a.GetPixel(x,y)!=b.GetPixel(x,y)){changed=true;break;}
                    Check(changed,$"no motion in {key} slot {i}");
                }
            }
        }
        pause.PerformClick();Check(guide.Playing,"resume");
        window.Hide();Check(!guide.Playing,"timer after hide");
        window.Show();Check(guide.Playing,"timer after reopen");
        window.Size=window.MinimumSize;Capture("en-narrow");
        UiText.Apply("zh-CN");Capture("zh-narrow");
        Check(changes==0&&Find<ComboBox>("appearance-animation").SelectedIndex==2&&
            ReferenceEquals(codex,store.Selection("codex"))&&ReferenceEquals(claude,store.Selection("claude")),"preview changed settings");
        window.Close();Check(guide.IsDisposed&&!guide.Playing,"timer after close");
        Console.WriteLine("PET_GUIDE_OK 3 pets / 3 poses / 2 languages / pause-resume / hide-close / no writes");
    }
}
