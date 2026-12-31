using System.Net;
using System.Security.Cryptography;
using System.Text;
using System;
using System.IO;
using System.Threading.Tasks;
using System.IO.Compression;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Drawing;
using System.Windows.Forms;
using System.Text.RegularExpressions;
[assembly:AssemblyTitle("Entropia Atlas Tracker")]
[assembly:AssemblyProduct("Entropia Atlas")]
[assembly:AssemblyVersion("0.6.0.0")]

partial class AtlasLauncher : Form {
    static Process engine;
    static string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EntropiaAtlas","Player","BUILD_ID");
    string url;
    // In the two-app package Relay alone owns public reporting and its consent.
    static readonly bool paired=File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"AtlasChoice.exe"));
    bool closing;
    NotifyIcon tray;
    // The isolated native regression harness runs the real entry point without a command line.
    static readonly string windowQA=Environment.GetEnvironmentVariable("ATLAS_TRACKER_WINDOW_QA")??"";
    static readonly bool isolated=Regex.IsMatch(windowQA,@"\A[a-f0-9]{32}\z");
    static EventWaitHandle activation;
    static RegisteredWaitHandle activationWait;
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int cmd);
    void ListenForActivation(){
        activationWait=ThreadPool.RegisterWaitForSingleObject(activation,(state,timedOut)=>{
            try{if(IsHandleCreated&&!IsDisposed)BeginInvoke(new Action(RestoreTracker));}
            catch(InvalidOperationException){} // the app was closed during dispatch
        },null,Timeout.Infinite,false);
    }
    void RestoreTracker(){
        if(closing||IsDisposed)return;
        if(!Visible)Show();
        if(WindowState==FormWindowState.Minimized)ShowWindow(Handle,9); // SW_RESTORE preserves maximized placement
        BringToFront();Activate();SetForegroundWindow(Handle);
        tray.Visible=false;
    }

    const string AtlasUrl="https://entropiaatlas.com";
    bool pairing,exitRequested,exitPending;
    Mutex reporter;
    void Reporter(bool acquire){
        if(paired&&!uiTest)return;
        if(!acquire){
            if(reporter!=null){reporter.ReleaseMutex();reporter.Dispose();reporter=null;}
            return;
        }
        if(reporter==null){
            bool first;
            var gate=new Mutex(true,uiTest?@"Local\AtlasReporterUITest":@"Local\EntropiaAtlasRelay",out first);
            if(first)reporter=gate;else gate.Dispose();
        }
        if(!uiTest&&!engine.HasExited)try{engine.StandardInput.WriteLine(reporter!=null?"granted":"occupied");}catch(IOException){Reporter(false);}
    }
 async Task<string> PairRequest(string step,string token){
  var req=(HttpWebRequest)WebRequest.Create(AtlasUrl+"/api/relay-link/"+step);
  req.Method="POST";req.AllowAutoRedirect=false;req.ContentLength=0;
  req.Headers["Authorization"]="Bearer "+token;
  using(var timeout=new System.Threading.CancellationTokenSource(15000))
  using(timeout.Token.Register(()=>req.Abort()))
  using(var response=(HttpWebResponse)await req.GetResponseAsync())
  using(var reader=new StreamReader(response.GetResponseStream())){
   if(response.StatusCode!=HttpStatusCode.OK&&response.StatusCode!=HttpStatusCode.Accepted)throw new IOException();
   return await reader.ReadToEndAsync();
  }
 }

    async Task LinkAccount(){
        if(pairing||uiTest||closing)return;
        pairing=true;
        try{
            var bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
            string token=BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
            var id=await PairRequest("start",token);
            if(closing||!Regex.IsMatch(id,@"\A[a-f0-9]{64}\z"))throw new IOException();
            Process.Start(AtlasUrl+"/connect-relay?device="+id);
            var elapsed=Stopwatch.StartNew();
            while(!closing&&elapsed.Elapsed.TotalMinutes<5){
                await Task.Delay(2200);
                if(closing)return;
                string result;
                try{result=await PairRequest("check",token);}
                catch(WebException ex){using(var response=ex.Response as HttpWebResponse){if(response!=null&&response.StatusCode==HttpStatusCode.Gone)break;}continue;}
                if(result!="linked"||closing)continue;
                string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AtlasRelay");
                Directory.CreateDirectory(dir);
                string dest=Path.Combine(dir,"connection"),tmp=dest+"."+Guid.NewGuid().ToString("N");
                try{
                    File.WriteAllBytes(tmp,ProtectedData.Protect(Encoding.UTF8.GetBytes(token),null,DataProtectionScope.CurrentUser));
                    if(File.Exists(dest))File.Replace(tmp,dest,null);else File.Move(tmp,dest);
                }finally{if(File.Exists(tmp))File.Delete(tmp);}
                engine.StandardInput.WriteLine("linked "+token);
                return;
            }
        }catch{}
        finally{pairing=false;}
        if(!closing)dispatch("pair:failed");
    }
    void ToTray(){
        if(closing||tray==null)return;
        tray.Visible=true;
        Hide();
    }
    AtlasUpdates updates;
    Func<Task<bool>> safeRestart;
Func<string,Task<string>> inspect;
Form tierHud;
void Stocks(string[] rows,Action hidden){
 if(tierHud==null||tierHud.IsDisposed){
 tierHud=new Form{Text="Enhancers",FormBorderStyle=FormBorderStyle.SizableToolWindow,TopMost=true,ShowInTaskbar=false,BackColor=Color.FromArgb(18,21,24),AutoScroll=true,Font=new Font("Consolas",10)};
 tierHud.FormClosed+=(s,e)=>{if(!closing)hidden();};
 }
 var f=tierHud;f.SuspendLayout();
 while(f.Controls.Count>0)f.Controls[0].Dispose();
 int y=5;
 foreach(var r in rows){
 f.Controls.Add(new Label{Left=10,Top=y,Width=300,Height=21,Text=r.StartsWith("!")?" "+r.Substring(1):r,UseMnemonic=false,ForeColor=r.StartsWith("!")?Color.Salmon:y==5?Color.BurlyWood:Color.WhiteSmoke});
 y+=21;}
 f.ClientSize=new Size(305,Math.Min(y+4,480));f.ResumeLayout();if(!f.Visible)f.Show();
}
DialogResult Decision(string state,bool discard){
 using(var f=new Form{Text="Atlas Tracker",FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,StartPosition=FormStartPosition.CenterParent,BackColor=Color.FromArgb(19,22,25),ForeColor=Color.WhiteSmoke,ClientSize=new Size(494,174),Font=new Font("Segoe UI",10),ShowInTaskbar=false}){
 f.Controls.Add(new Label{Text=discard?"Discard this hunt?":state=="finished"?"This hunt is waiting for review":state=="paused"?"Your hunt is paused":"You’re still tracking",Font=new Font("Segoe UI",14,FontStyle.Bold),Left=18,Top=14,Width=425,Height=33});
 f.Controls.Add(new Label{Text=discard?"Your unsaved hunt will be deleted.":"Cancel to check costs before saving.",ForeColor=Color.Silver,Left=19,Top=53,Width=457,Height=48});
 for(int i=0;i<3;i++){
 if(discard&&i==0)continue;
 var b=new Button{Text=i==0?"Stop & save":i==1?(discard?"Discard hunt":"Stop & discard"):"Cancel",UseMnemonic=false,DialogResult=i==0?DialogResult.Yes:i==1?DialogResult.No:DialogResult.Cancel,Left=18+i*155,Top=115,Width=148,Height=40,FlatStyle=FlatStyle.Flat,BackColor=i==0?Color.BurlyWood:Color.FromArgb(37,42,47),ForeColor=i==0?Color.Black:i==1?Color.LightSalmon:Color.WhiteSmoke};
 b.FlatAppearance.BorderSize=0;f.Controls.Add(b);if(i==2){f.CancelButton=b;f.ActiveControl=b;}
 }
 return f.ShowDialog(this);
 }
}
async void RequestExit(){
 if(exitPending||closing)return;
 exitPending=true;
 try{
 if(inspect==null)return;
 string state=(await inspect("window.exitState?window.exitState():'busy'")).Trim('"');
 if(state!="idle"&&state!="stored"){
 RestoreTracker();
 if(state!="live"&&state!="paused"&&state!="finished"){MessageBox.Show(this,"Tracker is busy. Try again shortly.");return;}
 var answer=Decision(state,false);
 if(answer!=DialogResult.Yes&&answer!=DialogResult.No)return;
 if(answer==DialogResult.No&&Decision(state,true)!=DialogResult.No)return;
 await inspect(answer==DialogResult.Yes?"void window.exitChoice('save')":"void window.exitChoice('discard')");
 string result="";
 for(int i=0;i<150;i++){await Task.Delay(100);result=await inspect("window.exitTask");if(result!="\"working\"")break;}
 if(result!="\"ok\""){MessageBox.Show(this,"Tracker stayed open. Review costs and check the save status before exiting.");return;}
 }
 if(!closing){exitRequested=true;Close();}
 }catch(Exception){if(!closing)MessageBox.Show(this,"Could not verify hunt status. Tracker will stay open.");}
 finally{exitPending=false;}
}










    void SetupTray(){
        var menu=new ContextMenuStrip();
        menu.Items.Add("Open Atlas Tracker",null,(s,e)=>RestoreTracker());
        menu.Items.Add("Exit Atlas Tracker",null,(s,e)=>Close());
        tray=new NotifyIcon{Icon=Icon,Text="Entropia Atlas Tracker | Double-click to open",ContextMenuStrip=menu};
        if(!uiTest){
            var state=new ToolStripMenuItem(AtlasUpdates.Version){Enabled=false}; menu.Items.Insert(1,state);
            menu.Items.Insert(2,new ToolStripMenuItem("Check for updates",null,(s,e)=>updates.CheckNow()));
            updates=new AtlasUpdates("tracker",this,tray,t=>{state.Text=AtlasUpdates.Version+"  /  "+t;Text="Atlas Tracker | "+AtlasUpdates.Version+" | "+t;},()=>safeRestart==null?Task.FromResult(false):safeRestart());
        }
        tray.BalloonTipClicked+=(s,e)=>RestoreTracker();
        tray.DoubleClick+=(s,e)=>RestoreTracker();
        Resize+=(s,e)=>{if(!closing&&Visible)tray.Visible=WindowState==FormWindowState.Minimized;};
        FormClosed+=(s,e)=>{Reporter(false);tray.Visible=false;tray.Dispose();menu.Dispose();};
    }

    static ProcessStartInfo Command(string node,string args) {
        var info = new ProcessStartInfo(node,args) {WorkingDirectory=root, UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true};
        info.EnvironmentVariables.Remove("NODE_OPTIONS");
        info.EnvironmentVariables.Remove("NODE_PATH");
        info.EnvironmentVariables["ATLAS_OPEN"]="no";
        return info;
    }
    static string Runtime() {
        string[] paths = {Path.Combine(root,"node.exe")};
        foreach(string path in paths) {
            if (!File.Exists(path)) continue;
            try {
                using(var p=Process.Start(Command(path,"--version"))) {
                    if (p.WaitForExit(5000) && Regex.IsMatch(p.StandardOutput.ReadToEnd(),@"^v(2[4-9]|[3-9]\d)\.")) return path;
                }
            } catch {}
        }
        throw new Exception("Atlas could not start its bundled runtime. Download a fresh copy of the tracker.");
    }
    static void Extract() {
        Directory.CreateDirectory(root);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Atlas.zip"))
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)) {
            foreach(var entry in zip.Entries) {
                if(entry.Name.Length==0)continue;
                var file=Path.GetFullPath(Path.Combine(root,entry.FullName));
                if(!file.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Unexpected package path.");
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                entry.ExtractToFile(file,true);
            }
        }
    }
