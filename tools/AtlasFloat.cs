using System;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;

partial class AtlasFloat : Form {
    internal readonly Panel bar=new Panel{Height=30,Dock=DockStyle.Top,BackColor=Color.FromArgb(15,33,49)};
    internal readonly Label title=new ContrastLabel{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,ForeColor=Color.WhiteSmoke,UseMnemonic=false};
    internal readonly Button pin=Chip("Overlay on",89);
    internal readonly Button close=Chip("×",30);
    internal readonly Label grip=new ContrastLabel{Text="◢",ForeColor=Color.SlateGray,Cursor=Cursors.SizeNWSE,AutoSize=false,Size=new Size(17,17),TextAlign=ContentAlignment.MiddleRight};
    internal bool manual;
    internal int requestedHeight;
    internal static Button Chip(string text,int w){
        var b=new GlassButton{Text=text,Width=w,Dock=DockStyle.Right,FlatStyle=FlatStyle.Flat,ForeColor=Color.WhiteSmoke,BackColor=Color.FromArgb(27,51,70),Cursor=Cursors.Hand,TabStop=true};
        b.FlatAppearance.BorderSize=0;return b;
    }
    Point origin;
    Size initial;
    internal AtlasFloat(string name,bool pinned=true){
        Text=name;Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle=FormBorderStyle.None;TopMost=pinned;ShowInTaskbar=true;StartPosition=FormStartPosition.CenterScreen;
        MinimumSize=new Size(275,103);BackColor=Color.FromArgb(7,23,34);DoubleBuffered=true;
        var logo=new PictureBox{Width=32,Padding=new Padding(5),Dock=DockStyle.Left,SizeMode=PictureBoxSizeMode.Zoom,Image=Icon.ToBitmap()};
        title.Text=name.Replace("Entropia Atlas | ","").Replace("Atlas | ","");
        bar.Controls.AddRange(new Control[]{title,logo,pin,close});
        Controls.Add(bar);Controls.Add(grip);
        close.Click+=(s,e)=>Close();
        pin.Click+=(s,e)=>{TopMost=!TopMost;PaintPin();};PaintPin();
        DragHandle(title);DragHandle(logo);if(Picker.current!=null){logo.Visible=false;Picker.current.Attach(bar,true);title.BringToFront();}
        grip.MouseDown+=(s,e)=>{origin=Cursor.Position;initial=Size;};
        grip.MouseMove+=(s,e)=>{if(e.Button==MouseButtons.Left){
            manual=true;requestedHeight=initial.Height+Cursor.Position.Y-origin.Y;Size=new Size(initial.Width+Cursor.Position.X-origin.X,requestedHeight);
        }};
        SizeChanged+=(s,e)=>PlaceGrip();
        Shown+=(s,e)=>PlaceGrip();
    }
    internal void Extra(Button b){bar.Controls.Add(b);bar.Controls.SetChildIndex(b,1);}
    internal void PlaceGrip(){grip.Location=new Point(ClientSize.Width-17,ClientSize.Height-17);grip.BringToFront();}
    internal void PaintPin(){pin.Text=TopMost?"Overlay on":"Overlay off";pin.ForeColor=TopMost?Color.FromArgb(203,210,222):Color.LightGray;pin.AccessibleName=pin.Text;}
    internal void DragHandle(Control c){
        c.Cursor=Cursors.SizeAll;
        c.MouseDown+=(s,e)=>{var f=c.FindForm();if(f!=null)origin=new Point(Cursor.Position.X-f.Left,Cursor.Position.Y-f.Top);};
        c.MouseMove+=(s,e)=>{var f=c.FindForm();if(e.Button==MouseButtons.Left&&f!=null)f.Location=new Point(Cursor.Position.X-origin.X,Cursor.Position.Y-origin.Y);};
    }
    internal void Fit(int height){
        if(manual||WindowState!=FormWindowState.Normal)return;
        var screen=Screen.FromControl(this).WorkingArea;
        Height=Math.Min(screen.Height-10,height);
        if(Visible&&Bottom>screen.Bottom)Top=Math.Max(screen.Top,screen.Bottom-Height);
    }
    internal void Beside(Control c){
        StartPosition=FormStartPosition.Manual;
        var a=Screen.FromControl(c).WorkingArea;var pt=c.PointToScreen(Point.Empty);
        Location=new Point(Math.Max(a.Left,Math.Min(a.Right-Width,pt.X+35)),Math.Max(a.Top,Math.Min(a.Bottom-Height,pt.Y+32)));
    }
}

// Clip the content without reserving a native scrollbar gutter.
class HuntViewport : Panel {
    internal readonly Panel page=new Panel();
    internal readonly Panel thumb=new Panel{Width=3,BackColor=Color.Gold,Cursor=Cursors.Hand};
    int anchor,start;
    int Limit {get{return Math.Max(0,page.Height-Height);}}
    internal HuntViewport(){
        Controls.AddRange(new Control[]{thumb,page});
        thumb.MouseDown+=(s,e)=>{anchor=Cursor.Position.Y;start=-page.Top;};
        thumb.MouseMove+=(s,e)=>{
            if(thumb.Capture&&e.Button==MouseButtons.Left)
                ScrollTo(start+(int)((Cursor.Position.Y-anchor)*(double)Limit/Math.Max(1,Height-thumb.Height)));
        };
    }
    internal void LayoutPage(int height){
        page.Size=new Size(Width-(height>Height?3:0),Math.Max(height,Height));
        thumb.Height=Math.Min(Math.Max(8,Height*Height/Math.Max(1,page.Height)),Math.Max(1,Height-2));
        thumb.Visible=Limit>0;
        ScrollTo(-page.Top);
    }
    internal void ScrollTo(int offset){
        page.Top=-Math.Max(0,Math.Min(offset,Limit));
        thumb.Location=new Point(Width-3,(int)(-page.Top*(double)(Height-thumb.Height)/Math.Max(1,Limit)));
    }
    protected override void OnMouseWheel(MouseEventArgs e){
        int before=page.Top;
        ScrollTo(-before-Math.Sign(e.Delta)*Math.Max(1,Math.Abs(e.Delta)*Math.Min(40,Height)/120));
        if(before==page.Top)base.OnMouseWheel(e);
        else if(e is HandledMouseEventArgs)((HandledMouseEventArgs)e).Handled=true;
    }
}

