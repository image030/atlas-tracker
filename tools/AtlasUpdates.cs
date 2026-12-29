using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed class AtlasUpdates {
 const string Origin="https://entropiaatlas.com/api/desktop/";
 static string directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AtlasRelay");
#if UPDATE_TEST
 internal static void TestFolder(){directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AtlasUpdateQA",Environment.GetEnvironmentVariable("ATLAS_TEST_RUN"));}
#endif
 static string Key(){
  string path=Path.Combine(directory,"connection");
  if(!File.Exists(path))return null;
  var token=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser));
  return Regex.IsMatch(token,@"\A[a-f0-9]{64}\z")?token:null;
 }
 internal static long Verify(string line,string product,out string digest){
  var fields=line.Split('|');digest=null;
  long build;
  if(fields.Length!=5||fields[0]!="atlas-v1"||fields[1]!=product||!long.TryParse(fields[2],out build)||!Regex.IsMatch(fields[3],@"\A[a-f0-9]{64}\z"))throw new InvalidDataException();
  using(var rsa=new RSACryptoServiceProvider(new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey})){
   rsa.FromXmlString(ReleaseKey.Public);
   if(!rsa.VerifyData(Encoding.ASCII.GetBytes(line.Substring(0,line.LastIndexOf('|'))),"SHA256",Convert.FromBase64String(fields[4])))throw new InvalidDataException();
  }
  digest=fields[3];return build;
 }
 static void Fetch(string resource,string token,Stream output,int limit){
  var req=(HttpWebRequest)WebRequest.Create(Origin+resource);
  req.AllowAutoRedirect=false;req.Timeout=60000;req.ReadWriteTimeout=30000;
  if(token!=null)req.Headers["Authorization"]="Bearer "+token;
  using(var res=(HttpWebResponse)req.GetResponse()){
   if(res.StatusCode!=HttpStatusCode.OK||res.ContentLength>limit)throw new IOException();
   using(var src=res.GetResponseStream()){
    byte[] buf=new byte[65536];int n;
    while((n=src.Read(buf,0,buf.Length))>0){limit-=n;if(limit<0)throw new IOException();output.Write(buf,0,n);}
   }
  }
 }
 static string Updates(string product){
  return Path.Combine(directory,"Updates",product);
 }
 static string Digest(Stream f){
  f.Position=0;
  using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(f)).Replace("-","").ToLowerInvariant();
 }
 static string Digest(string path){using(var f=File.OpenRead(path))return Digest(f);}
 // Download privately. Never replace a mapped executable during a background check.
 internal static string Stage(string product,string line,Action<Stream> download){
  string digest;
  if(Verify(line,product,out digest)<=ReleaseKey.Build)return null;
  var dir=Updates(product);Directory.CreateDirectory(dir);
  string file=Path.Combine(dir,digest+".bin");
  if(File.Exists(file)&&Digest(file)==digest)return file;
  var temp=file+"."+Guid.NewGuid().ToString("N")+".part";
  try{
   using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
    download(f);f.Flush(true);
    if(Digest(f)!=digest)throw new InvalidDataException();
   }
   if(File.Exists(file))File.Delete(file);
   File.Move(temp,file);
   return file;
  }finally{if(File.Exists(temp))File.Delete(temp);}
 }
 // A private copy of this build waits for the real process handle. The destination
 // is derived from that process, never supplied as a command-line file path.
 internal static void HandOff(string product,string line,bool restart,bool resumeTray=false){
  string digest;
  if(Verify(line,product,out digest)<=ReleaseKey.Build)throw new InvalidDataException();
  var folder=Updates(product);
  var self=Application.ExecutablePath;
  var runner=Path.Combine(folder,"Apply.exe");
  var nonce=Guid.NewGuid().ToString("N");
  using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,@"Local\AtlasUpdate"+nonce)){
   File.Copy(self,runner,true);
   using(var locked=File.OpenRead(runner)){
    if(Digest(locked)!=Digest(self))throw new InvalidDataException();
    var info=new System.Diagnostics.ProcessStartInfo(runner,"--atlas-apply "+System.Diagnostics.Process.GetCurrentProcess().Id+" "+nonce+" "+(restart?(resumeTray?"tray":"restart"):"exit")+" "+line){
     UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder
    };
    using(var child=System.Diagnostics.Process.Start(info)){
     if(!signal.WaitOne(12000))throw new IOException("Updater did not start");
    }
   }
  }
 }
 // Only recover the verified pre-update copy. Never run either file during rollback.
 internal static void Rollback(string backup,string target,string original,string candidate){
  if(original==candidate||!File.Exists(backup)||Digest(backup)!=original)
   throw new InvalidDataException("Previous version could not be verified.");
  if(!File.Exists(target))File.Move(backup,target);
  else{
   if(Digest(target)!=candidate)throw new IOException("Destination changed during the update.");
   File.Replace(backup,target,null);
  }
  if(Digest(target)!=original)throw new InvalidDataException("Rollback verification failed.");
 }
 internal static int Apply(string product,string[] args){
  if(args.Length!=5||!Regex.IsMatch(args[2],"^[0-9a-f]{32}$"))return 2;
  string file=null,backup=null,target=null;
  bool started=false,restart=args[3]=="restart"||args[3]=="tray";
  try{
   string digest;
   if(Verify(args[4],product,out digest)<=ReleaseKey.Build)return 3;
   var dir=Updates(product);
   var payload=Path.Combine(dir,digest+".bin");
   if(!String.Equals(Application.ExecutablePath,Path.Combine(dir,"Apply.exe"),StringComparison.OrdinalIgnoreCase))return 4;
   string old;
   using(var parent=System.Diagnostics.Process.GetProcessById(int.Parse(args[1]))){
    target=parent.MainModule.FileName;
    old=Digest(target);
    if(old!=Digest(Application.ExecutablePath)||!File.Exists(payload))return 5;
    using(var signal=System.Threading.EventWaitHandle.OpenExisting(@"Local\AtlasUpdate"+args[2]))signal.Set();
    started=true;
    if(!parent.WaitForExit(60000))return 6;
   }
   // Use private storage for the replacement and rollback copy on the same volume.
   bool local=String.Equals(Path.GetPathRoot(target),Path.GetPathRoot(payload),StringComparison.OrdinalIgnoreCase);
   file=local?payload:Path.Combine(Path.GetDirectoryName(target),".atlas-"+args[2]+".new");
   backup=Path.Combine(dir,args[2]+".bak");
   if(!local)File.Copy(payload,file,false);
   if(Digest(file)!=digest)throw new InvalidDataException();
   for(int attempt=0;;attempt++){
    try{
     if(Digest(target)!=old)return 7;
     File.Replace(file,target,backup);
     break;
    }catch(IOException){if(attempt>=16||File.Exists(backup))throw;System.Threading.Thread.Sleep(250);}
   }
   try{
    if(Digest(target)!=digest)throw new InvalidDataException();
    if(restart){
     var launch=new System.Diagnostics.ProcessStartInfo(target,args[3]=="tray"?"--tray":"--updated"){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(target)};
#if UPDATE_TEST
     launch.WorkingDirectory=Directory.GetParent(launch.WorkingDirectory).FullName;
     launch.Arguments=product=="relay"?"--self-test qa/relay-lines.txt":"--ui-test";
     launch.WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden;
#endif
     using(var child=System.Diagnostics.Process.Start(launch)){
#if UPDATE_TEST
      if(!child.WaitForExit(35000)||child.ExitCode!=0)throw new IOException();
      File.WriteAllText(target+".tested","OK");
#endif
     }
    }
   }catch{
    Rollback(backup,target,old,digest);
    throw;
   }
   Clean(backup);Clean(payload);
   return 0;
  }catch{
   if(started&&restart&&Environment.UserInteractive)
#if UPDATE_TEST
    File.WriteAllText(target+".failed","Test relaunch failed");
#else
    MessageBox.Show("Atlas could not finish updating. Reopen the original app and check for updates again.","Atlas update");
#endif
   return 8;
  }finally{Clean(file);}
 }
 static void Clean(string file){
  if(file==null)return;
  try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}
 }
 string pending;
 bool handedOff;
 internal bool Restarting {get{return handedOff;}}
 internal Func<bool> ResumeTray {get;set;}
 const string Notes = "Running returns in History combines saved hunts and the current hunt. Choose a date range and show it in your HUD or interactive panel.";
 readonly string product;
 readonly Form host;
 readonly NotifyIcon tray;
 readonly Action<string> display;
 readonly Func<Task<bool>> safe;
 Form panel;
 Label info,title,notes;
 Button apply,check;
 long ready,seen;
 bool busy,needsLogin,notified;
 DateTime priorityRetry;
 readonly Timer timer=new Timer();
 string status="Checking for updates...";
 internal static string Version { get{return "Build "+ReleaseKey.Build;} }
 internal AtlasUpdates(string name,Form owner,NotifyIcon icon,Action<string> render,Func<Task<bool>> canRestart){
  product=name;host=owner;tray=icon;display=render;safe=canRestart;
  ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
  timer.Tick+=async(s,e)=>{timer.Stop();await Run(false);};
  host.FormClosed+=(s,e)=>{if(ready>0&&!handedOff){try{HandOff(product,pending,false);}catch{ /* A new check retries the cached download. */ }}timer.Dispose();if(panel!=null)panel.Close();};
  host.Shown+=(s,e)=>Start();
 }
 internal static bool Due(long build,long known,long staged,bool checking,DateTime after){
  return build>ReleaseKey.Build&&build>known&&staged==0&&!checking&&DateTime.UtcNow>=after;
 }
 internal async void Priority(long build){
  if(Due(build,seen,ready,busy,priorityRetry))await Run(false);
 }
 internal async void CheckNow(){Open();await Run(true);}
 void Output(){
  display(status);
  if(panel==null)return;
  title.Text=ready>0?"UPDATE AVAILABLE  —  RESTART REQUIRED":"ATLAS UPDATES    /    "+Version;
  notes.Text=ready>0?(product=="tracker"?"Hunting? Choose Pause hunt and wait for the save confirmation, or Finish & review and save your hunt. Then choose Restart now.":"Restart now reopens Relay. If automatic sharing is enabled and connected, Relay returns to the tray."):(product=="relay"?"X sends Relay to the tray. Right-click its icon to quit. Updates install after Relay exits.":Notes);
  info.Text=status;
  apply.Visible=ready>0||needsLogin;
  apply.Text=needsLogin?"Downloads":"Restart now";
  check.Enabled=!busy&&ready==0;
 }
 void Open(){
  if(panel!=null){panel.WindowState=FormWindowState.Normal;panel.Activate();Output();return;}
  panel=new Form{Text="Atlas "+(product=="relay"?"Relay":"Tracker")+"  /  Updates",Icon=host.Icon,StartPosition=FormStartPosition.CenterScreen,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,AutoScaleMode=AutoScaleMode.Dpi,ClientSize=new System.Drawing.Size(490,295),Font=new System.Drawing.Font("Segoe UI",10),BackColor=System.Drawing.Color.FromArgb(11,26,40),ForeColor=System.Drawing.Color.White};
  panel.FormClosed+=(s,e)=>panel=null;
  title=new Label{Text="WHAT'S NEW    /    "+Version,ForeColor=System.Drawing.Color.FromArgb(255,201,109)};
  title.SetBounds(22,18,446,26);
  notes=new Label();notes.SetBounds(22,50,446,80);
  info=new Label{ForeColor=System.Drawing.Color.FromArgb(134,228,215)};info.SetBounds(22,135,446,90);
  check=Button("Check for updates",22,175);check.Click+=async(s,e)=>await Run(true);
  apply=Button("Update now",207,137);apply.Click+=async(s,e)=>{
   if(needsLogin){System.Diagnostics.Process.Start("https://entropiaatlas.com/#tracker");return;}
   apply.Enabled=false;
   try{
    if(await safe()&&!host.IsDisposed){
     HandOff(product,pending,true,ResumeTray!=null&&ResumeTray());handedOff=true;
     host.Close();return;
    }
    status="Restart deferred. "+(product=="tracker"?"Your hunt is still open. Pause and save or finish your hunt first. Nothing has been restarted.":"Let Relay finish sending, then try again. If startup is off, stop sharing first.");
   }catch{status="Could not start the installer. Your current version is unchanged. Please try again.";}
   if(panel!=null){apply.Enabled=true;Output();}
  };
  var later=Button("Later",354,114);later.Click+=(s,e)=>panel.Close();
  panel.Controls.AddRange(new Control[]{title,notes,info,check,apply,later});
  Output();panel.Show();
 }
 Button Button(string caption,int x,int width){
  var b=new Button{Text=caption,FlatStyle=FlatStyle.Flat,BackColor=System.Drawing.Color.FromArgb(28,66,88)};
  b.SetBounds(x,232,width,40);return b;
 }