// Observe only explicitly opted-in function keys while the game is foreground.
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    static bool GameActive(){
        uint pid;
        if(GetWindowThreadProcessId(GetForegroundWindow(),out pid)==0)return false;
        try{using(var proc=Process.GetProcessById((int)pid)){
            return Regex.IsMatch(proc.ProcessName,"^Entropia(Universe)?(64)?$",RegexOptions.IgnoreCase);
        }}catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        return false;
    }
    static bool uiTest;
    static int uiResult=1;
    static string sdk=root;
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr LoadLibrary(string name);
    static Assembly ResolveSdk(object sender,ResolveEventArgs args){
        var name=new AssemblyName(args.Name).Name;
        if(name!="Microsoft.Web.WebView2.Core"&&name!="Microsoft.Web.WebView2.WinForms")return null;
        return Assembly.LoadFrom(Path.Combine(sdk,name+".dll"));
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    Action<string> dispatch;
    bool[] registered=new bool[24];
    void SetKeys(string[] keys){
        for(int i=0;i<24;i++)if(registered[i]){
            UnregisterHotKey(Handle,1200+i);registered[i]=false;
        }
        if(keys==null)return;
        string conflicts="";
        for(int i=0;i<24&&i+1<keys.Length;i++){
            string key=keys[i+1];
            if(!Regex.IsMatch(key,@"^(Ctrl\+Alt|Ctrl\+Shift|Alt\+Shift)\+[1-9]$"))continue;
            uint mod=key.StartsWith("Ctrl+Alt")?3u:key.StartsWith("Ctrl")?6u:5u;
            if(!uiTest&&!(registered[i]=RegisterHotKey(Handle,1200+i,mod|0x4000u,key[key.Length-1])))conflicts+=key+" ";
        }
        dispatch("conflict|"+conflicts.Trim());
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x312){
            int sid;if(!closing&&slotKeys.TryGetValue(m.WParam.ToInt32(),out sid)){slotPicker.InvokeSlot(sid);return;}
            int i=m.WParam.ToInt32()-1200;
            if(i>=0&&i<24&&registered[i])dispatch("weapon"+i);
        }
        base.WndProc(ref m);
    }
    class Banner : AtlasFloat {
        internal AtlasFloat[] parts=new AtlasFloat[11];
        string[] last;
        public void TogglePart(int i){
            var label=cells[i];
            if(parts[i]!=null){
                Controls.Add(label);parts[i].Dispose();parts[i]=null;
            }else{
                var f=new AtlasFloat("Atlas | "+label.Text.Split('\n')[0],TopMost){ClientSize=new Size(275,114)};
                f.Beside(label);f.Resize+=(s,e)=>{label.SetBounds(12,31,f.Width-24,f.Height-44);f.PlaceGrip();};
                f.FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;BeginInvoke(new Action(()=>TogglePart(i)));}};
                parts[i]=f;f.Controls.Add(label);f.PlaceGrip();
            }
            UpdatePanel(last);
        }
        public void DockAll(){for(int i=0;i<11;i++)if(parts[i]!=null)TogglePart(i);}
        protected override void Dispose(bool disposing){
            if(disposing&&parts!=null)foreach(var f in parts)if(f!=null)f.Dispose();
            if(disposing)options.Dispose();
            base.Dispose(disposing);
        }
        public Label[] cells=new Label[15];
        Point grab;
        internal readonly Button more=Chip("More",51);
        internal readonly ContextMenuStrip options=new ContextMenuStrip();
        internal bool slim;
        public Banner(Action<string> send):base("Entropia Atlas | Atlas Tracker"){
            Text="Entropia Atlas | Atlas Tracker";
            var slimButton=Chip("Slim",46);Extra(slimButton);
            slimButton.Click+=(s,e)=>send("slimMode");
            more.Dock=DockStyle.None;more.Visible=false;Controls.Add(more);
            var menu=Chip("Stats",49);Extra(menu);
            menu.Click+=(s,e)=>options.Show(menu,0,menu.Height);
            more.Click+=(s,e)=>options.Show(more,0,more.Height);
            options.Items.Add("Slim banner",null,(s,e)=>send("slimMode"));
            options.Items.Add("Fit to screen",null,(s,e)=>{manual=false;UpdatePanel(last);});
            options.Items.Add("Overlay",null,(s,e)=>{TopMost=!TopMost;PaintPin();});
            options.Items.Add(new ToolStripSeparator());
            string[] labels={"TT return","Net PED","Loot PED","Last mob DPS","Spend PED","Timer","DPP","Buffs","Estimated kills","Critical rate","Markup %","Pet","Quick buffs"};
            for(int j=0;j<labels.Length;j++){
                int field=j;options.Items.Add(labels[j],null,(s,e)=>send("bannerField"+field));
            }
            options.Items.Add("Hide banner",null,(s,e)=>Hide());
            options.Opening+=(s,e)=>{
                ((ToolStripMenuItem)options.Items[0]).Checked=slim;
                ((ToolStripMenuItem)options.Items[2]).Checked=TopMost;
                for(int j=0;j<labels.Length;j++)((ToolStripMenuItem)options.Items[4+j]).Checked=last[6][j]=='1';
            };
            title.TextChanged+=(s,e)=>{more.ForeColor=title.Text=="Atlas Tracker"?Color.WhiteSmoke:Color.Gold;more.Text=title.Text=="Atlas Tracker"?"More":"! More";};
            MinimumSize=new Size(320,110);
            BackColor=Color.FromArgb(7,23,34);StartPosition=FormStartPosition.Manual;
            var bounds=Screen.PrimaryScreen.WorkingArea;
            ClientSize=new Size(Math.Min(1190,bounds.Width-30),76);
            Location=new Point(bounds.Left+(bounds.Width-Width)/2,bounds.Top+24);
            var logo=logoBox=new PictureBox{Image=Image.FromFile(Path.Combine(root,"tools","atlas-logo-v4.png")),SizeMode=PictureBoxSizeMode.Zoom};
            logo.SetBounds(14,35,153,60);Controls.Add(logo);
            for(int i=0;i<cells.Length;i++){
                var l=new ContrastLabel{UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Color.White};
                cells[i]=l;Controls.Add(l);
                if(i<11){int slot=i;l.DoubleClick+=(s,e)=>TogglePart(slot);l.Cursor=Cursors.SizeAll;}
            }
            VisibleChanged+=(s,e)=>{if(last!=null)UpdatePanel(last);};
            DragHandle(logo);
            for(int j=0;j<11;j++)DragHandle(cells[j]);
            MouseDown+=Grab;MouseMove+=MovePanel;
            FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
            Resize+=(s,e)=>{if(last!=null&&!layoutBusy)UpdatePanel(last);};
            Paint+=(s,e)=>{using(var b=new SolidBrush(ForeColor)){e.Graphics.FillRectangle(b,0,Height-3,Width,3);}};
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        void Grab(object sender,MouseEventArgs e){var f=((Control)sender).FindForm();grab=new Point(Cursor.Position.X-f.Left,Cursor.Position.Y-f.Top);}
        void MovePanel(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)((Control)sender).FindForm().Location=new Point(Cursor.Position.X-grab.X,Cursor.Position.Y-grab.Y);}
        PictureBox logoBox;
        bool layoutBusy;
        int fontSize;
        public void UpdatePanel(string[] fields){
            if(fields.Length!=7+cells.Length||fields[6].Length!=13||fields[0]!="banner")return;
            last=fields;int opacity,size;
            if(!int.TryParse(fields[1],out opacity)||!int.TryParse(fields[2],out size))return;
            if(!Regex.IsMatch(fields[3]+fields[4],"^#[a-fA-F0-9]{6}#[a-fA-F0-9]{6}$"))return;
            FillLevel(opacity);
            BackColor=TransparencyKey=opacity==0?Surface:ColorTranslator.FromHtml(fields[3]);ForeColor=ColorTranslator.FromHtml(fields[4]);
            size=Math.Max(9,Math.Min(16,size));
            int count=0;
            for(int i=0;i<11;i++)if(parts[i]==null&&fields[i+7]!="")count++;
            int quick=0;
            for(int i=11;i<cells.Length;i++)if(fields[i+7]!="")quick++;
            layoutBusy=true;
            bool changed=slim!=(fields[5]=="1");
            slim=fields[5]=="1";bar.Visible=!slim;more.Visible=slim;
            if(changed)manual=false;
            int width=ClientSize.Width;
            if(slim){
                size=Math.Min(11,size);
                int screen=Screen.FromControl(this).WorkingArea.Width-24;
                int total=count+quick;
                int cellW=size*10+12;
                if(!manual)Width=width=Math.Max(320,Math.Min(screen,72+total*cellW));
                int across=Math.Max(1,(width-72)/cellW),lines=Math.Max(1,(total+across-1)/across);
                int lineH=size*4+10;
                MinimumSize=new Size(320,lines*lineH);
                Height=lines*lineH;
                if(changed||!manual)Left=Math.Max(Screen.FromControl(this).WorkingArea.Left,Math.Min(Left,Screen.FromControl(this).WorkingArea.Right-Width));
                logoBox.Visible=false;
                more.SetBounds(width-68,3,50,lineH-7);
                int index=0;
                for(int i=0;i<cells.Length;i++){
                    var l=cells[i];l.Text=(fields[i+7]??"");l.Visible=l.Text!="";
                    if(fontSize!=size){var old=l.Font;l.Font=new Font("Segoe UI Semibold",size);if(fontSize!=0)old.Dispose();}
                    l.ForeColor=i==0||i==5?ForeColor:Color.WhiteSmoke;
                    if(i<11&&parts[i]!=null){
                        var f=parts[i];f.Visible=Visible&&l.Text!="";f.FillLevel(opacity);f.BackColor=f.TransparencyKey=BackColor;l.SetBounds(12,31,f.Width-24,f.Height-44);continue;
                    }
                    if(l.Text=="")continue;
                    int colW=(width-72)/Math.Min(across,total-(index/across)*across);
                    l.TextAlign=ContentAlignment.MiddleCenter;l.BackColor=BackColor;
                    l.SetBounds(3+(index%across)*colW,(index/across)*lineH,colW-3,lineH-3);
                    index++;
                }
                fontSize=size;layoutBusy=false;PlaceGrip();Invalidate();return;
            }
            if(!manual){
                width=Math.Max(360,Math.Min(Screen.FromControl(this).WorkingArea.Width-30,Math.Max(183+count*(size*9+34),quick*220+26)));
                Width=width;
            }
            int left=width>=500?175:8;
            logoBox.Visible=left>8;
            int cols=Math.Max(1,Math.Min(count,(width-left-12)/(size*9+22)));
            int qcols=Math.Max(1,Math.Min(quick,(width-20)/200));
            int rows=count==0&&quick>0&&left==8?0:Math.Max(1,(count+cols-1)/cols),qr=(quick+qcols-1)/qcols;
            int rowH=Math.Max(66,size*5);
            int needed=45+(rows+qr)*rowH;
            MinimumSize=new Size(320,Math.Min(needed,Screen.FromControl(this).WorkingArea.Height-20));
            Fit(needed);
            rowH=Math.Max(rowH,(Height-45)/(rows+qr));
            int idx=0,qidx=0;
            for(int i=0;i<cells.Length;i++){
                var l=cells[i];l.Visible=fields[i+7]!="";
                if(fontSize!=size){var old=l.Font;l.Font=new Font("Segoe UI Semibold",size);if(fontSize!=0)old.Dispose();}
                l.ForeColor=i==0||i==5?ForeColor:Color.WhiteSmoke;
                l.Text=fields[i+7];
                if(i<11&&parts[i]!=null){
                    var f=parts[i];f.FillLevel(opacity);f.BackColor=f.TransparencyKey=BackColor;l.SetBounds(12,31,f.Width-24,f.Height-44);
                    f.Visible=Visible&&l.Text!="";continue;
                }
                if(l.Text=="")continue;
                if(i<11){
                    l.BackColor=BackColor;l.TextAlign=ContentAlignment.MiddleLeft;
                    int col=(width-left-10)/Math.Min(cols,count-(idx/cols)*cols);
                    l.SetBounds(left+(idx%cols)*col,32+(idx/cols)*rowH,col-4,rowH-2);idx++;
                }
                else{
                    int w=(width-24)/Math.Min(qcols,quick-(qidx/qcols)*qcols);
                    l.SetBounds(12+(qidx%qcols)*w,32+(rows+qidx/qcols)*rowH,w-6,rowH-4);qidx++;l.Cursor=Cursors.Hand;
                    l.TextAlign=ContentAlignment.MiddleCenter;l.BackColor=opacity==0?BackColor:ControlPaint.Light(BackColor,.08f);
                }
            }
            fontSize=size;layoutBusy=false;PlaceGrip();Invalidate();
        }
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    async Task TestRestore(bool hidden){
        var hwnd=Handle;var id=engine.Id;
        if(hidden)ToTray();else WindowState=FormWindowState.Minimized;
        await Task.Delay(150);
        if(Visible==hidden||!ShowInTaskbar||!tray.Visible||(!hidden&&WindowState!=FormWindowState.Minimized))throw new IOException("Taskbar / tray visibility");
        var launch=new ProcessStartInfo(Application.ExecutablePath,isolated?"":"--ui-test"){UseShellExecute=false,CreateNoWindow=true};
        using(var child=Process.Start(launch)){
            for(int i=0;i<80&&(!child.HasExited||!Visible||WindowState==FormWindowState.Minimized);i++)await Task.Delay(50);
            if(!child.HasExited||child.ExitCode!=0||!Visible||WindowState==FormWindowState.Minimized||tray.Visible||Handle!=hwnd||engine.HasExited||engine.Id!=id)throw new IOException("Secondary launch failed");
        }
    }
    async void OpenApp(){
        try{
            var browser=new Microsoft.Web.WebView2.WinForms.WebView2{Dock=DockStyle.Fill,DefaultBackgroundColor=BackColor};
            Controls.Add(browser);browser.BringToFront();
            var env=await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null,Path.Combine(Directory.GetParent(root).Parent.FullName,uiTest?"TestView":"View"),new Microsoft.Web.WebView2.Core.CoreWebView2EnvironmentOptions("--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows"));
            await browser.EnsureCoreWebView2Async(env);
            var core=browser.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled=false;
            core.NavigationStarting+=(s,e)=>{if(e.Uri!=url)e.Cancel=true;};
            var picker=slotPicker=new Picker(this,x=>core.ExecuteScriptAsync("window.slotCommand('"+x+"')"));
var pickerBar=new Panel{Height=29,Dock=DockStyle.Top,BackColor=BackColor};
Controls.Add(pickerBar);browser.BringToFront();picker.Attach(pickerBar,false);keyStatus=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};pickerBar.Controls.Add(keyStatus);keyStatus.BringToFront();
FormClosed+=(src,evt)=>{ReleaseSlotKeys();picker.Dispose();};
var banner=new Banner(x=>core.PostWebMessageAsString(x));int budgetSignals=0;
            for(int i=11;i<banner.cells.Length;i++){
                string action=i==11?"pet":"quick"+(i-12);
                banner.cells[i].Click+=(s,e)=>core.PostWebMessageAsString(action);
            }