partial class HuntFloat : AtlasFloat {
    static readonly string[] legacy={"Returns","Combat","Loadouts","Buff","Last drop","Loot value","Running returns","Loot chart","Hunt loot"};
    internal readonly AtlasFloat[] parts=new AtlasFloat[names.Length];
    internal readonly Panel[] cards=new Panel[names.Length];
    internal readonly Button addBuff=Chip("+ Add buff",86);
    internal readonly ContextMenuStrip buffs=new ContextMenuStrip();
    internal void SetBuffs(string[] options){
        buffs.Close();
        while(buffs.Items.Count>0)buffs.Items[0].Dispose();
        addBuff.Enabled=options!=null&&options.Length>=4;
        if(!addBuff.Enabled)return;
        var pills=new ToolStripMenuItem("Pills");
        var food=new ToolStripMenuItem("Food");
        var pinned=new ToolStripMenuItem("Favorites");var carry=new ToolStripMenuItem("Already active · time left");
        for(int i=1;i+2<options.Length;i+=3){
            string key=options[i]+"|"+options[i+1];
            string name=Uri.UnescapeDataString(options[i+1]).Replace("&","&&");
            EventHandler activate=(o,e)=>send("useBuff|"+key);if(options[i]=="pill")carry.DropDownItems.Add(name,null,(s,e)=>send("carry|"+key.Substring(5)));
            (options[i]=="pill"?pills:food).DropDownItems.Add(name,null,activate);
            if(options[i+2]=="1")pinned.DropDownItems.Add(name,null,activate);
        }
        if(pinned.HasDropDownItems)buffs.Items.Add(pinned);else pinned.Dispose();
        buffs.Items.Add(pills);buffs.Items.Add(food);buffs.Items.Add(carry);
    }
    internal readonly Label[] data=new Label[names.Length];
    readonly ToolStripMenuItem[] choices=new ToolStripMenuItem[names.Length];
    internal readonly HuntViewport area=new HuntViewport();
    internal readonly HuntViewport[] bodies=new HuntViewport[names.Length];
    readonly int[] sizes=new int[names.Length];
    readonly Panel[] edges=new Panel[names.Length];
    readonly Label state=new ContrastLabel{ForeColor=Color.Gold,AutoEllipsis=true,UseMnemonic=false};
    readonly List<Button> actions=new List<Button>();
    readonly Action<string> send;
    readonly bool compact;
    int mask=-1;
    bool arranging;
    static readonly string[] labels={"TT return","Net PED","Loot PED","Spend PED","Last mob DPS","Damage / PEC","Critical %","Hunt DPS","Est. kills","Damage","HP healed","Heal events","Deaths",
        "Attacks","Hits","Critical hits","Dodged","Evaded","Deflected","Missed","Hit rate","Crit rate","Damage dealt","Peak hit","Mean critical",
        "Incoming","Hits taken","Crits taken","You dodged","You evaded","You deflected","Enemy missed","Hit taken %","Crit taken %","Damage taken","Peak taken","Mean crit taken","Blocks (0 damage)","Blocked criticals","Block rate"};
    static readonly string[] names=Names();
    internal bool[] selected=new bool[labels.Length];
    internal readonly AtlasFloat[] tiles=new AtlasFloat[labels.Length];
    readonly MetricBox[] cells=new MetricBox[labels.Length];
    readonly ToolStripMenuItem[] toggles=new ToolStripMenuItem[labels.Length];
    readonly MetricBox[] totals=new MetricBox[10];
    readonly LootTable loot=new LootTable();
    internal void Loot(string rows){loot.SetRows(rows);}
    readonly LiveChart chart=new LiveChart();
    readonly ContextMenuStrip[] fields={new ContextMenuStrip(),new ContextMenuStrip()};
    string preference;
    bool live;
    internal void Metrics(string[] values){
        if(values.Length!=labels.Length+2)return;
        live=true;
        chart.Series(values[1]);
        for(int i=0;i<cells.Length;i++)cells[i].Text=values[i+2];
    }
    void SaveFields(){
        if(preference==null)return;
        try{System.IO.File.WriteAllText(preference,string.Concat(Array.ConvertAll(selected,x=>x?"1":"0")));}catch(System.IO.IOException){}catch(UnauthorizedAccessException){}
    }
    internal void SelectStat(int id,bool on){
        selected[id]=on;toggles[id].Checked=on;
        if(!on&&tiles[id]!=null)Tile(id,false);
        SaveFields();Arrange();
    }
    internal void Tile(int id,bool detach){
        var box=cells[id];int section=id<4?0:1;
        if(detach){
            if(tiles[id]!=null)return;
            var f=new AtlasFloat("Atlas | "+labels[id],TopMost);
            f.MinimumSize=new Size(158,82);f.Size=new Size(186,95);f.title.Text="";f.bar.Height=24;
            f.Beside(box);tiles[id]=f;f.Controls.Add(box);box.Dock=DockStyle.Fill;box.SendToBack();
            f.PlaceGrip();if(mid)f.FillLevel(fill);else f.Opacity=Opacity;
            f.FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;BeginInvoke(new Action(()=>{if(!IsDisposed&&tiles[id]==f)SelectStat(id,false);}));}};
            f.Show();
        }else if(tiles[id]!=null){
            var old=tiles[id];tiles[id]=null;box.Dock=DockStyle.None;bodies[section].page.Controls.Add(box);old.Dispose();
        }
        Arrange();
    }
    void InitMetrics(bool test){
        if(!test)preference=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EntropiaAtlas",compact?"hud-stats.txt":"panel-stats.txt");
        string saved="";
        try{if(preference!=null&&System.IO.File.Exists(preference))saved=System.IO.File.ReadAllText(preference);}catch(System.IO.IOException){}catch(UnauthorizedAccessException){}
        if(saved.Length==37)saved=saved.PadRight(labels.Length,'0');
        legacyStats=saved.Length==labels.Length;
        for(int i=0;i<labels.Length;i++){
            int id=i,section=i<4?0:1;
            var group=fields[section];
            if(i==4||i==13||i==25){
                if(i!=4)group.Items.Add(new ToolStripSeparator());
                group.Items.Add(i==4?"HUNT":i==13?"YOUR ATTACKS":"INCOMING").Enabled=false;
            }
            selected[i]=saved.Length==labels.Length?saved[i]=='1':i<7;
            var option=toggles[i]=new ToolStripMenuItem(labels[i]){Checked=selected[i]};
            option.Click+=(s,e)=>SelectStat(id,!selected[id]);group.Items.Add(option);
            var box=cells[i]=new MetricBox(labels[i]);
            bodies[section].page.Controls.Add(box);
            var config=new ContextMenuStrip();box.ContextMenuStrip=config;
            var pop=config.Items.Add("Pop out",null,(s,e)=>Tile(id,tiles[id]==null));
            config.Opening+=(s,e)=>pop.Text=tiles[id]==null?"Pop out "+labels[id]:"Dock "+labels[id];
            config.Items.Add("Hide "+labels[i],null,(s,e)=>SelectStat(id,false));
            config.Items.Add("Choose stats…",null,(s,e)=>group.Show(Cursor.Position));
            box.DoubleClick+=(s,e)=>Tile(id,tiles[id]==null);
            box.Disposed+=(s,e)=>config.Dispose();
        }
        for(int i=0;i<2;i++){
            int section=i;
            var pick=Chip("Stats ▾",56);pick.Dock=DockStyle.None;pick.Height=compact?21:24;
            cards[i].Controls.Add(pick);
            pick.Click+=(s,e)=>fields[section].Show(pick,0,pick.Height);
            cards[i].Resize+=(s,e)=>pick.Location=new Point(cards[section].Width-127,1);
            cards[i].Controls[0].Width=62;
        }
        bodies[7].page.Controls.Add(chart);bodies[8].page.Controls.Add(loot);
        var captions=new[]{"Loot TT","Markup PED","Est. sale PED","Sale / TT","TT return","Incl. markup","Spend PED","Loot PED","Net PED","Net incl. MU"};
        for(int j=0;j<totals.Length;j++){
            totals[j]=new MetricBox(captions[j]);totals[j].Cursor=Cursors.Default;
            bodies[j<4?5:6].page.Controls.Add(totals[j]);
        }
        FormClosed+=(s,e)=>{foreach(var t in tiles)if(t!=null)t.Dispose();foreach(var m in fields)m.Dispose();};
    }
    int Grid(int section,int width){
        int count=0;
        for(int i=section==0?0:4;i<(section==0?4:labels.Length);i++){
            cells[i].Visible=selected[i];
            if(tiles[i]!=null){tiles[i].Visible=Visible&&selected[i]&&(mask&(1<<section))!=0;continue;}
            if(selected[i])count++;
        }
        if(count==0){data[section].Text="Choose stats or dock a tile";data[section].Visible=true;data[section].SetBounds(5,0,width-10,23);return 24;}
        int cols=Math.Max(1,Math.Min(count,width/(compact?94:104)));
        if(count==4&&cols==3)cols=2;
        int n=0,h=(compact?41:48)+Math.Max(0,data[section].Font.Height-20);
        for(int i=section==0?0:4;i<(section==0?4:labels.Length);i++)if(selected[i]&&tiles[i]==null){
            int x=n%cols*width/cols;
            cells[i].Font=data[section].Font;
            cells[i].SetBounds(x,n/cols*h,(n%cols+1)*width/cols-x-3,h-3);n++;
        }
        return ((n+cols-1)/cols)*h;
    }
    internal HuntFloat(bool hud,Action<string> dispatch,bool test=false):base(hud?"Atlas | Compact HUD":"Atlas | Hunt"){
        send=dispatch;compact=hud;Width=hud?310:460;MinimumSize=new Size(hud?210:260,82);
        if(hud){bar.Height=24;pin.Width=78;close.Width=24;title.Text="";}
        var menu=new ContextMenuStrip();ContextMenuStrip=menu;
        var modules=Chip("Panels ▾",hud?65:75);Extra(modules);
        modules.Click+=(s,e)=>menu.Show(modules,0,modules.Height);
        Controls.Add(area);Controls.Add(state);
        for(int i=0;i<names.Length;i++){
            int id=i;
            var option=new ToolStripMenuItem(names[i]);choices[i]=option;if(i<9)menu.Items.Add(option);
            option.Click+=(s,e)=>{if(mid)ToggleCard(id);else send("module"+id);};
            var card=new Panel{ContextMenuStrip=menu};cards[i]=card;area.page.Controls.Add(card);
            var body=bodies[i]=new HuntViewport();
            var edge=edges[i]=new Panel{Cursor=Cursors.SizeNS,AccessibleName="Drag to resize, double-click to fit"};
            edge.Paint+=(o,e)=>e.Graphics.DrawLine(Pens.SlateGray,edge.Width/2-9,3,edge.Width/2+9,3);
            int down=0,original=0;
            edge.MouseDown+=(o,e)=>{down=Cursor.Position.Y;original=card.Height;};
            edge.MouseMove+=(o,e)=>{
                if(edge.Capture&&e.Button==MouseButtons.Left)ResizeCard(id,original+Cursor.Position.Y-down);
            };
            edge.DoubleClick+=(o,e)=>{edge.Capture=false;ResizeCard(id,0);};
            var head=new ContrastLabel{Text=names[i],ForeColor=Color.Gainsboro,TextAlign=ContentAlignment.MiddleLeft,Cursor=Cursors.Hand};
            head.SetBounds(9,2,100,24);head.DoubleClick+=(s,e)=>Detach(id);
            var pop=Chip("Pop out",67);pop.Dock=DockStyle.None;pop.Height=24;
            pop.BackColor=Color.Transparent;pop.ForeColor=head.ForeColor;
            pop.FlatAppearance.MouseOverBackColor=Color.FromArgb(22,255,255,255);
            pop.Click+=(s,e)=>Detach(id);
            var value=new ContrastLabel{UseMnemonic=false,ForeColor=Color.WhiteSmoke,AutoEllipsis=true};data[i]=value;
            body.page.Controls.Add(value);card.Controls.AddRange(new Control[]{head,pop,body,edge});
            if(id==6)head.Width=128;
            if(id==3){
                head.Width=60;addBuff.Dock=DockStyle.None;addBuff.SetBounds(75,2,86,24);
                addBuff.Enabled=false;addBuff.Click+=(o,e)=>buffs.Show(addBuff,0,addBuff.Height);
                card.Controls.Add(addBuff);
            }
            if(compact){
                head.SetBounds(5,0,id==3?35:110,19);pop.Height=23;pop.Width=67;
                if(id==3){addBuff.Text="+ Buff";addBuff.SetBounds(41,0,62,23);}
            }
            card.Resize+=(s,e)=>{pop.Left=card.ClientSize.Width-pop.Width-2;};
        }
        InitMetrics(test);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Choose return stats…",null,(s,e)=>fields[0].Show(Cursor.Position));
        menu.Items.Add("Choose combat stats…",null,(s,e)=>fields[1].Show(Cursor.Position));
        menu.Items.Add("Reattach all",null,(s,e)=>DockAll());
        menu.Items.Add("Fit to contents",null,(s,e)=>{FitCards();});
        Resize+=(s,e)=>Arrange();
        FormClosed+=(s,e)=>{menu.Dispose();buffs.Dispose();foreach(var f in parts)if(f!=null)f.Dispose();};
    }
    internal void FitCards(){
        Array.Clear(sizes,0,sizes.Length);manual=false;if(mid)SaveBoard();
        foreach(var f in parts)if(f!=null)f.manual=false;
        Arrange();
    }
    internal void ResizeCard(int i,int h){
        sizes[i]=h==0?0:Math.Min(Screen.FromControl(this).WorkingArea.Height,Math.Max(compact?48:57,h));if(mid)SaveBoard();
        Arrange();
    }
    internal void DockAll(){for(int j=0;j<tiles.Length;j++)if(tiles[j]!=null)Tile(j,false);for(int i=0;i<names.Length;i++)if(parts[i]!=null)Detach(i);}
    internal void Detach(int i){
        var card=cards[i];var old=parts[i];
        if(old!=null){
            if(old.manual)sizes[i]=card.Height;parts[i]=null;area.page.Controls.Add(card);old.Dispose();
        }else{
            var f=new AtlasFloat("Atlas | "+(mid?Caption(i):names[i]),TopMost){Width=Math.Max(300,card.Width),BackColor=BackColor,Opacity=Opacity};
            if(mid)f.FillLevel(fill);
            if(sizes[i]>0){f.MinimumSize=new Size(compact?210:255,90);f.manual=true;f.Height=sizes[i]+44;}
            f.Beside(card);parts[i]=f;f.Controls.Add(card);
            f.Resize+=(s,e)=>Arrange();
            f.FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;BeginInvoke(new Action(()=>{if(!IsDisposed&&parts[i]==f){Detach(i);if(mid){shown[i]=false;SaveBoard();Arrange();}else if((mask&(1<<i))!=0)send("module"+i);}}));}};
        }
        if(mid)card.Controls[1].Text=parts[i]==null?"↗":"↙";else card.Controls[1].Text=parts[i]==null?"Pop out":"Dock";
        Arrange();
    }
    int SizeCard(int i,int w,AtlasFloat floating=null){
        var l=data[i];var card=cards[i];
        if(mid&&ink[i]!=null)return SizeInk(i,w,floating);
        int inset=compact?5:9;
        if(i==0||i==1){
            var text=(string)l.AccessibleDescription;
            if(text!=null)l.Text=TextRenderer.MeasureText(text,l.Font).Width>w-22?text.Replace("     ","\n"):text;
        }
        
        int h=TextRenderer.MeasureText(l.Text.Length==0?"—":l.Text,l.Font,new Size(w-2*inset,30000),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+2;
        int header=mid?(compact?32:36):compact?23:29,y=0;
        if(i==2)foreach(var b in actions){
            int bh=Math.Max(29,b.GetPreferredSize(new Size(w-18,0)).Height);
            b.SetBounds(9,y,w-18,bh);y+=bh+3;
        }
        l.SetBounds(inset,y,w-2*inset,h);
        y+=h;
        if(live&&i<2){l.Visible=false;y=Grid(i,w-4);}
        if(live&&(i==5||i==6)){
            var values=(mid?l.AccessibleDescription:l.Text).Split('~');int count=i==5?4:6;
            for(int j=0;j<count;j++){
                var cell=totals[(i==5?0:4)+j];cell.Visible=values.Length==count+1;
                if(values.Length!=count+1)continue;
                int cols=w>=350&&count==6?3:2,cw=(w-4)/cols;
                if(j==0){
                    l.Text=values[0];
                    y=TextRenderer.MeasureText(l.Text,SystemFonts.MessageBoxFont,new Size(w-12,500),TextFormatFlags.WordBreak).Height+5;
                    l.Font=SystemFonts.MessageBoxFont;l.Tag=null;l.SetBounds(5,0,w-10,y);
                }
                cell.Text=values[j+1];cell.SetBounds(2+j%cols*cw,y+j/cols*43,cw-3,40);
                if(j==count-1)y+=count/cols*43;
            }
        }
        if(i==8){
            l.Visible=false;
            y=loot.ContentHeight;loot.SetBounds(1,0,w-6,y);
        }
        if(i==7){
            l.Visible=false;
            y=Math.Max(65,(floating!=null&&floating.manual?floating.Height-44:sizes[i]>0?sizes[i]:compact?120:151)-header-7);
            chart.SetBounds(1,0,w-5,y);
        }
        int need=header+y+7;
        if(i==2||i==4||i==8)need=Math.Min(need,Math.Min(compact?205:420,Screen.FromControl(this).WorkingArea.Height-110));
        int height=sizes[i]>0?sizes[i]:need;
        if(floating!=null){
            floating.MinimumSize=new Size(compact?210:255,44+(compact?48:57));
            floating.Fit(need+44);height=floating.Height-44;
        }
        edges[i].Visible=floating==null;
        edges[i].SetBounds(0,height-7,w,7);
        bodies[i].SetBounds(0,header,w,Math.Max(1,height-header-(floating==null?7:0)));
        bodies[i].LayoutPage(y);
        return height;
    }
    int CountDocked(){
        int count=0;for(int i=0;i<9;i++)if(parts[i]==null&&(mask&(1<<i))!=0)count++;
        return count;
    }
    internal void Arrange(){
        if(arranging||mask<0||IsDisposed)return;
        if(mid){BoardLayout();return;}
        arranging=true;
        try{
            int w=ClientSize.Width;
            int top=compact?42:58,gap=compact?2:6;
            state.SetBounds(compact?5:10,compact?24:32,w-(compact?10:20),compact?17:24);
            int cols=Math.Min(Math.Max(1,CountDocked()),compact?Math.Max(1,Math.Min(5,w/246)):w>=550?2:1);
            int cw=(w-(compact?10:16))/cols;
            int[] heights=new int[cols];
            for(int i=0;i<9;i++){
                var c=cards[i];bool on=(mask&(1<<i))!=0;c.Visible=on;
                var f=parts[i];
                if(f!=null){
                    if(on){
                        int h=SizeCard(i,f.Width-12,f);
                        c.SetBounds(6,32,f.Width-12,h);
                        f.PlaceGrip();
                    }
                    f.Visible=on&&Visible;
                }else if(on){
                    int col=0;for(int j=1;j<cols;j++)if(heights[j]<heights[col])col=j;
                    int h=SizeCard(i,cw-gap);
                    c.SetBounds((compact?0:4)+col*cw,heights[col],cw-gap,h);
                    heights[col]+=h+gap;
                }
            }
            int total=0;foreach(int column in heights)total=Math.Max(total,column);
            if(compact){
                int fit=total+top+4;
                Height=Math.Min(Screen.FromControl(this).WorkingArea.Height-10,manual&&requestedHeight>0?Math.Min(fit,requestedHeight):fit);
            }else Fit(total+74);
            area.SetBounds(compact?3:4,top,w-(compact?6:8),Math.Max(20,Height-top-(compact?4:15)));
            area.LayoutPage(total);
            if(compact)grip.BackColor=BackColor;
            PlaceGrip();
        }finally{arranging=false;}
    }
    internal void RefreshData(string[] a){
        if(a.Length<14||IsDisposed)return;
        int n,pt,alpha;
        if(!int.TryParse(a[1],out n)||!int.TryParse(a[2],out pt)||!int.TryParse(a[3],out alpha))return;
        if(!System.Text.RegularExpressions.Regex.IsMatch(a[4]+a[5],"^#[a-fA-F0-9]{6}#[a-fA-F0-9]{6}$"))return;
        mask=n;
        if(mid){textOffset=Math.Max(-1,Math.Min(3,pt-11));SyncBoard(n,alpha);}
        for(int t=0;t<tiles.Length;t++)if(tiles[t]!=null)tiles[t].Visible=(n&(t<4?1:2))!=0&&selected[t];
        pt=Math.Max(9,Math.Min(16,pt));if(!mid)BackColor=ColorTranslator.FromHtml(a[4]);
        var accent=ColorTranslator.FromHtml(a[5]);if(!mid)Opacity=Math.Max(0,Math.Min(100,alpha))/100.0;
        state.Text=a[6];
        for(int i=0;i<9;i++){
            choices[i].Checked=(mask&(1<<i))!=0;
            if(!mid)cards[i].BackColor=ControlPaint.Light(BackColor,.07f);
            var l=data[i];l.ForeColor=i==0?accent:Color.WhiteSmoke;
            if(compact)pt=Math.Min(pt,10);
            if(!(live&&(i==5||i==6))&&l.Font.Size!=pt){var prev=l.Font;l.Font=new Font("Segoe UI Semibold",pt);if(l.Tag!=null)prev.Dispose();l.Tag=true;}
            l.Text=i>=7||a[i+7].Length==0?"—":a[i+7];
            if(i==0||i==1||i==5||i==6)l.AccessibleDescription=l.Text;
            if(i==3)l.Text=l.Text.Replace("  /  ","\n");
            if(!mid&&parts[i]!=null){parts[i].BackColor=BackColor;parts[i].Opacity=Opacity;}
        }
        int count=compact&&!mid?0:(a.Length-14)/3;
        while(actions.Count>count){actions[0].Dispose();actions.RemoveAt(0);}
        for(int i=0;i<count;i++){
            if(i==actions.Count){
                var b=Chip("",120);b.Dock=DockStyle.None;b.UseMnemonic=false;
                b.Click+=(s,e)=>send("panelAction"+b.Tag);bodies[2].page.Controls.Add(b);actions.Add(b);
            }
            var button=actions[i];button.Tag=a[14+3*i];button.Enabled=a[15+3*i]=="1";button.Text=a[16+3*i];
        }
        Arrange();
    }
}
class MetricBox:Control{
    readonly string caption;
    Font fit;
    protected override void Dispose(bool disposing){if(disposing&&fit!=null)fit.Dispose();base.Dispose(disposing);}
    public MetricBox(string name){
        caption=name;AccessibleName=name;Cursor=Cursors.Hand;DoubleBuffered=true;ResizeRedraw=true;
        BackColor=Color.FromArgb(8,19,32);ForeColor=Color.WhiteSmoke;
    }
    protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        if(Height<18||Width<12)return;
        var g=e.Graphics;var flags=TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine;
        var tone=caption=="Net PED"?(Text.StartsWith("-")?Color.OrangeRed:Color.MediumSpringGreen):Color.DodgerBlue;
        using(var b=new SolidBrush(tone))g.FillRectangle(b,0,4,2,Height-8);
        string label=caption;
        if(Width<100)label=caption=="Last mob DPS"?"Last mob DPS":caption=="Damage / PEC"?"Dmg / PEC":caption;
        TextRenderer.DrawText(g,label,SystemFonts.MessageBoxFont,new Rectangle(7,1,Width-9,16),Color.LightSteelBlue,flags);
        int size=Math.Max(8,(int)Math.Min(Height*.42f,Font.Size+Math.Max(1,(Height-42)*.27f)));
        if(fit==null||fit.Size!=size){if(fit!=null)fit.Dispose();fit=new Font("Segoe UI",size,FontStyle.Bold);}
        while(fit.Size>8&&TextRenderer.MeasureText(g,Text,fit,new Size(2000,200),flags).Width>Width-8){
            var old=fit;fit=new Font("Segoe UI",old.Size-1,FontStyle.Bold);old.Dispose();
        }
        TextRenderer.DrawText(g,Text,fit,new Rectangle(5,15,Width-6,Height-15),ForeColor,flags);
    }
}
class LiveChart:Control{
    string raw;
    readonly List<double> loot=new List<double>(),cost=new List<double>();
    public LiveChart(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Color.FromArgb(6,16,30);}
    public void Series(string value){
        if(raw==value)return;raw=value;loot.Clear();cost.Clear();
        foreach(var pair in value.Split(';')){
            var v=pair.Split(',');double a,b;
            if(v.Length!=2||!double.TryParse(v[0],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out a))continue;
            loot.Add(a);cost.Add(double.TryParse(v[1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out b)?b:0);
        }
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        if(Height<26||Width<12)return;
        var g=e.Graphics;int n=loot.Count,first=Math.Max(0,n-Math.Max(1,Width/8)),h=Height-23;
        if(n==0){TextRenderer.DrawText(g,"Waiting for loot after damage",Font,ClientRectangle,Color.Silver);return;}
        double peak=.0001;bool priced=false;
        for(int i=first;i<n;i++){peak=Math.Max(peak,Math.Max(loot[i],cost[i]));priced|=cost[i]>0;}
        float step=(Width-6f)/Math.Max(10,n-first);
        using(var line=new Pen(Color.FromArgb(32,50,73)))for(int j=1;j<=3;j++)g.DrawLine(line,0,j*h/3,Width,j*h/3);
        for(int i=first;i<n;i++){
            float x=3+(i-first)*step,bar=(float)(loot[i]/peak)*(h-4),c=(float)(cost[i]/peak)*(h-4);
            using(var b=new SolidBrush(Color.FromArgb(127,149,173)))g.FillRectangle(b,x,h-bar,step-2,bar);
            if(c>0)g.DrawLine(Pens.White,x,h-c,x+step-2,h-c);
        }
        TextRenderer.DrawText(g,"Last "+(n-first)+"  •  Loot (PED)"+(priced?"   ─  Est. weapon cost":""),SystemFonts.MessageBoxFont,new Rectangle(4,h+1,Width-6,20),Color.Gainsboro,TextFormatFlags.Left|TextFormatFlags.VerticalCenter);
    }
}

class LootTable:Control {
    string last;
    string[][] rows=new string[0][];
    internal int ContentHeight {get{return 44+Math.Max(1,rows.Length)*22;}}
    internal LootTable(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Color.FromArgb(8,19,32);AccessibleName="Hunt loot totals";}
    internal void SetRows(string raw){
        if(raw==last)return;
        last=raw;var lines=raw.Split('\n');Text=lines[0];
        rows=new string[lines.Length-1][];
        for(int i=1;i<lines.Length;i++)rows[i-1]=lines[i].Split('\t');
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        if(Width<100)return;
        var flags=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(4,0,Width-8,22),Color.White,flags);
        if(rows.Length==0){TextRenderer.DrawText(e.Graphics,"Waiting for loot…",Font,new Point(5,30),Color.Silver);return;}
        int right=Math.Min(95,Width/3),qty=Math.Min(76,Width/4),left=Width-right-qty;
        for(int i=Math.Max(-1,e.ClipRectangle.Top/22-2);i<Math.Min(rows.Length,e.ClipRectangle.Bottom/22);i++){
            var row=i<0?new[]{"Item","Qty","TT PED"}:rows[i];
            if(row.Length!=3)continue;
            int y=44+i*22;var color=i<0?Color.DeepSkyBlue:Color.WhiteSmoke;
            if(i%2==0)using(var b=new SolidBrush(Color.FromArgb(16,34,52)))e.Graphics.FillRectangle(b,0,y,Width,22);
            TextRenderer.DrawText(e.Graphics,row[0],Font,new Rectangle(3,y,left-3,22),color,flags);
            TextRenderer.DrawText(e.Graphics,row[1],Font,new Rectangle(left,y,qty,22),color,flags|TextFormatFlags.Right);
            TextRenderer.DrawText(e.Graphics,row[2],Font,new Rectangle(left+qty,y,right-3,22),color,flags|TextFormatFlags.Right);
        }
    }
}