#if UPDATE_TEST
 internal static bool TestPrompt(string app){
  using(var owner=new Form())using(var icon=new NotifyIcon()){
   var update=new AtlasUpdates(app,owner,icon,x=>{},()=>Task.FromResult(false));
   update.ready=2;update.status="Update downloaded.";update.Open();Application.DoEvents();
   update.apply.PerformClick();Application.DoEvents();
   bool ok=update.title.Text.Contains("RESTART REQUIRED")&&update.info.Text.Contains("deferred")&&!owner.IsDisposed&&!update.Restarting&&(app!="tracker"||update.notes.Text.Contains("Pause hunt"));
   update.panel.Close();update.timer.Dispose();return ok;
  }
 }
#endif
 void Notify(string message){
  if(!host.ShowInTaskbar||tray.Visible){tray.Visible=true;tray.ShowBalloonTip(7000,"Atlas "+product+" / Updates",message,ToolTipIcon.Info);}
  else Open();
 }
 async void Start(){
  try{
   Directory.CreateDirectory(directory);
   var marker=Path.Combine(directory,product+".seen");
   if(!File.Exists(marker)||File.ReadAllText(marker)!=Version){
    File.WriteAllText(marker,Version);
    Notify(Version+" • Updates now install after the app closes.");
   }
  }catch(IOException){}catch(UnauthorizedAccessException){}
  await Run(false);
 }
 long Download(){
  string line,digest;
  using(var buf=new MemoryStream()){Fetch(product,null,buf,2048);line=Encoding.ASCII.GetString(buf.ToArray());}
  var build=Verify(line,product,out digest);
  if(build<=ReleaseKey.Build)return 0;
  var token=Key();
  if(token==null)return -build;
  Stage(product,line,f=>Fetch(product+"/file",token,f,80000000));pending=line;
  return build;
 }
 async Task Run(bool manual){
  if(busy||ready!=0||host.IsDisposed)return;
  timer.Stop();busy=true;needsLogin=false;status="Checking for updates...";Output();
  bool failed=true;
  try{
   var result=await Task.Run(()=>Download());
   if(host.IsDisposed)return;
   seen=Math.Abs(result);
   needsLogin=result<0;
   ready=Math.Max(0,result);
   failed=false;
   status=needsLogin?"Build "+seen+" available. Connect Atlas Relay or sign in on the website to download.":ready>0?"Build "+ready+" is downloaded. Later keeps this session running and installs the update when you quit.":"Up to date";
  }catch(WebException ex){
   using(var response=ex.Response as HttpWebResponse){
    needsLogin=response!=null&&response.StatusCode==HttpStatusCode.Unauthorized;
    status=needsLogin?"Reconnect Atlas Relay or sign in to download.":"Could not reach Atlas. Retrying in an hour.";
   }
  }catch(Exception){status="Could not verify or install the update. Retrying in an hour.";}
  finally{busy=false;}
  if(host.IsDisposed)return;
  priorityRetry=DateTime.UtcNow.AddHours(failed?1:0);if(ready==0){timer.Interval=(failed?1:24)*3600000;timer.Start();}
  Output();
  if(!manual&&!notified&&(ready>0||needsLogin)){notified=true;if(ready>0)Open();else Notify(status);}
 }
}