inspect=js=>core.ExecuteScriptAsync(js);            safeRestart=async ()=>{
                browser.Enabled=false;
                try{return await core.ExecuteScriptAsync("!!(profilesReady && pauseReady && !setupBusy && !holding && !saving && (!tracking || data?.pausedAt) && !el('review').open)")== "true";}
                finally{browser.Enabled=true;}
            };
            dispatch=msg=>core.PostWebMessageAsString(msg);
            var pulse=new System.Windows.Forms.Timer{Interval=500};
            pulse.Tick+=(sender,args)=>{if(!closing&&!browser.IsDisposed)core.PostWebMessageAsString("pulse");};
            FormClosed+=(sender,args)=>pulse.Dispose();
            Rectangle fullBounds=Rectangle.Empty;bool wasMax=false;
            bool bannerFixture=false;string[] metrics=null;string lootList=null;
            var panels=new HuntFloat[3];string[] display=null;string[] panelData=null,buffOptions=null;
            FormClosed+=(s,e)=>{SetKeys(null);banner.Dispose();foreach(var panel in panels)if(panel!=null)panel.Close();};

            var watchKeys=new int[2];var tokens=new string[2];var held=new bool[2];
            var watch=new System.Windows.Forms.Timer{Interval=45};
            watch.Tick+=(sender,args)=>{
                if(closing||browser.IsDisposed||!GameActive()){held[0]=held[1]=true;return;}
                for(int i=0;i<2;i++)if(watchKeys[i]>0){
                    bool down=GetAsyncKeyState(111+watchKeys[i])<0;
                    if(down&&!held[i])core.PostWebMessageAsString("castEstimate|"+i+"|"+tokens[i]);
                    held[i]=down;
                }
            };
            FormClosed+=(sender,args)=>watch.Dispose();
            core.WebMessageReceived+=async (s,e)=>{
                if(e.Source!=url)return;
                string msg=e.TryGetWebMessageAsString(); if(msg.StartsWith("tierShow|")){Stocks(msg.Substring(9).Split('|'),()=>core.PostWebMessageAsString("tierClosed"));return;}if(msg=="tierHide"){if(tierHud!=null&&!tierHud.IsDisposed)tierHud.Hide();return;}if(msg=="tierSound"){if(!uiTest)System.Media.SystemSounds.Beep.Play();return;}
                if(msg.StartsWith("clock|")){
 var fields=msg.Split('|');
 if(fields.Length!=5)return;
 var token=Uri.UnescapeDataString(fields[4]);
 if(!Regex.IsMatch(token,@"^(adjust\|[0-9]+\|[0-9]+|carry\|[A-Za-z0-9%_().~!*'-]+)$"))return;
 BeginInvoke(new Action(async ()=>{
 using(var box=new ClockBox(Uri.UnescapeDataString(fields[1]),int.Parse(fields[2]),fields[3])){
  var owner=Form.ActiveForm??this;
  if(box.ShowDialog(owner)==DialogResult.OK){
   var ser=new System.Web.Script.Serialization.JavaScriptSerializer();
   var applied=await core.ExecuteScriptAsync("applyRemaining("+ser.Serialize(token)+","+ser.Serialize(box.input.Text)+")");
   if(applied!="true")Console.WriteLine("Timer rejected");
  }
 }
 }));return;
}
if(msg=="recoverHeader"&&panels[2]!=null)panels[2].Header(false);if(msg.StartsWith("picker|")){picker.Update(msg.Substring(7));SyncSlotKeys();}if(msg=="pickerOff"){picker.state=null;ReleaseSlotKeys();picker.Refresh();}if(msg=="loaded"){
 pulse.Start();
 bool low=false;
 Action target=()=>{
   if(browser.IsDisposed||closing)return;
   bool next=!Visible||WindowState==FormWindowState.Minimized;
   if(next==low)return;
   try{
    core.MemoryUsageTargetLevel=next
     ?Microsoft.Web.WebView2.Core.CoreWebView2MemoryUsageTargetLevel.Low
     :Microsoft.Web.WebView2.Core.CoreWebView2MemoryUsageTargetLevel.Normal;
    low=next;
    Console.WriteLine("memory "+core.MemoryUsageTargetLevel);
   }catch(NotImplementedException){Console.WriteLine("unsupported");}
    catch(System.Runtime.InteropServices.COMException){Console.WriteLine("unavailable");}
    catch(InvalidOperationException){Console.WriteLine("closed");}
 }; Resize+=(sender,args)=>target(); VisibleChanged+=(sender,args)=>target();target();
}

                
                
                if(!uiTest&&msg.StartsWith("observe|")){
                    watch.Stop();var args2=msg.Split('|');
                    for(int i=0;i<2;i++){
                        string token=tokens[i]=args2.Length==3?args2[i+1]:"0";
                        watchKeys[i]=Regex.IsMatch(token,@"^([1-9]|1[012]):[a-zA-Z0-9-]+$")?int.Parse(token.Split(':')[0]):0;held[i]=true;
                    }
                    if(watchKeys[0]+watchKeys[1]>0)watch.Start();
                    return;
                }
                if(msg=="updates"&&!uiTest)updates.CheckNow();
                else if(msg=="link-account"&&!uiTest&&!paired)await LinkAccount();
                else if(msg=="reconnect"&&!uiTest){tray.Text="Atlas Tracker - reconnect to share";if(tray.Visible)tray.ShowBalloonTip(7000,"Atlas reporting paused","Reconnect under Public broadcasts in Tracker. Private hunts still work.",ToolTipIcon.Warning);}
                else if(msg=="mini:on"&&fullBounds.IsEmpty){
                    wasMax=WindowState==FormWindowState.Maximized;WindowState=FormWindowState.Normal;
                    fullBounds=Bounds;MinimumSize=new Size(310,180);
                    Size=new Size(Math.Min(580,Width),Math.Min(385,Height));
                }else if(msg=="mini:off"&&!fullBounds.IsEmpty){
                    WindowState=FormWindowState.Normal;MinimumSize=new Size(480,380);Bounds=fullBounds;fullBounds=Rectangle.Empty;
                    if(wasMax)WindowState=FormWindowState.Maximized;
                }else if(msg=="tray")ToTray();
                else if(msg=="budgetChime"){
                    if(uiTest)budgetSignals++;
                    else try{System.Media.SystemSounds.Exclamation.Play();}catch(InvalidOperationException){}
                }
                else if(msg.StartsWith("budget:")){
                    banner.title.Text=msg.Length>7?msg.Substring(7):"Atlas Tracker";
                    banner.title.ForeColor=msg.Length>7?Color.Gold:Color.WhiteSmoke;
                }
                else if(msg=="mainPin"){TopMost=!TopMost;dispatch("mainPin:"+(TopMost?"on":"off"));}
                else if(msg.StartsWith("buffOptions|")){
                    buffOptions=msg.Split('|');
                    foreach(var window in panels)if(window!=null)window.SetBuffs(buffOptions);
                }
                else if(msg.StartsWith("lootList|")){
                    lootList=msg.Substring(9);
                    foreach(var window in panels)if(window!=null)window.Loot(lootList);
                }
                else if(msg.StartsWith("metrics|")){
                    metrics=msg.Split('|');
                    foreach(var window in panels)if(window!=null)window.Metrics(metrics);
                }
                else if(msg.StartsWith("midnight|")){display=msg.Split('|');foreach(var panel in panels)if(panel!=null)panel.Display(display);}
                else if(msg.StartsWith("huntPanel|")){
                    panelData=msg.Split('|');
                    foreach(var window in panels)if(window!=null)window.RefreshData(panelData);
                }
                else if(msg=="interactive"||msg=="compact"||(msg=="toggle"&&!banner.slim)){
                    int slot=msg=="toggle"?2:msg=="compact"?1:0;
                    if(panels[slot]!=null){if(slot!=0)panels[slot].Close();else panels[slot].Activate();return;}
                    var panel=panels[slot]=new HuntFloat(slot!=0,dispatch,uiTest);
                    panel.Midnight(slot,uiTest);panel.Display(display);
                    panel.FormClosed+=(sender,args)=>{panels[slot]=null;if(slot==1&&!closing)dispatch("compact:off");};
                    panel.SetBuffs(buffOptions);if(lootList!=null)panel.Loot(lootList);if(metrics!=null)panel.Metrics(metrics);if(panelData!=null)panel.RefreshData(panelData);
                    panel.Show();if(slot==1)dispatch("compact:on");
                }
                else if(msg=="dock"){banner.DockAll();foreach(var panel in panels)if(panel!=null)panel.DockAll();}
                else if(msg.StartsWith("keys|"))SetKeys(msg.Split('|'));
                else if(msg=="toggle"){if(banner.Visible)banner.Hide();else banner.Show();}
                else if(!bannerFixture&&msg.StartsWith("banner|")){
                    bool was=banner.slim;banner.UpdatePanel(msg.Split('|'));
                    if(!was&&banner.slim&&panels[2]!=null){panels[2].Close();banner.Show();}
                    else if(was&&!banner.slim&&banner.Visible){banner.Hide();await core.ExecuteScriptAsync("window.chrome.webview.postMessage('toggle')");}
                }
                else if(msg=="loaded"&&uiTest){
                    for(int i=0;i<80;i++){
                        if(await core.ExecuteScriptAsync("!!(gear&&data)")=="true")break;
                        await System.Threading.Tasks.Task.Delay(100);
                    }
                    if(isolated){if(!Visible||!ShowInTaskbar||tray.Visible)throw new IOException("Startup visibility");}
                    else if(Visible||!tray.Visible){Console.Error.WriteLine("Tray start failed");Close();return;}
                    RestoreTracker();
                    Reporter(true);
                    if(reporter==null)throw new IOException("Reporter lock failed");
                    ToTray();
                    if(Visible||!tray.Visible||engine.HasExited||reporter==null)throw new IOException("Minimize must preserve Relay");
                    Reporter(false);RestoreTracker();
                    Console.WriteLine("Minimize to tray and reporter lock passed");
                    string report=await core.ExecuteScriptAsync(@"(()=>{
                     try{
                      if(!el('atlasUpdates')||el('atlasUpdates').textContent!=='Check for updates')return 'Missing update control';
                      if(!gear||!data)return 'Loading failed';
                      el('relayOptions').click();
                      if(!el('share').disabled||(!el('linkAtlas').offsetHeight&&!el('sharingOptions').hasAttribute('data-paired')))return 'Relay setup failed';
                      el('sharingOptions').open=false;page('hunt');setupView(false);
                      if(document.getElementById('startup')||document.getElementById('resumeReports'))return 'Unexpected sign-in control';
                      page('goals');
                      el('goalKind').value='hit';el('goalKind').onchange();
                      el('goalName').value=gear.weapons.find(w=>/nano.blade.*modified/i.test(w.name)).name;
                      goalOptions(true);
                      if(el('goalPanel').hidden||el('goalTarget').value!=='140')return 'Weapon goal failed';
                      if(!el('goalHint').textContent.includes('Swordsman (Hit)'))return 'Hit profession missing';
                      drawGoals([{kind:'profession',role:'Swordsman (Hit)',name:'Blade (Hit)',base:139.5,target:140,since:1,series:[{at:2,value:139.75,ms:3600000}]}]);
                      if(!el('goalCards').textContent.includes('25 weighted points')||!el('goalCards').textContent.includes('LEVELS / HOUR'))return 'Profession chart failed';
                      el('goalKind').value='skill';el('goalKind').onchange();
                      if(![...el('goalChoices').options].some(o=>o.value==='Rifle'))return 'Skill list failed';
                      drawGoals([{kind:'skill',name:'Rifle',base:12,target:20,since:1,series:[{at:2,value:14,ms:3600000}]}]);
                      if(!el('goalCards').querySelector('svg')||!el('goalCards').textContent.includes('6 points'))return 'Goal chart failed';
                      page('hunt');
                      const visible=e=>e.getClientRects().length>0;
                      if(!visible(el('browse'))||!visible(el('start'))||visible(el('pill'))||visible(el('finish'))||visible(el('targets')))return 'Quick start layout failed';
                      if(!visible(el('basicChoice'))||!el('start').disabled)return 'Missing log did not block start';
                      logState='ready';preflight();
                      if(!el('start').disabled)return 'Missing loadout was silent';
                      el('basicHunt').click();
                      if(el('start').disabled||!el('costPreview').textContent.includes('No spend'))return 'Basic hunt setup failed';
                      el('basicHunt').click();logState='';preflight();
                      el('moreSetup').click();
                      if(!visible(el('pill'))||!visible(el('targets')))return 'More options failed';
                      el('moreSetup').click();el('quickGear').click();
                      if(!visible(el('nickname'))||visible(el('start')))return 'Weapon shortcut failed';
                      el('weapon').value='mod nano';el('weapon').oninput();
                      const match=[...el('weaponMatches').children].find(b=>/Mayhem Nano-Blade, Modified/i.test(b.textContent));
                      if(!match||!visible(match))return 'Weapon search failed';
                      match.click();if(el('quickSave').disabled||!visible(el('quickSave'))||!el('quickPrice').textContent.includes('PEC'))return 'Quick weapon cost failed';
                      el('weapon').value=gear.weapons.find(x=>x.id==='nexus-weapons-3103').name;el('weapon').oninput();
                      el('amp').value='nexus-weaponamplifiers-211';calculate();
                      if(build?.amp!=='Mayhem Trauma Amplifier 7'||build.maxBase!==327||Math.abs(build.pec-62.21)>.00001||!el('gear-state').textContent.includes('Overamped'))return 'Void amp failed '+JSON.stringify(build);
                      el('slots').value=6;calculate();
                      const sword=gear.weapons.find(x=>x.id==='nexus-weapons-3103'),arson=gear.weapons.find(x=>/arsonistic/i.test(x.name)&&x.pec>0);
                      if(sword.ammo!=3400||sword.decay!=4||Math.abs(build.maxBase-457.8)>.00001||Math.abs(build.pec-(54.4+6.4+24.21))>.00001||!arson)return 'Enhanced Void failed '+JSON.stringify([sword,build,!!arson]);
                      const sample={kits:[{...build,count:3},{weapon:arson.name,pec:arson.pec,count:1}],intervals:[],pills:[],extra:0};
                      if([3,400].some(n=>Math.abs(rotationTotals(sample,1000,n).total-(3*.8501+arson.pec/100))>.000001)||killPrice({hits:1},sample)!=null)return 'Paid casts failed';
                      el('slots').value=0;calculate();
                      const w=gear.weapons.find(x=>x.name==='Stable Turrelion Assassinator');
                      el('nickname').value='Main rifle';el('hotkey').value='Ctrl+Alt+1';
                      el('weapon').value=w.name;el('weapon').oninput();
                      for(const side of ['left','right']){
                        const ring=gear.rings.find(r=>r.slot.toLowerCase().startsWith(side)&&r.effects.some(e=>e.name==='Reload Speed Increased'));
                        if(!ring)return 'No ring for '+side;
                        el(side).value=ring.name;el(side).oninput()
                      }
                      if(!build.left||!build.right||!build.reload||!build.pec)return 'Ring selection failed';
                      el('armor').value='Perfected Imperium';el('clothing').value='Stable Turrelion Coat';
                      el('amp').value=gear.amps.find(a=>a.name==='Stable Turrelion Amp').id;
                      el('scope').value='Stable Turrelion Scope';el('sight').value='Stable Turrelion Sight';
                      buildPetOptions('Tezlapod','',true);
                      el('buildPassive').value=codeFor(gear.pets.find(x=>x.name==='Tezlapod').effects.find(e=>e.value===13));calculate();
                      if(build.critBonus<33||!build.armor||!build.amp||!build.sight||!build.scope||!build.passive)return 'Equipment failed '+JSON.stringify(build);
                      const beforeDpp=run;
                      run={...fresh(),kits:[{weapon:'Test',pec:10,count:null}]};
                      const proof=dppBasis({damage:470,hits:10,weaponUses:12,combat:{out:{evades:1,dodges:1}}},1.2);
                      run=beforeDpp;
                      if(!proof.includes('12 outgoing attempts')||!proof.includes('3.9167'))return 'DPP comparison failed '+proof;
                      const dose=[{name:'Test dose',slot:'pill',start:10,end:20,bonus:10}];
                      const basePanel=panelLoadout(build,9,dose,{}),boostPanel=panelLoadout(build,10,dose,{});
                      if(!['Stable Turrelion Amp','Perfected Imperium','Test dose','DPS','DPP',fmt(projected(build,dose,10,{}).damage)+' dmg'].every(x=>boostPanel.includes(x))||basePanel.includes('Test dose')||basePanel!==panelLoadout(build,20,dose,{}))return 'Loadout preview failed '+boostPanel;
                      window.checkDone='';
                      (async()=>{
                       await el('addKit').onclick();await el('addKit').onclick();
                       const saved=await (await fetch('profiles')).json();
                       if(saved.selected!=='Main rifle'||saved.profiles.filter(p=>p.name==='Main rifle').length!==1||el('profile').value!=='Main rifle'||run.kits.length!==1)throw Error('Save failed '+el('saveNote').textContent);
                       el('profile').value='';selectProfile();
                       for(const [id,dmg,pec,slots,ampId,head,torso] of [
 [2017,460,111.76,8,212,'Exceptional Vanguard Casque Replica (M,L)','Perfected Gorgon Harness (M,L)'],
 [1986,457.5,109.6314,7,107,'Paneleon Spec Imperium Head Guard','Lotus Armor Harness'],
 [2798,31.3,6.617,0,0,'','Warmonger Harness'],[2900,275,55,0,0,'','']]){
 const w=gear.weapons.find(a=>a.id==='nexus-weapons-'+id);
 el('nickname').value='Armor '+id;el('weapon').value=w.name;el('weapon').oninput();
 el('slots').value=slots;el('head').value=head;el('torso').value=torso;
 if(ampId)el('amp').value='nexus-weaponamplifiers-'+ampId;
 if(id===1986){el('scope').value='Longreach 4';el('sight2').value='Bullseye 8'}
 el('left').value=id===1986?'Easter Ring 2021':'Summer Ring 2018';el('right').value='Christmas Ring 2021';
 calculate();
 if(!build||Math.abs(build.maxBase-dmg)>.001||!build.pec||Math.abs(build.pec-pec)>.001||build.critBonus!==30||build.reload!==15||build.critChance!==(id===2017?5.5:id===1986?8:4.5))throw Error('Gear stats '+JSON.stringify(build));
 await el('addKit').onclick();el('profile').value='';selectProfile();el('profile').value='Armor '+id;selectProfile();
 if(run.kits[0]?.weapon!==w.name||el('head').value!==head||el('torso').value!==torso||!el('right').value||!el('left').value||build.maxBase!==dmg)throw Error('Armor restore '+id);
 el('profile').value='';selectProfile();
 }
 for(const [id,dmg,cost] of [[3112,69,12.6],[908,73,16.22],[799,62,15.005],[824,91,22.733],[1498,40,9.993],[16,43,10.396],[2463,28,6.756],[2587,90,22.3],[1348,58,14.448],[375,62,14.93],[934,46,11.17],[3115,378,143.25],[2907,75,16.304],[3131,126,null]]){
 const w=gear.weapons.find(x=>x.id==='nexus-weapons-'+id);
 el('nickname').value='Panel '+id;el('weapon').value=w.name;el('weapon').oninput();
 if(id===2907)el('amp').value='nexus-weaponamplifiers-228';
 if(id===799||id===824){
 el('armor').value=id===799?'Ghost':'Hyperion';el('plate').value='Modified Imperium Plate';
 el('healChip').value='nexus-medicalchips-50';el('implant').value=gear.implants.find(x=>x.name.includes('The Mole')).name;calculate();
 if(build.maxBase!==0)throw Error('Mole penalty');
 if(id===799)el('implant').value='';
 }
 calculate();
 if(!build||build.maxBase!==(id===824?0:dmg)||(cost===null?!build.manualWeapon:Math.abs(build.pec-cost)>.00001))throw Error('Build '+id+' '+JSON.stringify(build));
 await el('addKit').onclick();
 el('profile').value='';selectProfile();el('profile').value='Panel '+id;selectProfile();
 if(id===3112&&(w.name!=='Vortex Cutter, Unique'||build.rate!==34||Math.abs(run.kits[0].pec-12.6)>.001||!el('gear-state').textContent.includes('39.2 DPS')))throw Error('Vortex Cutter restore failed');
 if(id===908&&(build.rate!==62||Math.abs(build.eff-76.8)>.001||w.ammo!==900||Math.abs(run.kits[0].pec-16.22)>.001||!el('gear-state').textContent.includes('Weapon Cells or Universal Ammo')))throw Error('Augmented EP-38 restore failed');
 if(run.kits[0]?.weapon!==w.name)throw Error('Restore '+id+' '+el('saveNote').textContent);
 if(id===799||id===824){
 if(!el('buildCaps').textContent.includes('Block 3%')||!el('armor').value||el('healChip').value!=='nexus-medicalchips-50'||(id===824&&!el('implant').value))throw Error('Defense '+el('buildCaps').textContent);
 tracking=true;liveControls();el('castResto').click();el('castResto').click();if(run.healChipUses!==1||+el('cost').value!==0.0164)throw Error('Resto duplicate '+run.healChipUses+' '+el('cost').value);el('healChipCount').value=2;el('healChipCount').oninput();
 if(!el('healChipSpend').textContent.includes('120 Mind Essence')||+el('cost').value!==0.0328)throw Error('Healing '+el('healSpend').textContent);
 tracking=false;
 }
 el('profile').value='';selectProfile();liveControls();
 }
 el('nickname').value='Orb and EX-120';
                       el('weapon').value=gear.weapons.find(x=>x.id==='nexus-weapons-3146').name;el('weapon').oninput();
                       el('amp').value='nexus-weaponamplifiers-295';el('healChip').value='';el('healer').value='nexus-medicaltools-258';calculate();
                       if(build?.maxBase!==567||build.pec!==101.5||build.rate!==20)throw Error('Cannon stats failed '+JSON.stringify(build));
                       await el('addKit').onclick();
                       el('profile').value='';selectProfile();el('profile').value='Orb and EX-120';selectProfile();
                       if(el('healer').value!=='nexus-medicaltools-258'||el('amp').value!=='nexus-weaponamplifiers-295'||el('healPanel').hidden)throw Error('Orb and cannon restore failed');
                       tracking=true;liveControls();el('healCount').value=1;el('healCount').oninput();
                       if(+el('cost').value!==0.00005)throw Error('Orb cost failed '+el('cost').value);
                       tracking=false;el('profile').value='';selectProfile();liveControls();
                       el('buildChip').value='acid-cloak-chip-l';for(const [id,dmg,chance] of [['nexus-weaponamplifiers-300',3,2.2],['oblivion-precision-focus-patched',15,2.3],['santis-aetherlens',30,2.5]]){
                        el('weapon').value='Caustic Chip 8 (L)';el('weapon').oninput();
                        const f=gear.focuses.find(x=>x.id===id);
                        el('nickname').value='QA '+id;el('mfFocus').value=f.name;calculate();
                        if(build.critBonus!==dmg||build.critChance!==2+chance||el('focusRow').hidden)throw Error('Focus stats '+JSON.stringify(build));
                        if(dmg===3?Math.abs(build.pec-28.97)>.0001:build.pec!==null)throw Error('Focus cost failed');
                        await el('addKit').onclick();
                        const n='QA '+id;el('profile').value='';selectProfile();el('profile').value=n;selectProfile();
                        if(build?.focus!==f.name||run.kits[0]?.focus!==f.name||dmg!==3&&automatic())throw Error('Focus restore failed '+id+' '+el('saveNote').textContent);
                        el('profile').value='';selectProfile()
                       }
                       if(gear.plates.length<250||gear.implants.length<34||gear.matrices.length<10)throw Error('Missing catalog options');
                       el('weapon').value='Caustic Chip 8 (L)';el('weapon').oninput();calculate();
                       const bareChip=build.pec;
                       el('implant').value='NeoPsion Mindforce Implant, Augmented';calculate();
                       if(!el('implantInfo').textContent.includes('30%')||build.pec!==bareChip)throw Error('Implant absorption failed');
                       el('implant').value=gear.implants.find(x=>x.name.includes('Glass Cannon')).name;calculate();
                       if(build.bonus!==3)throw Error('Glass Cannon failed');
                       el('implant').value=gear.implants.find(x=>x.name.includes('Prototype')).name;calculate();
                       if(!el('implantInfo').textContent.includes('Healing Increased'))throw Error('Prototype failed');
                       el('implant').value=gear.implants.find(x=>x.name.includes('Harlequin')).name;
                       el('armor').value='Hyperion, Augmented';el('armor').onchange();
                       for(const id of Object.keys(armorSlots))el(id).selectedIndex=2;
                       calculate();if(build.pieces!=='0')throw Error('Armor override failed');
                       el('armor').onchange();if(build.pieces!=='7'||el('head').value)throw Error('Set reset failed');
                       el('feet').selectedIndex=2;el('plate').value=gear.plates.find(x=>x.name.includes('Serpent')&&x.name.includes('Perfected')).name;
                       el('clothing').value='Regicide Coat';el('clothing2').value='The Silver Crown of Sahar';
                       el('weapon').value=gear.weapons.find(x=>x.id==='nexus-weapons-3103').name;el('weapon').oninput();
                       el('amp').value='nexus-weaponamplifiers-211';el('slots').value=6;calculate();
                       const noMatrix=build.pec;
                       el('matrix').value='Mayhem M-Matrix Alpha (L)';el('absorber').value='ArMatrix Extender P15 (L)';
                       el('nickname').value='Mixed armor';calculate();
                       if(Math.abs(build.pec-noMatrix-.019)>.00001||build.steal<5||build.specialCrit!==100||!el('opticsRow').hidden||build.unpriced||!build.plate||!build.clothing2)throw Error('Mixed build '+JSON.stringify(build));
                       await el('addKit').onclick();
                       el('profile').value='';selectProfile();el('profile').value='Mixed armor';selectProfile();
                       if(!build?.feet||!build.matrix||!build.absorber||!el('gear-state').textContent.includes('15%')||build.pieces!=='6'||!build.clothing2||build.specialCrit!==100)throw Error('Mixed restore '+el('saveNote').textContent);
                       el('profile').value='';selectProfile();
                       el('buildChip').value='acid-cloak-chip-l';el('nickname').value='Scout';el('hotkey').value='Ctrl+Shift+2';
                       const other=gear.weapons.find(x=>x.id==='nexus-weapons-3103');
                       el('weapon').value=other.name;el('weapon').oninput();el('amp').value='nexus-weaponamplifiers-211';await el('addKit').onclick();
                       el('profile').value='';selectProfile();el('profile').value='Scout';selectProfile();
                       if(el('amp').value!=='nexus-weaponamplifiers-211'||run.kits[0]?.amp!=='Mayhem Trauma Amplifier 7')throw Error('Mayhem amp restore failed');
                       if(el('buildChip').value!=='acid-cloak-chip-l'||el('chipPanel').hidden)throw Error('Chip restore failed');
                       tracking=true;liveControls();el('castChip').click();
                       const cast=run.pills.at(-1);
                       if(!cast||cast.end-cast.start!==600000||latestPills().length||!el('chipSummary').textContent.includes('2600 Mind Essence'))throw Error('Chip timer failed');
                       for(let i=0;i<=10;i++){
                        buffDisplay(cast.start+i*60000);
                        if(!el('chipClock').textContent.includes(i===10?'Expired':(10-i)+'× · +'+(20-i*2)+'%'))throw Error('Stack change failed '+i);
                       }
                       if(chipStatus(defensiveChip(),cast,cast.start+55000).next!==5)throw Error('Tooltip countdown');
                       buffDisplay(current());el('endChip').click();if(!cast.cancelled)throw Error('End chip failed');
                       tracking=false;run.pills=[];liveControls();
                       if(el('profile').value!=='Scout'||run.kits[0].weapon!==other.name)throw Error('Second profile failed '+el('saveNote').textContent);
                       el('profile').value='Main rifle';selectProfile();
                       if(el('hotkey').value!=='Ctrl+Alt+1'||run.kits[0].weapon!==w.name)throw Error('Hotkey restore failed');
                       const picture=await new Promise(r=>document.createElement('canvas').toBlob(r,'image/jpeg'));
                       photoFolder={name:'QA',async *values(){yield {kind:'file',name:'Atlas-HoF-2026-10-10T01-02-00.000Z-abcd1234.jpg',getFile:()=>picture};yield {kind:'file',name:'other.jpg'}}};
                       await refreshGallery();
                       if(el('thumbs').children.length!==1||!el('thumbs').querySelector('canvas'))throw Error('Thumbnail failed');
                       el('thumbs').firstChild.click();await el('large').decode();el('photo').close();photoFolder=null;
                       if(selectedEffect().critical!==13||!el('liveBuild').textContent.includes('Perfected Imperium'))throw Error('Restore failed');
                       window.checkDone='ok'
                      })().catch(e=>window.checkDone=e.stack);
                      return 'ok'
                     }catch(e){return String(e.stack)}
                    })()");
                    if(report!="\"ok\""){Console.Error.WriteLine(report);Close();return;}
                    for(int i=0;i<60;i++){
                        if(await core.ExecuteScriptAsync("!!window.checkDone")=="true")break;
                        await System.Threading.Tasks.Task.Delay(100);
                    }
                    report=await core.ExecuteScriptAsync(@"(()=>{
                     try{
                      if(window.checkDone!=='ok')return window.checkDone||'Save timeout';
                      if(tracking)return 'Expected preview';
                      if(!el('start').getClientRects().length)return 'Start hidden after save';
                      el('moreSetup').click();
                      changePet(false);
                      el('pill').value='AccuStim 5mg';el('pill').onchange();el('pillStart').click();
                      el('food').value='Catfish Steak';el('food').onchange();el('foodStart').click();
                      if(run.pills.length!==2||!el('remaining').textContent.includes('Catfish'))return 'Buff start failed';
                      run.pills[0].end=Date.now()-1;render();
                      if(!el('remaining').textContent.includes('expired'))return 'Expiry failed';
                      if(!el('price').disabled)return 'Empty markup enabled';
                      choosePet('Tezlapod','');
                      const crit=effectsForPet().find(e=>e.value===13);
                      el('passive').value=codeFor(crit);el('passive').onchange();el('petState').click();
                      if(selectedEffect().critical!==13||!el('petEffect').textContent.includes('13'))return 'Pet toggle failed';
                      el('petState').click();if(selectedEffect().critical)return 'Pet remained active';
                      library.favorites=['pill:HyperStim 10mg','pill:DevaStim 15mg'];drawFavorites();
                      el('favorites').firstChild.click();el('favorites').lastChild.click();
                      if(latestPills().filter(x=>x.end>current()).length!==2)return 'Pinned timers failed';
                      for(const name of ['AccuStim 10mg','MediStim 10mg','Neurobiotic Booster A1 10mg']){
                        el('pill').value=name;el('pill').onchange();el('pillStart').click()
                      }
                      if(el('pillList').children.length!==5)return 'Five pill preview failed';
                      el('pillList').lastChild.querySelector('button').click();
                      if(el('pillList').children.length!==4)return 'End pill failed';
                      tracking=true;liveControls();
                      if(!el('finish').getClientRects().length||el('quickGear').getClientRects().length)return 'Live layout failed';
                      addCustom({slot:'pet',name:'Test pet',stat:'Damage Done Increased',value:4,note:'Test'});
                      choosePet('Test pet','');changePet(true);if(selectedEffect().damage!==4)return 'Custom pet failed';
                      data.hits=100;data.weaponUses=100;data.skills={s:{name:'Rifle',amount:3,gains:1,unknown:0}};
                      // The setup timers predate this synthetic hunt, so they carry effects only.
                      for(const p of run.pills)p.carry=true;
                      const uses=run.pills.length;
                      panelUseBuff('pill|HyperStim%2010mg');
                      if(run.pills.length!==uses+1||run.pills.at(-1).name!=='HyperStim 10mg')return 'Panel buff failed';
                      if(!(run.pills.at(-1).cost>0))return 'Missing pill cost';
                      const originalBuffs=run.pills,previousChip=run.kits[0].chip;
                      run.pills=[];run.castLog=[];
                      const shield=gear.chips.find(c=>c.name==='Ember Aegis Chip (L)');
                      run.kits[0].chip=shield.id;recordCast(shield);recordCast(shield);
                      if(run.pills.length!==1||cooldownLeft(gear.chips.find(c=>c.name==='Ice Shield Chip (L)'),current())<1)return 'Cooldown failed';
                      for(let i=0;i<2;i++){panelUseBuff('pill|HyperStim%2010mg');run.pills.at(-1).paid=.30}
                      render();
                      const groups=[...consumption().values()];
                      const resultCost=reviewTotals(10,0,0,groups.map(g=>({...g,include:true}))).total;
                      if(groups.length!==2||groups[1].qty!==2||resultCost!==10.73||(9-resultCost).toFixed(2)!=='-1.73'||(900/resultCost).toFixed(2)!=='83.88')return 'Chip + renewals failed '+resultCost;
                      run.kits[0].chip=previousChip;run.castLog=[];run.pills=originalBuffs;
                      run.pills.at(-1).carry=true;render();
                      const burst={loot:12500,drops:[{name:'Oil',qty:2,value:4000},{name:'Hide',qty:5,value:6500},{name:'Oil',qty:1,value:2000}]};
                      if(lastDropText({lastDrop:burst})!=='Total  1.25 PED\nOil   ·   0.60 PED\nHide   ·   0.65 PED'||lastDropText({lastDrop:burst},true)!=='Total  1.25 PED\n3 × Oil   ·   0.60 PED\n5 × Hide   ·   0.65 PED')return 'Last Drop breakdown failed';
                      if(lastDropText({lastDrop:{loot:95808,drops:[{name:'Shrapnel',qty:95808,value:95808}]}})!=='Total  9.5808 PED\nShrapnel   ·   9.5808 PED')return 'Shrapnel precision failed';
                      data.kills=Array.from({length:25},(_,i)=>({through:(i+1)*20,hits:20,damage:1528,total:(i+1)*1528,seconds:22,at:data.start+28000*(i+1),loot:41888,drops:[{name:'Shrapnel',value:41888,qty:41888}]}));
                      {
                       const fixture=[[1,426100,100],[49,245000,101],[244370,244391,101],[61,122000,101],[44,44000,100],[5,20000,100],[8,8000,550],[6,6000,500],[6,3000,250],[1,100,100]];
                       const oldRates=rates;rates={};data.items={};data.loot=0;render();
                       if(el('huntRate').textContent!=='—'||el('huntTT').textContent!=='0.0000')return 'Empty loot totals failed';
                       fixture.forEach(([qty,value,rate],i)=>{
                        const name='Sample '+i;data.items['item:'+name]={name,qty,value};rates['item:'+name]=rate;data.loot+=value;render();
                       });
                       el('lootSearch').value='Sample 2';render();
                       if(el('items').rows.length!==1||!el('huntQty').textContent.includes('244,551')||el('huntTT').textContent!=='111.8591'||el('huntRate').textContent!=='106.31%'||el('huntWithMU').textContent!=='118.9205'||!el('huntExtra').textContent.includes('+7.0614'))return 'Filtered hunt totals failed';
                       if(el('manualMU').open)return 'Manual markup should be closed';
                       page('drops');const inline=el('items').querySelector('input');
                       if(!inline.getClientRects().length)return 'MU editor hidden';
                       inline.focus();inline.value='112.5';el('lootSearch').value='';data.items['item:Sample 9'].value=500000;render();
                       if(document.activeElement!==inline||inline.value!=='112.5')return 'Incoming drop interrupted markup';
                       inline.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter'}));
                       if(rates['item:Sample 2']!==112.5||inline.closest('tr').cells[4].textContent!=='27.4940'||el('huntWithMU').textContent!==el('adjusted').textContent)return 'Inline markup failed '+[rates['item:Sample 2'],inline.closest('tr').cells[4].textContent,el('huntWithMU').textContent,el('adjusted').textContent].join(' / ');
                       inline.focus();inline.value='500';inline.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}));
                       if(inline.value!=='112.5')return 'Cancel markup failed';
                       inline.focus();inline.value='-5';inline.dispatchEvent(new Event('change'));inline.blur();
                       if(inline.value!=='112.5')return 'Negative markup accepted';
                       const mode=inline.closest('tr').querySelector('select');
                       for(const [kind,total] of [['stack','25.4391'],['each','244394.4391']]){
                        mode.value=kind;mode.onchange();inline.value='1';inline.dispatchEvent(new Event('change'));inline.blur();
                        if(inline.closest('tr').cells[4].textContent!==total||el('live-markup').textContent!==el('huntRate').textContent)return 'TT plus '+kind+' failed '+JSON.stringify([inline.closest('tr').cells[4].textContent,mode.value,inline.value,inline.validationMessage,rates['item:Sample 2'],inline.isConnected]);
                       }
                       rates=oldRates;page('hunt');
                      }
                           data.items={'item:Shrapnel':{name:'Shrapnel',value:10000,qty:10000}};data.loot=10000;data.damage=150;render();
                      data.weaponUses=112;data.combat.out.evades=12;render();
                      if(Math.abs(+el('cost').value-112*build.pec/100)>.00001||el('actual').textContent!==fmt(data.damage/(112*build.pec),4)||!el('dppBasis').textContent.includes('12 non-damaging attempts'))return 'Outgoing attempt cost failed '+el('dppBasis').textContent;
                      data.weaponUses=100;data.combat.out.evades=0;
                      data.combat.out.hits=50;data.combat.out.crits=3;
                      data.combat.incoming.hits=3;data.combat.incoming.evades=2;render();
                      if(!el('combatLive').textContent.includes('6.00%')||!el('combatLive').textContent.includes('40.00%')||!csvText(data).includes('Critical hits'))return 'Observed combat rates failed';
                      el('rate').value=120;el('price').click();
                      if(el('huntRate').textContent!=='120.00%'||el('huntWithMU').textContent!=='1.2000'||el('adjusted').textContent!=='1.2000'||+el('cost').value!==+build.pec.toFixed(4)||el('actual').textContent==='—')return 'Receipt or spend failed';
                      if(!csvText({...data,...settings()}).includes('Rifle')||!el('skills').textContent.includes('Rifle'))return 'Skills CSV failed';
                      el('bannerModules').querySelector('input').checked=false;
                      if(!prefs().hidden.includes('Banner:TT return'))return 'Visibility failed';
                      if(!el('hold').getClientRects().length)return 'Pause hidden';
                      const sample={start:1000,end:12000,pausedMs:1000,hits:3,damage:100,spendPED:1,loot:20000,adjusted:20000,weapons:['A']};
                      page('history');showHunts([sample,{...sample,start:2000,end:13000,spendPED:3,loot:10000}]);
                      {
                       const old=returnRows,active=liveReturn;
                       returnRequest++;returnRows=[sample,{...sample,start:2000,spendPED:3,loot:10000,adjusted:25000},{...sample,start:3000,spendPED:null}];
                       liveReturn=null;el('huntPeriod').value='all';
                       if(!updateReturns().includes('75.00%')||!el('rangeMetrics').innerText.includes('112.50%'))return 'Running returns weighting failed '+updateReturns();
                       el('rangeHud').click();if(!prefs().returnsPanel||!enabled.has('Running returns'))return 'Running returns visibility';
                       el('rangeHud').click();
                       el('huntPeriod').value='custom';el('huntFrom').value='2020-03-01';el('huntTo').value='2020-03-01';
                       if(!updateReturns().includes('0 hunts')||!el('huntFrom').getClientRects().length)return 'Date controls';
                       el('huntPeriod').value='all';el('huntFrom').value=el('huntTo').value='';
                       returnRows=old;liveReturn=active;updateReturns();
                      }
                      if(el('trend').children.length!==2)return 'Graph failed';
                      el('journal').querySelectorAll('input').forEach(x=>x.click());el('compare').click();
                      const total=el('compareBody').rows[2];
                      if(!el('comparison').open||total.cells[8].textContent!=='75.00%'||total.cells[4].textContent!=='10.00')return 'Compare failed';
                      el('comparison').close();page('hunt');
                      el('budget').value=0;render();
                      if(el('spentText').textContent!=='No budget')return 'Budget failed';
                      {
                       const demo={start:123456};const alert=el('budgetNotice');
                       if(!el('cyclePanel').hidden)return 'Budget expanded by default';
                       el('budgetBtn').click();if(el('cyclePanel').hidden)return 'Budget did not open';
                       el('budgetBtn').click();el('budgetSound').checked=true;
                       checkBudget(899.99,demo,1000);if(!alert.hidden)return 'Early warning';
                       checkBudget(900,demo,1000);checkBudget(955,demo,1000);
                       if(alert.hidden||warnedAt!==1||!alert.textContent.includes('45.00 PED left'))return 'Missing budget warning '+alert.textContent;
                       checkBudget(1000,demo,1000);checkBudget(1001,demo,1000);
                       if(warnedAt!==2||!alert.textContent.includes('reached'))return 'Limit not detected';
                       el('budgetSound').checked=false;checkBudget(1100,demo,900);
                       checkBudget(1200,demo,0);if(!alert.hidden||warnedAt!==0)return 'Budget not cleared';
                       el('budgetSound').checked=true;
                       el('layoutBtn').click();
                       const pick=k=>el('layoutPick').querySelector('[data-pick='+k+']');
                       pick('loot').lastChild.click();
                       if(document.querySelector('main>.grid').firstElementChild.id!=='top-ret'||prefs().cardOrder[0]!=='ret')return 'Stats reorder failed';
                       pick('loot').children[1].click();pick('budgetLeft').firstChild.click();
                       if(el('top-budgetLeft').hidden)return 'Budget widget failed';
                       pick('budgetLeft').firstChild.click();pick('hub').lastChild.click();
                       if(el('encounters').nextElementSibling!==el('hub'))return 'Block move failed';
                       pick('hub').children[1].click();pick('combat').firstChild.click();
                       if(!prefs().hideBlocks.includes('combat'))return 'Block hiding failed';
                       pick('combat').firstChild.click();el('layoutBtn').click();
                      }
                      const originalRefunds=data.refunds;
                      data.refunds=[{kind:'Damage',value:8000}];
                      run.pills.push({name:'Test food',slot:'food'},{name:'Test food',slot:'food'});
                      openReview();
                      const food=reviewLines.find(x=>x.name==='Test food'),enh=reviewLines.find(x=>x.name==='Damage enhancers');
                      if(data.hits>2&&!el('burstReview').hidden){
                       const orig=el('weaponSpend').value;
                       el('bonusHits').value=2;el('bonusHits').oninput();
                       if(Math.abs(+el('weaponSpend').value-killPrice({hits:data.hits-2},run))>.00001)return 'Burst correction failed';
                       el('bonusHits').value=0;el('weaponSpend').value=orig;
                      }
                      if(!el('review').open||food.qty!==2||enh.qty!==1)return 'Review failed';
                      food.include.checked=enh.include.checked=true;food.unit.value=1;enh.markup.value=150;
                      const result=calculateReview();
                      if(Math.abs(result.total-result.base-result.repair-result.other-2.4)>.00001)return 'Cost failed';
                      el('review').close();run.pills.splice(-2);data.refunds=originalRefunds;
                      const choice=el('topChoices').querySelector('input');choice.click();choice.click();
                      render();
                      run.kits.push({...run.kits[0],name:'Second',hotkey:'Ctrl+Alt+2'});
                      el('spendMethod').value='timer';el('spendMethod').onchange();
                      fire(0);fire(1);if(active()?.index!==1||!run.intervals[0].end)return 'Switch failed';
                      return 'ok'
                     }catch(e){return String(e.stack)}
                    })()");
                    if(report!="\"ok\""){Console.Error.WriteLine(report);Close();return;}
                    await Task.Delay(150);
                    if(budgetSignals!=2){Console.Error.WriteLine("Budget signals: "+budgetSignals);Close();return;}
                    Console.WriteLine("Budget thresholds, mute, clearing, layout visibility and order passed");
                    if(Environment.GetEnvironmentVariable("ATLAS_PREVIEW")=="yes"){
                        string sample=await core.ExecuteScriptAsync(@"(()=>{
                          try{
                           refresh=async()=>{};holding=false;seq++;tracking=false;run=fresh();
                           const name='A&P Series Mayhem LR-60, Augmented';
                           restore({name,weapon:name,enhancers:0,pet:'Tezlapod',out:true},false);calculate();
                           if(build?.weapon!==name)return 'LR-60 missing';
                           run.kits=[{...build,name,count:null,prior:0}];populate([{name,kits:run.kits}],name);
                           el('profileName').value=name;el('spendMethod').value='hits';el('extra').value=0;
                           choosePet('Tezlapod','');el('passive').value=codeFor(effectsForPet().find(e=>e.value===13));changePet(true);
                           el('budget').value=150;data.start=Date.now()-715000;data.end=null;data.pausedAt=null;data.hits=500;data.weaponUses=500;data.loot=1047200;data.damage=38200;data.sharing='Private only';
                           data.items={'item:Shrapnel':{name:'Shrapnel',value:1047200,qty:1047200}};
                           data.kills.forEach((k,i)=>{k.loot=41888+[0,-22100,8200,-15500,29400,-5000,12600,-31200,18000,6000,-9200,8800,-14000,14000,-8800,9200,-6000,-18000,31200,-12600,5000,-29400,15500,-8200,22100][i];k.drops=[{name:'Shrapnel',value:k.loot,qty:k.loot}]});
                           data.skills={s:{name:'Rifle',amount:3.26,gains:16,unknown:0}};
                           tracking=true;data.running=true;liveControls();page('hunt');render();el('path').value='Documents/Entropia Universe/chat.log';
                           if(el('plot').querySelectorAll('rect').length!==24)return 'Expected 24 encounter bars';
                           if(el('axis').children.length!==24||el('axis').firstChild.textContent!=='2'||el('axis').lastChild.textContent!=='25'||el('plot').querySelectorAll('.cost').length!==24||!el('plot').querySelector('.gap')||!el('plot').querySelector('.gain'))return 'Missing cost comparison or kill numbers';
                           el('scopeLimit').value='12';el('scopeLimit').onchange();
                           if(el('plot').querySelectorAll('rect').length!==12)return 'Range failed';
                           el('scopeLimit').value='24';el('scopeLimit').onchange();
                           el('layoutBtn').click();const btn=el('layoutPick').querySelector('button');
                           if(!btn||el('layoutPick').hidden)return 'Missing widget editor';
                           btn.click();if(!el('top-loot').hidden)return 'Widget still visible';
                           btn.click();el('layoutBtn').click();
                           el('giveBeta').click();if(!el('betaNotes').open)return 'Feedback failed';el('betaNotes').close();
                           for(const id of ['profileNote','notice','saveNote','keyNote','sync'])set(id,'');
                           return 'ready'
                          }catch(e){return String(e.stack)}
                        })()");
                        if(sample!="\"ready\""){Console.Error.WriteLine(sample);Close();return;}
                        foreach(var screen in new[]{"preview","build","goals","setup"}){
                            if(screen=="build")await core.ExecuteScriptAsync("page('build')");
                            if(screen=="goals")await core.ExecuteScriptAsync(@"page('goals');goalRequest++;goalOptions(false);set('goalNotice','');drawGoals([{kind:'skill',name:'Rifle',base:5200,target:5300,since:Date.now()-604800000,series:[4,16,20,39,48,67,72].map((v,i)=>({at:Date.now()-(6-i)*86400000,value:5200+v,ms:3600000}))}]);");
                            if(screen=="setup")await core.ExecuteScriptAsync("tracking=false;page('hunt');liveControls();el('path').value='';if(!el('logSetup').textContent.includes('CHAT LOG'))throw Error('Missing log heading');set('activityNote','');set('status','Ready');set('profileNote','')");
                            await System.Threading.Tasks.Task.Delay(420);
                            using(var image=File.Create(Path.Combine(Environment.CurrentDirectory,"tracker-"+screen+".png")))
                                await core.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,image);
                        }
                    }
                    await core.ExecuteScriptAsync("el('mainPin').click();el('overlay').click();el('native').click()");
                    await Task.Delay(250);
                    if(!TopMost||panels[0]==null||panels[1]==null||!panels[0].Visible||!panels[1].Visible||panelData==null||panelData.Length<13){
                        Console.Error.WriteLine("Tracker window controls failed");Close();return;
                    }
                    panels[0].Detach(1);
                    await core.ExecuteScriptAsync("el('mainPin').click();el('dock').click();el('native').click()");
                    await Task.Delay(250);
                    if(TopMost||panels[1]!=null||panels[0].parts[1]!=null){Console.Error.WriteLine("Reattach or HUD close failed");Close();return;}
                    var livePanel=panels[0];
                    await core.ExecuteScriptAsync(@"(()=>{
                        tracking=true;data.end=null;data.pausedAt=null;data.running=true;
                        window.testTicks=0;window.originalFetch=window.fetch;
                        window.fetch=(url,...args)=>url==='state'?Promise.resolve({ok:true,json:async()=>({...data,lastDrop:{loot:4300,drops:[{name:'Test receipt '+(++window.testTicks),qty:1,value:4300}]}})}):originalFetch(url,...args);
                        run.pills=[{name:'HyperStim 10mg',slot:'pill-test',cost:0,start:Date.now(),end:Date.now()+3600000}];
                        for(const key of ['Returns','Combat','Buff','Last drop','Loot chart'])enabled.add(key);
                        liveControls();render()
                    })()");
                    var placement=Bounds;
                    WindowState=FormWindowState.Minimized;
                    await Task.Delay(100);
                    if(!ShowInTaskbar||!Visible||WindowState!=FormWindowState.Minimized)throw new IOException("Missing taskbar button");
                    ShowWindow(Handle,9);
                    await Task.Delay(100);
                    if(!Visible||Bounds!=placement||tray.Visible)throw new IOException("Restore placement");
                    await TestRestore(false);
                    await TestRestore(true);
                    string windowProof=await core.ExecuteScriptAsync("[tracking,data.running,data.pausedAt,!!(tracking&&data.running&&!data.pausedAt)]");
                    Console.WriteLine("Restored "+Bounds+" / "+placement+" live "+livePanel.Visible+" / "+(panels[0]==livePanel)+" hunt "+windowProof);
                    if(!livePanel.Visible||panels[0]!=livePanel||Bounds!=placement||!windowProof.EndsWith(",true]"))throw new IOException("Hunt or overlay changed on restore");
                    Console.WriteLine("Taskbar, restore, second launch from minimized and tray, hunt and overlay continuity passed");
                    ToTray();
                    var ticks=new System.Collections.Generic.HashSet<string>();
                    var drops=new System.Collections.Generic.HashSet<string>();
                    for(int i=0;i<18;i++){
                        await Task.Delay(250);
                        if(panelData[10].Contains("HyperStim"))ticks.Add(panelData[10]);
                        if(panelData[11].Contains("Test receipt"))drops.Add(panelData[11]);
                    }


                    Console.WriteLine("Hidden dashboard over 4.5s: "+ticks.Count+" timer readings, "+drops.Count+" simulated receipt updates");
                    if(ticks.Count<4||drops.Count<6)throw new Exception("Stale panel "+panelData[10]+" "+panelData[11]);
                    if(metrics==null||metrics.Length!=39)throw new Exception("Metric payload");
                    livePanel.SelectStat(14,true);livePanel.Tile(14,true);
                    if(!livePanel.tiles[14].Visible)throw new Exception("Hit tile missing");
                    livePanel.tiles[14].Size=new Size(230,110);livePanel.DockAll();
                    if(livePanel.tiles[14]!=null||!livePanel.selected[14])throw new Exception("Tile reattach");
                    livePanel.SelectStat(14,false);
                    livePanel.Detach(4);livePanel.parts[4].Close();
                    await Task.Delay(500);
                    if(livePanel.parts[4]!=null||livePanel.cards[4].Visible)throw new Exception("Panel close must hide");
                    await core.ExecuteScriptAsync("window.fetch=originalFetch;tracking=false;page('settings')");
                    if(await core.ExecuteScriptAsync("!!el('settingsUpdate').offsetWidth")!="true")throw new Exception("Settings update button hidden");
                    RestoreTracker();
                    Console.WriteLine("Hidden ticks, last drop, selectable stats, tile resize, dock, hide and Settings passed");
                    var oldSize=Size;
                    await core.ExecuteScriptAsync("page('hunt');el('compact').click()");
                    await Task.Delay(250);
                    if(Width>580||Height>385)throw new Exception("Compact dashboard bounds");
                    await core.ExecuteScriptAsync("el('compact').click()");
                    await Task.Delay(250);
                    if(Size!=oldSize)throw new Exception("Dashboard size restore");
                    panels[0].Close();
                    Console.WriteLine("Manual startup, native Interactive Panel, HUD, weapon target and skill graph passed");
                    ToTray();
                    if(Visible||!tray.Visible){Close();return;}
                    RestoreTracker();
                    if(!Visible||tray.Visible){Close();return;}
                    // The synthetic banner owns its values after the live feed checks.
                    bannerFixture=true;
                    var demo="banner|80|11|#071722|#63efd1|1|1111111111111|TT|Net|Loot|DPS|Spend|Time|DPP|Buffs|Kills|Crit|MU|Pet|Quick||".Split('|');
                    banner.UpdatePanel(demo);banner.Show();banner.manual=true;banner.Width=510;
                    int wrapped=banner.Height;banner.Width=1740;
                    if(banner.Height>=wrapped||banner.Height>58||!banner.more.Visible||banner.bar.Visible||banner.cells[10].Text!="MU")throw new Exception("Slim banner reflow failed");
                    var preview=Environment.GetEnvironmentVariable("ATLAS_STRIP_PREVIEW");
                    if(!String.IsNullOrEmpty(preview)){
                        var sampleStrip="banner|100|9|#0B1825|#68E2DA|1|1111111011100|TT RETURN\n106.25%|NET PED\n+5.0000|LOOT PED\n85.0000|LAST MOB DPS\n117.34|SPEND PED\n80.0000|HUNT\n00:08:25|LIVE DPP\n4.1600||EST KILLS\n37|CRIT %\n2.25%|MARKUP\n103.52%||||".TrimEnd('|').Split('|');
                        Array.Resize(ref sampleStrip,22);for(int i=18;i<22;i++)sampleStrip[i]="";
                        banner.Width=1190;banner.UpdatePanel(sampleStrip);if(banner.Height!=46)throw new Exception("Extra banner row");
                        using(var bmp=new Bitmap(banner.Width,banner.Height)){
                            banner.DrawToBitmap(bmp,banner.ClientRectangle);bmp.Save(preview,System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                    demo[5]="0";banner.UpdatePanel(demo);
                    if(!banner.bar.Visible||banner.more.Visible)throw new Exception("Restore full banner failed");
                    Console.WriteLine("Slim banner width, wrapping and restore passed");
                    banner.Show();banner.TogglePart(3);if(banner.cells[3].Parent==banner)throw new Exception("Detach failed");
                    if(banner.parts[3]==null||!banner.parts[3].TopMost)throw new Exception("Banner part missing");
                    banner.parts[3].pin.PerformClick();
                    if(banner.parts[3].TopMost||!banner.TopMost)throw new Exception("Banner overlay coupling");
                    banner.DockAll();
                    foreach(bool compact in new[]{true,false}){
                        string picked=null;var check=new HuntFloat(compact,x=>picked=x,true);
                        var model="huntPanel|63|11|90|#071722|#63efd1|Running|100%|DPS|Rifle|Food|Oil|106.31%|All time|0|1|Switch".Split('|');
                        check.RefreshData(model);check.Show();
                        if(!check.cards[5].Visible||check.data[5].Text!="106.31%")throw new Exception("Markup panel failed");
                        check.SetBuffs("buffOptions|pill|HyperStim%2010mg|1|food|Test|0".Split('|'));
                        check.Detach(3);
                        ((ToolStripMenuItem)check.buffs.Items[0]).DropDownItems[0].PerformClick();
                        if(!check.addBuff.Visible||picked!="useBuff|pill|HyperStim%2010mg"||check.cards[3].Controls[1].BackColor!=Color.Transparent)throw new Exception("Detached buff menu failed");
                        check.SetBuffs(null);check.Detach(3);
                        check.pin.PerformClick();check.Detach(0);
                        var part=check.parts[0];part.pin.PerformClick();part.Width=400;check.Width=610;
                        if(check.TopMost||!part.TopMost||check.cards[0].Parent!=part||check.cards[0].Width<360)throw new Exception("Panel overlay or resize failed");
                        check.DockAll();int full=check.Height;model[1]="1";check.RefreshData(model);
                        if(check.parts[0]!=null||check.Height>=full||!check.cards[0].Visible||check.cards[1].Visible)throw new Exception("Panel reflow failed");
                        if(compact){
                            check.manual=true;check.Size=new Size(220,400);check.Arrange();
                            if(check.Width!=220||check.Height>140||check.cards[0].Right>check.Width)throw new Exception("Compact HUD excess space "+check.Size);
                            if(!String.IsNullOrEmpty(preview)){
                                model[1]="43";model[6]="Tracking locally · 00:08:25";
                                model[7]="TT return  106.25%     Net  +5.0000 PED\nLoot  85.0000     Spend  80.0000";
                                model[8]="DPS  117.34     D/PEC  4.1600     Crit  2.25%";
                                model[10]="HyperStim 10mg  12:45";
                                model[12]="103.52% weighted MU\nMarkup +2.9920 PED\nWith MU  87.9920 PED";
                                check.RefreshData(model);
                                using(var bmp=new Bitmap(check.Width,check.Height)){
                                    check.DrawToBitmap(bmp,check.ClientRectangle);bmp.Save(Path.ChangeExtension(preview,"hud.png"),System.Drawing.Imaging.ImageFormat.Png);
                                }
                            }
                            check.Width=650;model[1]="63";check.RefreshData(model);
                            if(check.cards[1].Left<=check.cards[0].Left)throw new Exception("HUD columns failed");
                        }
                        try{
                        model[1]="63";model[12]="105%";model[11]=String.Join("\n",new string[15]).Replace("\n","Oil  2.0000 PED\n")+"End";
                        check.Width=300;check.RefreshData(model);
                        for(int k=0;k<6;k++)check.ResizeCard(k,65);
                        check.manual=true;check.requestedHeight=200;check.Height=200;check.Arrange();
                        var view=check.bodies[4];
                        if(!view.thumb.Visible||view.thumb.Width!=3||!check.area.thumb.Visible||check.bodies[5].thumb.Visible)throw new Exception("Scroll indicators "+view.thumb.Visible+" "+check.area.thumb.Visible+" "+check.bodies[5].thumb.Visible);
                        view.ScrollTo(40);check.area.ScrollTo(250);
                        for(int k=0;k<10;k++)check.RefreshData(model);
                        if(view.page.Top!=-40||check.area.page.Top>=0)throw new Exception("Refresh lost scroll");
                        if(!String.IsNullOrEmpty(preview)&&compact){
                            using(var bmp=new Bitmap(check.Width,check.Height)){
                                check.DrawToBitmap(bmp,check.ClientRectangle);bmp.Save(Path.ChangeExtension(preview,"dock.png"),System.Drawing.Imaging.ImageFormat.Png);
                            }
                        }
                        check.Detach(4);check.parts[4].manual=true;check.parts[4].Height=105;
                        check.DockAll();check.Width=610;check.RefreshData(model);
                        if(check.cards[4].Height!=61||check.Height!=200)throw new Exception("Reattach lost sizing");
                        for(int k=0;k<6;k++)if(k!=4&&check.cards[k].Height!=65)throw new Exception("Docked height reset");
                        check.FitCards();
                        if(check.cards[4].Height<=65)throw new Exception("Restore automatic sizing");
                        }catch(Exception err){Console.Error.WriteLine(err);Close();return;}
                        model[1]="127";check.RefreshData(model);check.ResizeCard(6,70);check.Detach(6);check.DockAll();
                        if(!check.cards[6].Visible||check.data[6].Text!="All time"||check.cards[6].Height!=70)throw new Exception("Returns module");
                        var proof=new HuntFloat(compact,x=>{},true);
                        proof.Width=compact?306:460;
                        var sampleMetrics=new string[39];
                        sampleMetrics[1]="1,1.3;1.4,1.6;2.5,1.3;1,1.6;0.8,1.2;1.8,1.2;1.9,1.3;0.4,1.2;2.3,1.1;1.5,1.2";
                        string[] stats={"106.25%","+5.0000","85.0000","80.0000","117.34","4.1600","2.25%"};
                        Array.Copy(stats,0,sampleMetrics,2,stats.Length);
                        proof.Metrics(sampleMetrics);proof.RefreshData("huntPanel|155|11|100|#071722|#63efd1|Tracking locally  ·  00:08:25|Return|Combat||HyperStim 10mg  59:57\nAccuStim 10mg  59:53|Total  2.0000 PED\n1 × Robot Oil   ·   2.0000 PED||".Split('|'));
                        proof.Show();proof.SetBuffs("buffOptions|pill|HyperStim|1".Split('|'));
                        if(!String.IsNullOrEmpty(preview))using(var bmp=new Bitmap(proof.Width,proof.Height)){
                            proof.DrawToBitmap(bmp,proof.ClientRectangle);bmp.Save(Path.ChangeExtension(preview,compact?"small.png":"new.png"),System.Drawing.Imaging.ImageFormat.Png);
                        }
                        proof.RefreshData("huntPanel|96|11|100|#071722|#63efd1|Running||||||At trade terminal value~85.0000~0.0000~85.0000~100%|Today~106%~106%~80~85~5~5".Split('|'));
                        if(!proof.cards[5].Visible||!proof.cards[6].Visible||proof.data[6].Text!="Today")throw new Exception("Running return cards");
                        proof.Close();
                        check.Close();
                    }
                    Console.WriteLine("Independent overlay, panel resize, hide, detach and dock passed.");

                    if(banner.cells[3].Parent==banner&&banner.cells[12].Text=="Quick"&&banner.cells[3].Text=="DPS"&&banner.TopMost&&banner.Opacity==1&&Math.Abs(banner.Owner.Opacity-.8)<.01){
                        uiResult=0;Console.WriteLine("Mixed armor, 34 implants, matrix restore, accessory pairs and 18 weapon profiles including Vortex Cutter and Augmented EP-38, separate armor and seasonal rings, Mole, armor plate, restoration chip, EX-120 + EXPA-200, RDI orb cost + restore, three MindForce focus saves, Acid Cloak timer + restore, Mayhem Trauma 7 on Void, quick start, expanded setup, live hunt, Main rifle + Scout, gallery, comparison, trend, timer switching, detach, armor, optics, amp, coat, pets, five pills, food, combat rates, skills, CSV, loot, spend and banner passed.");
                    }else Console.Error.WriteLine("Final banner state failed: "+banner.cells[3].Text+" / "+banner.cells[12].Text+" "+banner.Opacity+" "+banner.TopMost);
                    Close();
                }
            };
            core.Navigate(url);
        }catch(Exception ex){if(uiTest)Console.Error.WriteLine(ex.ToString());else MessageBox.Show("Atlas needs Microsoft Edge WebView2 Runtime. Check that it is installed.\n"+ex.Message,"Atlas could not open");exitRequested=true;Close();}
    }
    AtlasLauncher(){
        Text="Entropia Atlas Tracker"; Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        var screen=Screen.PrimaryScreen.WorkingArea;ClientSize=new Size(Math.Min(1020,screen.Width-28),Math.Min(690,screen.Height-54));MinimumSize=new Size(480,380);StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.FromArgb(7,23,34);ForeColor=Color.White;
        HandleCreated+=(s,e)=>{try{int dark=1;DwmSetWindowAttribute(Handle,20,ref dark,4);int navy=0x211409,white=0xFFFFFF;DwmSetWindowAttribute(Handle,35,ref navy,4);DwmSetWindowAttribute(Handle,36,ref white,4);}catch(EntryPointNotFoundException){}};
        Controls.Add(new Label{Text="Opening Entropia Atlas…",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter});
        SetupTray();
        if(uiTest&&!isolated)Opacity=0;
        FormClosing+=(s,e)=>{
            if(e.CloseReason==CloseReason.UserClosing&&!exitRequested&&!uiTest&&url!=null&&!engine.HasExited&&(updates==null||!updates.Restarting)){
                e.Cancel=true;BeginInvoke(new Action(RequestExit));
                return;
            }
            closing=true;if(tierHud!=null)tierHud.Dispose();
        };
        Shown+=(s,e)=>{
            ListenForActivation();
            if(uiTest&&!isolated)ToTray();
            if(uiTest){var timer=new System.Windows.Forms.Timer{Interval=60000};timer.Tick+=(a,b)=>{timer.Stop();Close();};timer.Start();}
            engine.EnableRaisingEvents=true;
            engine.Exited+=(sender,args)=>{if(!closing&&IsHandleCreated)BeginInvoke(new Action(()=>{if(!uiTest)MessageBox.Show("The local tracker stopped. Please reopen Atlas.");Close();}));};
            engine.OutputDataReceived+=(sender,args)=>{
                if(closing||args.Data==null)return;
                if(args.Data=="Reporter acquire"||args.Data=="Reporter release"){
                    BeginInvoke(new Action(()=>{if(!closing)Reporter(args.Data=="Reporter acquire");}));return;
                }
                if(args.Data=="Reporter linked"){BeginInvoke(new Action(()=>{if(!closing)dispatch("pair:linked");}));return;}
                long hint;
                if(!uiTest&&args.Data.StartsWith("Atlas priority: ")&&long.TryParse(args.Data.Substring(16),out hint))BeginInvoke(new Action(()=>updates.Priority(hint)));
                var match=Regex.Match(args.Data,@"^Atlas setup: (http://127\.0\.0\.1:\d+/[a-f0-9]{48}/)$");
                if(match.Success)BeginInvoke(new Action(()=>{url=match.Groups[1].Value;OpenApp();}));
            };
            engine.BeginOutputReadLine();engine.BeginErrorReadLine();
        };
    }
    // The old release registered only this named user value. Do not touch Relay or other apps.
    static void ClearLegacyStartup(){
        const string name="Entropia Atlas Tracker";
        try{
            using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true)){
                if(key==null)return;
                string old=key.GetValue(name) as string;
                if(old!=null && old.EndsWith("\" --tray",StringComparison.OrdinalIgnoreCase) && old.StartsWith("\"",StringComparison.Ordinal))
                    key.DeleteValue(name,false);
            }
        }catch(Exception e){
            if(!(e is UnauthorizedAccessException || e is IOException || e is System.Security.SecurityException))throw;
            MessageBox.Show("Could not remove the old Atlas Tracker startup entry. Disable Entropia Atlas Tracker in Windows Startup apps.","Atlas Tracker");
        }
    }
    [STAThread] static int Main(string[] args) {
        if(args.Length>0&&args[0]=="--atlas-apply")return AtlasUpdates.Apply("tracker",args);
        if(!isolated&&args.Length==1&&args[0]=="--tray")ClearLegacyStartup();
        if(Array.Exists(args,arg=>string.Equals(arg,"--tray",StringComparison.OrdinalIgnoreCase)))return 0; // Ignore legacy logon requests.
        uiTest=(isolated&&args.Length==0)||(args.Length==1&&args[0]=="--ui-test");
        if(isolated)sdk=root=Path.Combine(Path.GetTempPath(),"AtlasWindowQA",windowQA,"Player","BUILD_ID");
        if(uiTest)Application.ThreadException+=(sender,e)=>{Console.Error.WriteLine(e.Exception);if(engine!=null&&!engine.HasExited)engine.Kill();Environment.Exit(1);};
        bool test=args.Length==1&&args[0]=="--smoke-test";
        bool first;
        string channel=@"Local\EntropiaAtlasLauncher"+(test?"Test":isolated?"WindowQA"+windowQA:uiTest?"UITest":"");
        using(activation=new EventWaitHandle(false,EventResetMode.AutoReset,channel+".Show"))
        using(var shared=System.IO.MemoryMappedFiles.MemoryMappedFile.CreateOrOpen(channel+".Owner",4))
        using(var pid=shared.CreateViewAccessor())
        using(var mutex=new Mutex(true,channel,out first)) {
            if(!first&&args.Length==1&&args[0]=="--updated"){try{first=mutex.WaitOne(15000);}catch(AbandonedMutexException){first=true;}}
            if(!first){
                if(test)return 2;
                int owner=pid.ReadInt32(0);
                if(owner>0)AllowSetForegroundWindow(owner);
                activation.Set();
                return 0;
            }
            pid.Write(0,Process.GetCurrentProcess().Id);
            if(!test&&!uiTest&&(args.Length==0||args.Length==1&&args[0]=="--updated"))ClearLegacyStartup();
            try {
                Extract();
                var info=Command(Runtime(),"tools/launch.mjs");
                if(paired){
                    info.EnvironmentVariables["ATLAS_PAIRED"]="1";
                    info.EnvironmentVariables.Remove("ATLAS_WITNESS_KEY");
                    info.EnvironmentVariables.Remove("ATLAS_DESKTOP_REPORTER");
                }else if(!test&&!uiTest){
                    info.RedirectStandardInput=true;info.EnvironmentVariables["ATLAS_DESKTOP_REPORTER"]="1";
                    string connection=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AtlasRelay","connection");
                    if(File.Exists(connection)){
                        try{
                            string relayKey=System.Text.Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(connection),null,System.Security.Cryptography.DataProtectionScope.CurrentUser));
                            if(Regex.IsMatch(relayKey,"^[a-f0-9]{64}$")){
                                info.EnvironmentVariables["ATLAS_URL"]="https://entropiaatlas.com";
                                info.EnvironmentVariables["ATLAS_WITNESS_KEY"]=relayKey;
                            }
                        }catch(System.Security.Cryptography.CryptographicException){}catch(IOException){}catch(UnauthorizedAccessException){}
                    }
                }
                if(test||uiTest){info.EnvironmentVariables["ATLAS_TEST"]="1";info.EnvironmentVariables["ATLAS_SHARE"]="no";info.EnvironmentVariables.Remove("ATLAS_WITNESS_KEY");}
                if(test||uiTest)info.EnvironmentVariables["LOCALAPPDATA"]=Path.Combine(root,uiTest?"UITest-"+Guid.NewGuid().ToString("N"):"Test");
                engine=Process.Start(info);
                if(test){
                    engine.BeginErrorReadLine();
                    Console.WriteLine(engine.StandardOutput.ReadLine());
                    Console.ReadLine();
                    return 0;
                }
                AppDomain.CurrentDomain.AssemblyResolve+=ResolveSdk;
                if(LoadLibrary(Path.Combine(sdk,"WebView2Loader.dll"))==IntPtr.Zero)throw new Exception("Missing WebView2 loader.");
                Application.EnableVisualStyles();
                Application.Run(new AtlasLauncher());
                if(uiTest)return uiResult;
                return 0;
            }catch(Exception ex){
                if(test||uiTest) Console.Error.WriteLine(ex.Message);
                else MessageBox.Show(ex.Message,"Entropia Atlas Tracker");
                return 1;
            }finally{
                if(activationWait!=null)activationWait.Unregister(null);
                if(engine!=null){try{if(!engine.HasExited){engine.Kill();engine.WaitForExit(3000);}}catch{}engine.Dispose();}
            }
        }
    }
}