// The foreground remains at 100%. A non-activating owner paints only the fill.
partial class AtlasFloat {
    internal static readonly Color Surface=Color.FromArgb(9,12,18),Gold=Color.FromArgb(223,193,141);
    class Shade:Form {
        internal Shade(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;BackColor=Surface;DoubleBuffered=true;ResizeRedraw=true;}
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ExStyle|=0x08000000;return cp;}}
        Bitmap mesh;
        protected override void Dispose(bool disposing){if(disposing&&mesh!=null)mesh.Dispose();base.Dispose(disposing);}
        protected override void OnPaint(PaintEventArgs e){
            if(mesh==null||mesh.Size!=ClientSize||mesh.HorizontalResolution!=e.Graphics.DpiX){
                if(mesh!=null)mesh.Dispose();
                mesh=new Bitmap(Math.Max(1,Width),Math.Max(1,Height));mesh.SetResolution(e.Graphics.DpiX,e.Graphics.DpiY);
                using(var g=Graphics.FromImage(mesh)){
                    g.Clear(Color.FromArgb(9,12,18));using(var line=new Pen(Color.FromArgb(17,66,119,186)))for(int j=3;j<Height;j+=4)g.DrawLine(line,0,j,Width,j);g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    double z=Math.Max(Width/1300.0,Height/820.0);
                    for(int i=-3;i<40;i++)for(int j=-3;j<24;j++){
                        double x=i*37.5,y=(j+i%2*.5)*Math.Sqrt(3)*25;
                        var pts=new PointF[4];
                        for(int k=0;k<4;k++){
                            double u=x+25*Math.Cos(k*Math.PI/3)-837,v=y+25*Math.Sin(k*Math.PI/3)-260,d=u*u+v*v;
                            double f=1-.58*Math.Exp(-d/67000),a=.45*Math.Exp(-d/98000);
                            pts[k]=new PointF((float)(Width*.5+z*(187+f*(u*Math.Cos(a)-v*Math.Sin(a)))),(float)(z*(260+f*(v*Math.Cos(a)+u*Math.Sin(a)))));
                        }
                        using(var p=new Pen(Color.FromArgb((int)(19*Math.Exp(-((x-837)*(x-837)+(y-260)*(y-260))/280000)),158,184,204),.85f))g.DrawLines(p,pts);
                    }
                }
            }
            e.Graphics.DrawImageUnscaled(mesh,0,0);
        }
    }
    Shade shade;
    protected override bool ShowWithoutActivation{get{return shade!=null;}}
    void AlignShade(){
        if(shade==null||shade.IsDisposed)return;
        if(!Visible||WindowState==FormWindowState.Minimized){shade.Hide();return;}
        shade.Bounds=Bounds;if(shade.TopMost!=TopMost)shade.TopMost=TopMost;
        if(!shade.Visible)shade.Show();
    }
    internal void FillLevel(int percent){
        if(shade==null){
            BackColor=TransparencyKey=Surface;
            shade=new Shade();Owner=shade;
            LocationChanged+=(s,e)=>AlignShade();SizeChanged+=(s,e)=>AlignShade();VisibleChanged+=(s,e)=>AlignShade();
            pin.Click+=(s,e)=>AlignShade();Disposed+=(s,e)=>{if(!shade.IsDisposed)shade.Dispose();};
            bar.BackColor=Color.FromArgb(16,21,30);pin.BackColor=close.BackColor=bar.BackColor;
        }
        double alpha=Math.Max(0,Math.Min(100,percent))*.01;
        if(Math.Abs(shade.Opacity-alpha)>.001)shade.Opacity=alpha;
        if(lowFill!=(percent<=50)){lowFill=percent<=50;Invalidate(true);}if(clearMode!=(percent==0)){clearMode=percent==0;bar.BackColor=clearMode?Surface:Color.FromArgb(16,21,30);pin.BackColor=close.BackColor=Color.FromArgb(16,21,30);Invalidate(true);}
    }
    internal bool lowFill,clearMode;
    internal bool ClearCheck(){return shade!=null && shade.Opacity==0 && Opacity==1 && TransparencyKey==Surface;
    }
}

