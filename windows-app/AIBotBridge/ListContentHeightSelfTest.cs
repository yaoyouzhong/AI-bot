namespace AIBotBridge;

// Actual common-control lifecycle, not a managed mock. No device or user
// profile writes; the delayed TAB5 fixture returns only isolated settings.
internal static class ListContentHeightSelfTest
{
    private sealed class LifecycleList : ListView
    {
        internal void RecreateForTest()=>RecreateHandle();
    }

    internal static void Run(Tab5DisplaySettings display)
    {
        foreach(bool prepopulated in new[]{true,false}){
            using var form=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new(-30000,-30000),ClientSize=new(480,400)};
            using var list=new LifecycleList{View=View.Details,HeaderStyle=ColumnHeaderStyle.None,CheckBoxes=true,Dock=DockStyle.Top};
            list.Columns.Add("Fixture",400);form.Controls.Add(list);
            if(prepopulated)list.Items.AddRange([new("First"),new("Second"),new("Third")]);
            int reserved=prepopulated?0:8,created=0;
            int Count()=>reserved>0?reserved:list.Items.Count;
            var fit=SettingsWindow.BindListContentHeight(list,Count);
            Check(!list.IsHandleCreated,"Initial estimate created a native handle");
            Check(list.MinimumSize.Height==SettingsWindow.ListContentHeight(list,Count(),false),"Initial reservation did not use safe estimate");
            // Deliberately call the shared safe helper at exactly the boundary
            // that crashed 09aa261f (managed items before native insertion).
            list.HandleCreated+=(_,_)=>{
                created++;
                Check(SettingsWindow.ListContentHeight(list,Count())>0,"HandleCreated lost the reserved item height");
            };
            form.Show();Settle();
            Check(created==1&&list.IsHandleCreated,"Real list did not create its native handle");
            if(prepopulated)CheckMeasured(list,Count());
            else {
                Check(list.Items.Count==0&&list.MinimumSize.Height==SettingsWindow.ListContentHeight(list,8,false),"Empty native list lost planned eight-row height");
                list.Items.AddRange([new("First"),new("Second"),new("Third")]);fit();Settle();CheckMeasured(list,8);
            }
            // Clear through the real Items collection and remeasure an empty
            // list, then repopulate before recreating its native handle.
            list.Items.Clear();reserved=0;fit();Settle();
            Check(list.MinimumSize.Height==0&&SettingsWindow.ListContentHeight(list,0)==0,"Empty list was not cleared");
            list.Items.AddRange([new("New first"),new("New second"),new("New third")]);fit();Settle();CheckMeasured(list,3);
            using var bigger=new Font(list.Font.FontFamily,list.Font.Size+3,list.Font.Style);
            list.Font=bigger;Settle();CheckMeasured(list,3);
            list.RecreateForTest();Settle();
            Check(created>=2&&list.Items.Count==3,"Native handle recreation lost data");
            CheckMeasured(list,3);
            Console.WriteLine($"LIST_CONTENT_HEIGHT_NATIVE dpi={list.DeviceDpi} prepopulated={prepopulated} recreated={created} height={list.MinimumSize.Height}");
            // A queued remeasure may be pending when the control closes.
            list.RecreateForTest();form.Close();Settle();
        }

        // Actual TAB5 editor with an outstanding read: the handle exists but
        // zero rows are loaded until the result arrives. Recompute from the
        // native rows, with no write or real device call.
        var waiting=new TaskCompletionSource<Tab5DisplaySettings>(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads=0,writes=0;
        using(var form=new Tab5DisplaySettingsForm((value,_)=>{
            if(value is not null){writes++;throw new InvalidOperationException("Unexpected save in read-only fixture");}
            reads++;return waiting.Task;
        })){
            form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);
            form.Show();Settle();
            var list=(ListView)form.Controls.Find("tab5-display-pages",true).Single();
            Check(reads==1&&list.Items.Count==0&&list.IsHandleCreated,"Delayed TAB5 fixture did not exercise an empty native list");
            Check(list.MinimumSize.Height==SettingsWindow.ListContentHeight(list,8,false),"Delayed TAB5 read lost eight-row reservation");
            waiting.SetResult(display);
            for(int i=0;i<100&&list.Items.Count!=8;i++)Settle();
            Settle();
            Check(list.Items.Count==8&&reads==1&&writes==0,"TAB5 delayed read lost rows or performed a write");
            CheckMeasured(list,8);
            form.Close();
        }
        Console.WriteLine("LIST_CONTENT_HEIGHT_LIFECYCLE_OK prepopulated HandleCreated; empty planned rows; clear/repopulate; font; recreated handle; delayed TAB5 read; zero writes");
    }

    private static void CheckMeasured(ListView list,int count)
    {
        Check(list.IsHandleCreated&&list.Items.Count>0,"Measurement fixture has no native rows");
        var rect=list.GetItemRect(0);int actual=Math.Max(list.Font.Height,rect.Height)*count+Math.Max(0,rect.Top)+Math.Max(4,list.Height-list.ClientSize.Height);
        Check(SettingsWindow.ListContentHeight(list,count)==actual&&list.MinimumSize.Height==actual,"Deferred list height does not match actual native row height");
        Check(list.Height>=actual&&list.GetItemRect(list.Items.Count-1).Bottom<=list.ClientSize.Height,"Native list height clips its measured rows");
    }

    private static void Settle(){for(int i=0;i<5;i++){Application.DoEvents();Thread.Sleep(15);}}
    private static void Check(bool pass,string message){if(!pass)throw new InvalidOperationException(message);}
}
