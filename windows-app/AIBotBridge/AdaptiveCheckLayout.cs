namespace AIBotBridge;

// Reflow existing controls; preserve their values, event handlers and draft identity.
internal static class AdaptiveCheckLayout
{
    internal static void Attach(TableLayoutPanel grid, params CheckBox[] boxes)
    {
        bool fitting=false;
        void Fit()
        {
            if(fitting||grid.IsDisposed)return;fitting=true;grid.SuspendLayout();
            try {
                int available=Math.Max(80,grid.ClientSize.Width-grid.Padding.Horizontal);
                int natural=boxes.Max(box=>TextRenderer.MeasureText(box.Text,box.Font).Width+box.Font.Height+24+box.Margin.Horizontal);
                int columns=boxes.Length>1&&available>=natural*2+12?2:1;
                grid.ColumnCount=columns;grid.RowCount=(boxes.Length+columns-1)/columns;
                grid.ColumnStyles.Clear();grid.RowStyles.Clear();
                for(int i=0;i<columns;i++)grid.ColumnStyles.Add(new(SizeType.Percent,100f/columns));
                for(int i=0;i<grid.RowCount;i++)grid.RowStyles.Add(new(SizeType.AutoSize));
                for(int i=0;i<boxes.Length;i++) {
                    var box=boxes[i];grid.SetCellPosition(box,new(i%columns,i/columns));
                    int width=Math.Max(60,available/columns-box.Margin.Horizontal);
                    int textWidth=Math.Max(1,width-box.Font.Height-12);
                    int height=TextRenderer.MeasureText(box.Text,box.Font,new Size(textWidth,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height;
                    box.AutoSize=false;box.Anchor=AnchorStyles.Left;box.Size=new(width,Math.Max(box.Font.Height+8,height+8));
                }
            }finally{grid.ResumeLayout(true);fitting=false;}
        }
        grid.ClientSizeChanged+=(_,_)=>Fit();grid.DpiChangedAfterParent+=(_,_)=>Fit();
        foreach(var box in boxes){box.TextChanged+=(_,_)=>Fit();box.FontChanged+=(_,_)=>Fit();}
        Fit();
    }
}