partial class HuntFloat {
    // IDs 0..8 retain the bridge order. Individual metric IDs are offset by 11.
    static string[] Names(){
        var n=new List<string>(legacy);
        n.AddRange(new[]{"Defense","Rated combat"});n.AddRange(new ArraySegment<string>(labels,0,37));
        n.AddRange(new[]{"Time","Markup %","Pet","Quick 1","Quick 2","Quick 3"});
        // Append after legacy time, markup, pet and quick actions to preserve saved IDs.
        n.AddRange(new ArraySegment<string>(labels,37,labels.Length-37));
        return n.ToArray();
    }
    internal bool mid;
    int mode,prevMask=-1,lastAlpha=-1;
    internal int fill=88;
    string file,oldBanner;
    internal bool[] shown=new bool[names.Length],fold=new bool[names.Length];
    internal List<int> order=new List<int>();
    readonly Canvas[] ink=new Canvas[names.Length];
    string[] info=new string[0];
    int textOffset;
    internal string V(int i){return i<info.Length?info[i]:"";}
    string M(int i){return String.IsNullOrEmpty(cells[i].Text)||cells[i].Text=="--"?"—":cells[i].Text;}
    internal void Display(string[] extra){info=extra??new string[0];}
    static string Caption(int id){
        switch(id){case 1:return "Offense";case 3:return "Pills / Buffs";case 13:return "Total loot";case 14:return "Total spend";default:return names[id];}
    }
    internal Button edit=Chip("Customize",84);
    internal FlowLayoutPanel tray=new FlowLayoutPanel{AutoScroll=true,BackColor=Color.FromArgb(16,21,30)};
    readonly CheckBox[] checks=new CheckBox[names.Length];
    readonly TrackBar slider=new TrackBar{Minimum=0,Maximum=100,TickStyle=TickStyle.None,AutoSize=false,Height=24,Width=125};
    readonly Label fillText=new ContrastLabel{ForeColor=Gold,Width=60,Height=23,TextAlign=ContentAlignment.MiddleLeft};
    bool editing,loaded,legacyStats;
    int drag=-1;
    readonly Rail alpha=new Rail(true);readonly Rail strip=new Rail(false){Visible=false,SmallChange=60,AccessibleName="Scroll banner modules"};
    int scalePct=100;
int D(int n){return (int)Math.Round(n*scalePct/100.0);}
int L(int n){return (int)Math.Round(n*100.0/scalePct);}
NumericUpDown zoom;
readonly Dictionary<Control,int> intrinsic=new Dictionary<Control,int>();
Font scaleFont;
void InstallScale(){
 zoom=new NumericUpDown{Minimum=75,Maximum=150,Increment=5,Value=100,Width=59,AccessibleName="Display scale percent",ForeColor=Color.WhiteSmoke,BackColor=Surface};
 var caption=new ContrastLabel{Text="Display scale %",AutoSize=true,ForeColor=Color.WhiteSmoke,Margin=new Padding(5,6,0,0)};
 tray.Controls.Add(caption);tray.Controls.Add(zoom);tray.Controls.SetChildIndex(zoom,0);tray.Controls.SetChildIndex(caption,0);
 zoom.ValueChanged+=(s,e)=>ApplyScale((int)zoom.Value);
 Disposed+=(s,e)=>{if(scaleFont!=null)scaleFont.Dispose();};
}
void SizeBar(AtlasFloat f){
 f.bar.Height=D(30);
 foreach(Control b in f.bar.Controls){
  if(b.Dock==DockStyle.Fill||b==arrow)continue;
  if(!intrinsic.ContainsKey(b))intrinsic.Add(b,b.Width);
  b.Width=D(intrinsic[b]);
 }
 f.bar.Font=scaleFont??Font;
}
internal void ApplyScale(int value){
 if(scalePct==value||value<75||value>150)return;
 scalePct=value;var old=scaleFont;scaleFont=new Font("Segoe UI",Math.Max(9,D(12)),GraphicsUnit.Pixel);
 if(zoom.Value!=value)zoom.Value=value;
 SizeBar(this);arrow.Width=D(20);strip.Height=D(12);tray.Font=scaleFont;
 foreach(var f in parts)if(f!=null)SizeBar(f);
 foreach(var c in cards)if(c!=null){c.Controls[0].Font=scaleFont;c.Controls[1].Font=scaleFont;}
 addBuff.Font=scaleFont;state.Font=scaleFont;
 if(old!=null)old.Dispose();
 Arrange();Invalidate(true);SaveBoard();
}

 int WidthFor(int id){return D(NormalWidth(id));}
 int NormalWidth(int id){
        if(!Small(id))return id==4?276:id==3?312:id==6?410:id==1||id==9||id==10?290:265;
        using(var f=new Font("Segoe UI Semibold",23+textOffset,GraphicsUnit.Pixel))
        using(var t=new Font("Segoe UI Semibold",11,GraphicsUnit.Pixel)){
            return Math.Max(122,Math.Max(TextRenderer.MeasureText(Value(id),f).Width+50,TextRenderer.MeasureText(Caption(id).ToUpperInvariant(),t).Width+48));
        }
    }
    void LayoutStrip(List<int> list,int w,int top,int gap){
        int sum=0;
        foreach(int id in list)sum+=WidthFor(id)+gap;
        int extra=Math.Min(64,Math.Max(0,w-sum+gap)/Math.Max(1,list.Count));
        int x=0,y=0;
        foreach(int id in list){
            int width=WidthFor(id)+extra;
            y=Math.Max(y,LayoutCard(id,x,0,width,null));x+=width+gap;
        }
        int content=Math.Max(w,x-gap);
        strip.Visible=content>w;
        int foot=content>w?strip.Height+4:0;
        int fit=top+y+foot+9;
        if(manual&&Height>fit)Height=Math.Max(MinimumSize.Height,fit);
        Fit(fit);
        int height=Math.Max(1,Height-top-foot-5);
        area.SetBounds(gap,top,w+3,height);
        area.LayoutPage(y);
        strip.SetBounds(gap,top+height,w-14,strip.Height);if(arrow.folded){arrow.SetBounds(Width-D(20),1,D(18),D(18));arrow.BringToFront();}
        strip.Maximum=content-1;strip.LargeChange=w;strip.Value=Math.Min(strip.Value,content-w);
        area.page.Width=content;area.page.Left=-strip.Value;
        PlaceGrip();
    }
    internal void Midnight(int view,bool test){
        mode=view;
        Text=view==2?"Entropia Atlas | Atlas Tracker":view==1?"Atlas | Compact HUD":"Atlas | Hunt";
        title.Text=view==2?"Atlas Tracker":view==1?"Compact":"Workspace";
        bar.Height=30;MinimumSize=new Size(220,95);
        Width=Math.Min(Screen.FromControl(this).WorkingArea.Width-18,view==2?1190:view==1?855:1120);
        if(view==2)Location=new Point((Screen.PrimaryScreen.WorkingArea.Width-Width)/2,24);
        if(mode==2){legacyStats=false;StartPosition=FormStartPosition.Manual;}
        if(!test)file=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EntropiaAtlas","midnight-"+mode+".txt");
        foreach(Control b in bar.Controls)if(b.Text=="Panels ▾")b.Visible=false;
        edit.BackColor=Color.FromArgb(34,45,62);edit.ForeColor=Color.WhiteSmoke;Extra(edit);
        edit.Click+=(s,e)=>{editing=!editing;tray.Visible=editing;edit.Text=editing?"Done":"Customize";Arrange();};
        Controls.Add(tray);tray.Visible=false;
        foreach(string preset in new[]{"Default","Returns","Battle","Minimal"}){
            string key=preset;var b=Chip(key,67);b.Dock=DockStyle.None;b.Height=25;
            b.Click+=(s,e)=>Preset(key);tray.Controls.Add(b);
        }
        slider.AccessibleName="Background fill";slider.Scroll+=(s,e)=>SetFill(slider.Value);
        cards[0].Visible=false; // legacy Returns is represented by metrics 11 through 14
        if(view==2){
            Controls.Add(strip);strip.BringToFront();
            strip.ValueChanged+=(s,e)=>area.page.Left=-strip.Value;
            alpha.Dock=DockStyle.Right;alpha.Width=100;bar.Controls.Add(alpha);bar.Controls.SetChildIndex(alpha,1);alpha.ValueChanged+=(src,evt)=>{if(fill!=alpha.Value)SetFill(alpha.Value);};
            bar.Resize+=(s,e)=>alpha.Visible=bar.Width>=D(390);
            tray.Controls.Add(new ContrastLabel{AutoSize=true,Text="Drag tiles left or right to reorder",ForeColor=Color.LightSteelBlue});
        }else tray.Controls.Add(slider);
        tray.Controls.Add(fillText);
        if(mode==2){var slim=Chip("Slim",55);slim.Dock=DockStyle.None;slim.Click+=(s,e)=>send("slimMode");tray.Controls.Add(slim);}
        tray.SetFlowBreak(tray.Controls[tray.Controls.Count-1],true);
        var menu=ContextMenuStrip;menu.Items.Clear();
        menu.Items.Add("Customize / Done",null,(s,e)=>edit.PerformClick());
        menu.Items.Add("Reattach all",null,(s,e)=>DockAll());
        menu.Items.Add("Fit to contents",null,(s,e)=>FitCards());
        if(view==2)menu.Items.Add("Slim banner",null,(s,e)=>send("slimMode"));
        for(int i=1;i<names.Length;i++){
            int id=i;
            var cb=checks[i]=new CheckBox{Text=Caption(i),AutoSize=true,ForeColor=Color.WhiteSmoke,Margin=new Padding(6,4,5,4)};
            cb.Click+=(s,e)=>ToggleCard(id);
            cb.KeyDown+=(s,e)=>OrderKey(id,e);
            var card=cards[i];var head=(Label)card.Controls[0];var pop=(Button)card.Controls[1];
            card.BackColor=Surface;head.Text=Caption(id);head.ForeColor=Color.WhiteSmoke;
            pop.Text="↗";pop.Width=25;pop.AccessibleName="Detach or dock "+Caption(id);pop.Height=24;
            if(id==1)card.Controls[4].Visible=false;
            if(Small(id))pop.Visible=false;
            head.Cursor=Cursors.Hand;head.Click+=(s,e)=>{if(!editing&&drag<0){fold[id]=!fold[id];SaveBoard();Arrange();}};
            card.Paint+=(s,e)=>{if(fill==0&&!editing){if(card.Left>6)e.Graphics.DrawLine(Pens.SlateGray,0,9,0,Math.Max(9,card.Height-11));return;}
                using(var pen=new Pen(editing?Gold:Color.FromArgb(45,53,63))){
                    int w=card.Width-1,h=card.Height-1;
                    if(w<12||h<12)return;
                    using(var path=new System.Drawing.Drawing2D.GraphicsPath()){
                        path.AddArc(0,0,12,12,180,90);path.AddArc(w-12,0,12,12,270,90);path.AddArc(w-12,h-12,12,12,0,90);path.AddArc(0,h-12,12,12,90,90);path.CloseFigure();
                        e.Graphics.DrawPath(pen,path);
                    }
                }
                if(id==11)using(var goldPen=new Pen(Gold))e.Graphics.DrawLine(goldPen,6,card.Height-1,card.Width-7,card.Height-1);
            };
            Wire(head,id);Wire(cb,id);
            if(id==2||id==6||id==7||id==8)continue;
            var c=ink[i]=new Canvas(this,id);bodies[i].page.Controls.Add(c);data[i].Visible=false;
            Wire(c,id);
        }
        addBuff.Text="+ Add buff";addBuff.Width=81;addBuff.ForeColor=Gold;addBuff.BackColor=Surface;
        chart.BackColor=loot.BackColor=Surface;for(int t=0;t<4;t++)totals[t].Visible=false;
        title.BringToFront();InstallScale();mid=true;FillLevel(fill);Preset("Default");LoadBoard();
        if(mode==2){arrow.Click+=(s,e)=>Header(!arrow.folded);Header(collapsed);}
 FormClosing+=(s,e)=>SaveBoard();
        VisibleChanged+=(s,e)=>{if(!Visible){foreach(var f in parts)if(f!=null)f.Hide();}else Arrange();};
    }
    void OrderKey(int id,KeyEventArgs e){
        if(!editing)return;
        int n=e.KeyCode==Keys.Left||e.KeyCode==Keys.Up?-1:e.KeyCode==Keys.Right||e.KeyCode==Keys.Down?1:0;
        if(n==0)return;
        int j=order.IndexOf(id)+n;
        while(j>=0&&j<order.Count&&!shown[order[j]])j+=n;
        if(j>=0&&j<order.Count)MoveCard(id,order[j]);e.SuppressKeyPress=true;
    }
    void Wire(Control c,int id){
        c.PreviewKeyDown+=(s,e)=>{if(editing)e.IsInputKey=true;};
        c.MouseDown+=(s,e)=>{if(editing&&e.Button==MouseButtons.Left){drag=id;c.Cursor=Cursors.SizeWE;};};
        c.MouseUp+=(s,e)=>{
            if(drag!=id)return;drag=-1;c.Cursor=Cursors.Hand;
            var pt=area.page.PointToClient(c.PointToScreen(e.Location));
            foreach(int other in order.ToArray())if(shown[other]&&parts[other]==null&&(mode==2?pt.X>=cards[other].Left&&pt.X<cards[other].Right:cards[other].Bounds.Contains(pt))){MoveCard(id,other);break;}
        };
    }
    internal void MoveCard(int id,int to){
        int j=order.IndexOf(to);if(j<0||id==to)return;
        order.Remove(id);order.Insert(j,id);UpdateTray();SaveBoard();Arrange();
    }
    internal void SetFill(int value){
        fill=slider.Value=value;if(mode==2){alpha.BackColor=strip.BackColor=value==0?Surface:Color.FromArgb(15,19,24);}if(mode==2)alpha.Value=value;fillText.Text=value+"% fill";FillLevel(value);
        foreach(var f in parts)if(f!=null)f.FillLevel(value);
        foreach(var f in tiles)if(f!=null)f.FillLevel(value);
        SaveBoard();
    }
    void UpdateTray(){
        tray.SuspendLayout();
        foreach(int id in order){checks[id].Checked=shown[id];tray.Controls.Add(checks[id]);}
        tray.ResumeLayout();
    }
    internal void ToggleCard(int id){
        shown[id]=!shown[id];checks[id].Checked=shown[id];SaveBoard();Arrange();
    }
    internal void Preset(string key){
        int[] ids=key=="Minimal"?new[]{11,12}:key=="Battle"?new[]{1,9,3,4}:key=="Returns"?new[]{11,12,13,14}:
            mode==2?new[]{11,12,13,14,1,4}:mode==1?new[]{11,12,13,14,1,9,4,3}:new[]{11,12,13,14,1,9,4,3,10,5,7,8};
        order.Clear();Array.Clear(shown,0,shown.Length);Array.Clear(fold,0,fold.Length);Array.Clear(sizes,0,sizes.Length);
        foreach(int id in ids){shown[id]=true;order.Add(id);}
        for(int i=1;i<names.Length;i++)if(!shown[i])order.Add(i);
        if(key=="Default"){if(loaded)DockAll();SetFill(88);}
        UpdateTray();SaveBoard();Arrange();
    }

    void SaveBoard(){
        if(file==null||!loaded)return;
        try{
            var lines=new List<string>{fill+","+Width+","+(manual?Height:0)+","+Left+","+Top+","+(TopMost?1:0)+","+(mode==2&&collapsed?1:0)+","+scalePct};
            foreach(int id in order)lines.Add(id+","+(shown[id]?1:0)+","+(fold[id]?1:0)+","+sizes[id]);
            System.IO.File.WriteAllLines(file,lines.ToArray());
        }catch(System.IO.IOException){}catch(UnauthorizedAccessException){}
    }
    void LoadBoard(){
        if(file==null||!System.IO.File.Exists(file))return;
        try{
            var lines=System.IO.File.ReadAllLines(file);if(lines.Length<2||lines.Length>names.Length+1)return;
            var rows=Array.ConvertAll(lines,s=>Array.ConvertAll(s.Split(','),int.Parse));
            var ids=new List<int>();var a=rows[0];if((a.Length<6||a.Length>8)||a[0]<0||a[0]>100)return;
            for(int i=1;i<rows.Length;i++){
                var r=rows[i];if(r.Length!=4||r[0]<1||r[0]>=names.Length||ids.Contains(r[0])||r[3]<0||r[3]>16000)return;
                ids.Add(r[0]);
            }
            for(int i=1;i<names.Length;i++)if(!ids.Contains(i))ids.Add(i);order=ids;if(mode==2&&a.Length>=7)collapsed=a[6]==1;if(a.Length==8)ApplyScale(a[7]);
            for(int i=1;i<rows.Length;i++){var r=rows[i];shown[r[0]]=r[1]==1;fold[r[0]]=r[2]==1;sizes[r[0]]=r[3];}
            SetFill(a[0]);Width=Math.Min(16000,a[1]);manual=a[2]>0;if(manual)Height=requestedHeight=Math.Min(16000,a[2]);
            var work=Screen.FromPoint(new Point(a[3],a[4])).WorkingArea;Width=Math.Min(Width,work.Width);Height=Math.Min(Height,work.Height);StartPosition=FormStartPosition.Manual;Location=new Point(Math.Max(work.Left,Math.Min(work.Right-Width,a[3])),Math.Max(work.Top,Math.Min(work.Bottom-Height,a[4])));
            TopMost=a[5]==1;PaintPin();UpdateTray();loaded=true;
        }catch(System.IO.IOException){}catch(UnauthorizedAccessException){}catch(FormatException){}catch(OverflowException){}
    }
    void SyncBoard(int maskNow,int alpha){
        bool first=prevMask<0,initial=first&&!loaded;
        if((!first&&alpha!=lastAlpha)||(initial&&alpha!=90))SetFill(Math.Max(0,Math.Min(100,alpha)));
        lastAlpha=alpha;
        if(mode!=2&&(initial||!first&&prevMask!=maskNow)){
            for(int i=0;i<9;i++){
                if(!first&&((maskNow^prevMask)&(1<<i))==0)continue;
                bool on=(maskNow&(1<<i))!=0;
                if(i==0){for(int j=0;j<4;j++)shown[11+j]=on&&(!first||!legacyStats||selected[j]);}
                else if(i==1){
                    shown[1]=shown[9]=on;
                    if(first&&on&&legacyStats){
                        shown[1]=selected[4]&&selected[5]&&selected[6];
                        for(int j=shown[1]?7:4;j<labels.Length;j++)if(selected[j])shown[j<37?11+j:54+j-37]=true;
                    }
                }else if(!first||on&&i!=7||!on&&(i==3||i==4||i==7))shown[i]=on;
            }
            UpdateTray();
        }
        if(mode==2&&(initial||!first&&oldBanner!=V(16))){
            int[] map={11,12,13,15,14,48,16,3,19,17,49,50,51};
            
            for(int i=0;i<map.Length;i++){
                string key="Banner:"+new[]{"TT return","TT gain/loss","TT loot","DPS","TT spend","Timer","DPP","Buffs","Kills","Crit %","Markup %","Pet","Quick buffs"}[i];
                bool on=Array.IndexOf(V(16).Split(','),key)<0;
                if(first?on:on==(Array.IndexOf((oldBanner??"").Split(','),key)<0))continue;
                shown[map[i]]=on;if(i==12)shown[52]=shown[53]=on;
            }
            UpdateTray();
        }
        oldBanner=V(16);prevMask=maskNow;loaded=true;
    }
    bool Detail(int id){return mode==0||parts[id]!=null;}
    bool Small(int i){return i>=11&&(i<50||i>=54);}
    int SizeInk(int i,int w,AtlasFloat floating){
        var c=ink[i];bool small=Small(i);
        int header=D(small?1:mode==0?36:mode==2?28:32);
        int y=D(c.Measure(L(w-6))),need=y+header+7;
        int h=sizes[i]>0?sizes[i]:Math.Min(need,D(mode==0?290:mode==2?(L(w)<276?166:106):180));
        if(small)h=Math.Max(need,h);
        if(floating!=null){
            int extra=floating.bar.Height+14;floating.MinimumSize=new Size(D(220),D(108));floating.Fit(Math.Min(need+extra,D(470)));h=floating.Height-extra;
        }
        c.SetBounds(0,0,w-6,y);
        bodies[i].SetBounds(2,header,w-4,Math.Max(1,h-header-7));bodies[i].LayoutPage(y);
        edges[i].SetBounds(5,h-8,w-10,7);edges[i].Visible=floating==null;
        c.Invalidate();return h;
    }
    
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr ChildWindowFromPointEx(IntPtr hwnd,Point point,uint flags);
internal sealed class Arrow:GlassButton {
 internal bool folded;
 internal Arrow(){
  Width=20;Height=20;TabStop=true;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
  BackColor=Color.FromArgb(16,21,30);ForeColor=Color.FromArgb(164,172,184);Cursor=Cursors.Hand;
 }
 protected override void OnPaint(PaintEventArgs e){
  base.OnPaint(e);int x=Width/2,y=Height/2,a=folded?2:-2;
  if(FindForm() is AtlasFloat&&((AtlasFloat)FindForm()).clearMode)using(var line=new Pen(Color.Black,3f))e.Graphics.DrawLines(line,new[]{new Point(x-4,y-a),new Point(x,y+a),new Point(x+4,y-a)});using(var pen=new Pen(ForeColor,1.4f))e.Graphics.DrawLines(pen,new[]{new Point(x-4,y-a),new Point(x,y+a),new Point(x+4,y-a)});
 }
}
internal readonly Arrow arrow=new Arrow();
static bool collapsed;
int manualHeight;
internal void Header(bool fold){
 if(mode!=2)return;
 if(fold&&!arrow.folded)manualHeight=Height;
 collapsed=arrow.folded=fold;
 arrow.AccessibleName=fold?"Restore header (Ctrl+H)":"Collapse header (Ctrl+H)";
 bar.Visible=!fold;
 if(fold&&editing){editing=false;tray.Visible=false;edit.Text="Customize";}
 if(!fold&&manual&&manualHeight>0)Height=manualHeight;
 arrow.Parent=fold?(Control)this:bar;arrow.Dock=fold?DockStyle.None:DockStyle.Right;
 if(fold){arrow.SetBounds(0,0,D(18),D(18));arrow.BringToFront();}
 else {arrow.SendToBack();title.BringToFront();}
 arrow.Invalidate();Arrange();SaveBoard();
}
protected override bool ProcessCmdKey(ref Message msg,Keys k){
 if(mode==2&&k==(Keys.Control|Keys.H)){Header(!collapsed);return true;}
 return base.ProcessCmdKey(ref msg,k);
}
 void BoardLayout(){
        arranging=true;
        try{
            int gap=D(mode==0?10:mode==2&&arrow.folded?3:6),w=Width-2*gap-3-(mode==2&&arrow.folded?D(18):0);
            int top=mode==2&&arrow.folded?gap:bar.Height+gap;
            if(editing){
                tray.SetBounds(4,top,Width-8,Math.Min(182,Math.Max(65,Screen.FromControl(this).WorkingArea.Height/4)));top+=tray.Height+gap;
            }
            state.SetBounds(6,top,w,18);bool status=mode==0||state.Text.IndexOf("budget",StringComparison.OrdinalIgnoreCase)>=0;
            state.Visible=status;if(status)top+=22;
            var list=new List<int>();
            foreach(int i in order){
                var card=cards[i];var f=parts[i];card.Visible=shown[i];if(f!=null)f.Visible=Visible&&shown[i];
                if(!shown[i])continue;
                if(f==null)list.Add(i);else {if(scalePct!=100&&f.bar.Height!=D(30))SizeBar(f);LayoutCard(i,6,f.bar.Height+2,f.Width-12,f);}
            }
            if(mode==2){LayoutStrip(list,w,top,gap);return;}
            int y=0;
            for(int j=0;j<list.Count;){
                bool small=Small(list[j]);int take=0;
                int unit=small?118:mode==2?278:mode==0?300:255;
                if(small)for(int q=j;q<Math.Min(j+4,list.Count)&&Small(list[q]);q++){
                    using(var font=new Font("Segoe UI Semibold",21,GraphicsUnit.Pixel))unit=Math.Max(unit,TextRenderer.MeasureText(Value(list[q]),font).Width+38);
                }
                unit=D(unit);int cols=Math.Max(1,Math.Min(small?4:mode==0?3:2,(w+gap)/(unit+gap)));
                if(small&&cols==3)cols=2;
                while(take<cols&&j+take<list.Count&&Small(list[j+take])==small)take++;
                int cw=Math.Min(small?Math.Max(305,unit):1000,(w+gap)/take-gap);
                int max=0,x=0;
                for(int k=0;k<take;k++){
                    int width=cw;
                    max=Math.Max(max,LayoutCard(list[j++],x,y,width,null));x+=width+gap;
                }
                y+=max+gap;
            }
            Fit(top+y+4);area.SetBounds(gap,top,w+3,Math.Max(1,Height-top-3));area.LayoutPage(y);
            PlaceGrip();
        }finally{arranging=false;}
    }
    int LayoutCard(int id,int x,int y,int w,AtlasFloat f){
        var card=cards[id];var head=card.Controls[0];var pop=card.Controls[1];
        bool small=Small(id);
        head.Visible=!small;head.Text=(editing?"⠿ ":fold[id]?"▸ ":"")+Caption(id);
        if(id==4&&L(w)>=276)head.Text+="     "+V(5)+" PED";
        if(id==10&&w>235)head.Text+="   ·   Projected";
        head.SetBounds(D(8),1,Math.Max(20,w-D(id==3?116:38)),D(24));
        if(id==3){bool tiny=L(w)<245;addBuff.Visible=addBuff.Enabled;addBuff.Text=tiny?"+ Buff":"+ Add buff";addBuff.SetBounds(w-D(tiny?89:110),1,D(tiny?60:81),D(24));if(tiny)head.Width=w-D(98);}
        pop.SetBounds(w-D(27),1,D(24),D(24));
        int h=SizeCard(id,w,f);
        if(ink[id]==null){edges[id].SetBounds(6,h-8,w-12,7);bodies[id].SetBounds(2,bodies[id].Top,w-4,bodies[id].Height);}
        bool closed=fold[id]&&!small&&f==null;
        bodies[id].Visible=!closed;if(closed){h=29;edges[id].Visible=false;}
        card.SetBounds(x,y,w,h);
        return h;
    }
    string Value(int id){
        string v=id>=54?M(37+id-54):id<48?M(id-11):id<50?V(id-38):V(id-38).Replace('\n',' ');
        double n;if((id==12||id==14)&&double.TryParse(v,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out n)){if(id==12&&n>0&&!v.StartsWith("+"))return "+"+v;if(id==14)return n.ToString("F4",System.Globalization.CultureInfo.InvariantCulture);}
        return String.IsNullOrEmpty(v)?"—":v;
    }
    class Canvas:Control {
        readonly HuntFloat host;readonly int id;
        string[][] rows=new string[0][];
        bool detail;
        int stride;
        internal Canvas(HuntFloat h,int i){
            host=h;id=i;DoubleBuffered=ResizeRedraw=true;BackColor=Surface;AccessibleName=Caption(i);
            if(i==3){
 var clock=new ContextMenuStrip();
 clock.Opening+=(s,e)=>{
  while(clock.Items.Count>0)clock.Items[0].Dispose();
  if(h.V(9)=="closed"){e.Cancel=true;return;}
  int hit=stride>0?host.L(PointToClient(Cursor.Position).Y)/stride:-1;
  bool pointer=ClientRectangle.Contains(PointToClient(Cursor.Position))&&hit>=0&&hit<rows.Length;
  for(int n=0;n<rows.Length;n++){
   var row=rows[n];
   if(row.Length!=6||row[5]!="1"||pointer&&hit!=n)continue;
   int line=n;clock.Items.Add("Set remaining time · "+row[0],null,(o,a)=>{ClockBox.anchor=PointToScreen(new Point(Math.Max(18,Width-host.D(108)),host.D((line+1)*stride)));h.send("adjust|"+row[3]+"|"+row[4]);});
  }
  e.Cancel=clock.Items.Count==0;
 };
 ContextMenuStrip=clock;Disposed+=(s,e)=>clock.Dispose();
}
Cursor=Cursors.Hand;TabStop=true;KeyDown+=(s,e)=>{if(h.editing)h.OrderKey(i,e);else if(e.KeyCode==Keys.Enter)h.Detach(i);};
            MouseClick+=(s,e)=>{
                if(h.editing||e.Button!=MouseButtons.Left)return;
                if(h.Small(i)&&e.X>=Width-host.D(25)&&e.Y<host.D(25)){h.Detach(i);return;}
                if(i>=50&&i<54){h.send(i==50?"pet":"quick"+(i-51));return;}
                if(i!=3||stride<1||h.V(9)=="closed")return;
                int j=host.L(e.Y)/stride;if(j>=rows.Length||rows[j].Length!=6)return;
                var r=rows[j];int actionY=host.L(e.Y)%stride;
                if(host.L(Width)<270&&actionY<22)return;
                if(e.X>=Width-host.D(28)&&r[5]=="1")h.send("timer|end|"+r[3]+"|"+r[4]);
                else if(h.V(9)=="live"&&e.X>=Width-host.D(81)&&e.X<Width-host.D(28))h.send("timer|renew|"+r[3]+"|"+r[4]);
            };
            DoubleClick+=(s,e)=>{if(!h.editing&&id!=3&&(id<50||id>=54))h.Detach(id);};
        }
        internal int Measure(int w){
            detail=host.Detail(id);
            if(id==3||id==4){
                var raw=host.V(id==3?7:6);AccessibleDescription=raw;rows=Array.ConvertAll(raw.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries),s=>s.Split('\t'));
                stride=(w<270?46:24)+(id==3&&detail?20:0);
                return Math.Max(1,rows.Length)*stride+(id==4?(w<270?22:0):host.V(8)!=""?24:0);
            }
            if(id==5)return 100;
            if(id>=11){AccessibleDescription=host.Value(id);return host.mode==2?76:56;}
            return (w<250?86:46)+(detail?48:0);
        }
        static readonly Color muted=Color.FromArgb(166,182,204),white=Color.WhiteSmoke;
        void Write(Graphics g,string value,int x,int y,int width,int size,Color tone,bool right=false){
            if(width<6)return;
            var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
            if(right)flags|=TextFormatFlags.Right;
            using(var font=new Font("Segoe UI Semibold",Math.Max(8,host.D(size)),GraphicsUnit.Pixel)){
                if(size>13&&TextRenderer.MeasureText(g,value,font,new Size(2000,80),flags).Width>host.D(width)){Write(g,value,x,y,width,size-1,tone,right);return;}
                var rect=new Rectangle(host.D(x),host.D(y),host.D(width),host.D(size+6));
                if(host.fill<=50){for(int dx=-1;dx<=1;dx++)for(int dy=-1;dy<=1;dy++)if(dx!=0||dy!=0){var q=rect;q.Offset(dx,dy);TextRenderer.DrawText(g,value,font,q,Color.Black,flags);}}
                TextRenderer.DrawText(g,value,font,rect,tone,flags);
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;var h=host;int w=host.L(Width);
            if(w<40)return;
            if(id==5){
                string[] titles={"Loot TT","Markup","Est. sale","Weighted markup"};
                var values=(h.data[5].AccessibleDescription??"").Split('~');
                for(int j=0;j<4;j++){Write(g,titles[j],8,j*24,w-112,12,muted);Write(g,values.Length==5?values[j+1]+(j<3?" PED":""):"—",w-116,j*24,108,13,white,true);}
                return;
            }
            if(id>=11){
                string v=h.Value(id);int y=h.mode==2?13:4;
                Write(g,(h.editing?"⠿ ":"")+Caption(id).ToUpperInvariant(),9,y,w-34,10,muted);
                bool ped=id>=12&&id<=14;
                Color tone=id==11?Gold:id!=12?white:v.StartsWith("+")?Color.FromArgb(38,200,121):v.StartsWith("-")||v.StartsWith("−")?Color.FromArgb(239,144,82):white;
                Write(g,v,9,y+18,w-(ped?43:16),id>=50&&id<54?14:23+h.textOffset,tone);
                if(ped){using(var font=new Font("Segoe UI Semibold",23+h.textOffset,GraphicsUnit.Pixel))Write(g,"PED",Math.Min(w-30,9+TextRenderer.MeasureText(g,v,font).Width),y+27,28,10,muted);}
                if(id<50||id>=54)Write(g,h.parts[id]==null?"↗":"↙",w-20,2,18,12,muted);
                return;
            }
            if(id==3||id==4){
                int y=0;
                if(id==4&&w<270){Write(g,h.V(5)+" PED",7,0,w-16,13,white,true);y=22;}
                if(rows.Length==0)Write(g,id==3?"No active timers":"Waiting for loot…",8,y,w-16,13,muted);
                foreach(var r in rows){
                    if(r.Length!=(id==3?6:3))continue;
                    int z=y+(w<270?22:0);
                    Write(g,r[0],8,y,w<270?w-16:id==4&&!detail?w-90:w-167,13,white);
                    if(id==4){
                        if(detail)Write(g,"Qty "+r[1],w-159,z,82,12,muted,true);Write(g,r[2],w-76,z,68,13,white,true);
                    }else{
                        Write(g,r[1]=="Renew"?"Expired":r[1],w-144,z,59,13,Gold,true);
                        if(h.V(9)=="live")Write(g,"Renew",w-77,z,49,12,Gold);
                        if(h.V(9)!="closed"&&r[5]=="1")Write(g,"×",w-23,z,21,15,white);
                        if(detail)Write(g,r[2],8,z+20,w-16,11,muted);
                    }
                    y+=stride;
                }
                if(id==3)Write(g,h.V(8),7,Math.Max(stride,y),w-14,12,Gold);return;
            }
            var keys=id==1?new[]{"HUNT DPS","D/PEC","CRIT","Last mob DPS","Peak hit"}:id==9?new[]{"DODGES","EVADES","DEFLECTS","Hits taken","Damage taken"}:new[]{"RATED DPS","USES/MIN","CRIT","Crit damage bonus","Reload bonus"};
            int[] ids=id==1?new[]{7,5,6,4,23}:new[]{28,29,30,26,34};
            int cols=w<250?2:3;
            for(int j=0;j<(detail?5:3);j++){
                var value=id==10?(j==4?h.V(17):h.V(j+1)):h.M(ids[j]);
                if(j<3){
                    int x=j%cols*w/cols,y=j/cols*40,cw=w/cols;
                    if(x>0)g.DrawLine(Pens.DarkSlateGray,h.D(x),h.D(y+4),h.D(x),h.D(y+35));
                    Write(g,keys[j],x+8,y,cw-10,10,muted);Write(g,value,x+8,y+15,cw-10,18,white);
                }else{
                    int y=(cols==2?86:46)+(j-3)*22;
                    Write(g,keys[j],8,y,w-85,12,muted);Write(g,value,w-82,y,74,13,white,true);
                }
            }
        }
    }
}

class ContrastLabel:Label{
 protected override void OnPaint(PaintEventArgs e){
   var f=FindForm() as AtlasFloat;
   if(f==null||!f.lowFill){base.OnPaint(e);return;}
   var a=TextAlign.ToString();
   var flags=TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak|TextFormatFlags.EndEllipsis;
   if(a.EndsWith("Center"))flags|=TextFormatFlags.HorizontalCenter;
   if(a.EndsWith("Right"))flags|=TextFormatFlags.Right;
   var r=ClientRectangle;
   if(a.StartsWith("Middle")){
     int h=TextRenderer.MeasureText(e.Graphics,Text,Font,new Size(Width,1000),flags).Height;
     r.Y=Math.Max(0,(Height-h)/2);r.Height-=r.Y;
   }
   for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)if(x!=0||y!=0){var q=r;q.Offset(x,y);TextRenderer.DrawText(e.Graphics,Text,Font,q,Color.Black,flags);}
   TextRenderer.DrawText(e.Graphics,Text,Font,r,ForeColor,flags);
 }
}
class GlassButton:Button{
 bool hover;
 protected override void OnMouseEnter(EventArgs e){hover=true;base.OnMouseEnter(e);Invalidate();}
 protected override void OnMouseLeave(EventArgs e){hover=false;base.OnMouseLeave(e);Invalidate();}
 protected override void OnPaint(PaintEventArgs e){
   var f=FindForm() as AtlasFloat;
   if(f==null||!f.clearMode){base.OnPaint(e);return;}
   var g=e.Graphics;g.Clear(hover?Color.FromArgb(34,45,62):AtlasFloat.Surface);
   var flags=TextFormatFlags.NoPadding|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
   var r=ClientRectangle;
   for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)if(x!=0||y!=0){var q=r;q.Offset(x,y);TextRenderer.DrawText(g,Text,Font,q,Color.Black,flags);}
   TextRenderer.DrawText(g,Text,Font,r,Enabled?ForeColor:Color.Gray,flags);
   if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(r,-2,-2));
 }
}