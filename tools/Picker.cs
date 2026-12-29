using System;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Drawing;
using System.Linq;
using System.Web.Script.Serialization;
sealed class Picker : IMessageFilter, IDisposable {
 public class Slot {public int id,revision;public string name,weapon,armor,plate,amp,pet,passive,rings,key;public double? pec,rate,damage,enhancers;}
 public class State{public Slot active;public Slot[] slots;public bool paused,ended;public int pending;}
 public static Picker current;
 internal State state;
 internal readonly List<Button> triggers=new List<Button>();
 readonly Action<string> send;
 readonly Form main;
 public Picker(Form main, Action<string> send){this.main=main;this.send=send;current=this;}
 public Button Attach(Control bar,bool compact){
  var b=AtlasFloat.Chip("Slots",compact?36:170);b.Dock=DockStyle.Left;b.Tag=compact;b.Click+=(s,e)=>Open(b);
  triggers.Add(b);b.Disposed+=(s,e)=>triggers.Remove(b);bar.Controls.Add(b);b.BringToFront();Refresh();return b;
 }
 public void Update(string json){state=new JavaScriptSerializer().Deserialize<State>(json);Refresh();}
 internal void InvokeSlot(int id){if(state!=null&&!state.ended&&!state.paused)send("activate:"+id);}
 internal void Refresh(){if(state==null){foreach(var x in triggers)x.Enabled=false;return;}foreach(var b in triggers){b.Enabled=true;var a=state.active;string t=(bool)b.Tag?a.id+" ▾":a.id+" · "+a.name+" ▾"+(state.pending>0?"  !"+state.pending:"");if(b.Text!=t)b.Text=t;b.AccessibleName="Loadout "+a.name;}}
 internal ContextMenuStrip menu;
 internal void Open(Button b){
  if(state==null)return;
  if(menu!=null)menu.Dispose();
  bool keep=false;menu=new ContextMenuStrip{BackColor=Color.FromArgb(22,28,34),ForeColor=Color.WhiteSmoke,ShowImageMargin=false,MaximumSize=new Size(410,320)};
  menu.ItemClicked+=(s,e)=>{keep=e.ClickedItem.Tag!=null;};menu.Closing+=(s,e)=>{if(keep&&e.CloseReason==ToolStripDropDownCloseReason.ItemClicked)e.Cancel=true;keep=false;};foreach(var x in state.slots){
   int id=x.id;var item=new ToolStripMenuItem((state.active.id==id?"✓ ":"   ")+id+" · "+x.name+(state.active.id==id&&state.active.revision!=x.revision?" (edited)":"")+"    "+x.key);
   item.Click+=(s,e)=>{if(!state.paused&&!state.ended)send("activate:"+id);};menu.Items.Add(item);
   string text=x.weapon+"   "+x.pec+" PEC\n"+x.damage+" base damage · "+x.rate+"/min · "+x.enhancers+" enhancers\nAmp   "+(x.amp??"—")+"\nArmor   "+(x.armor??"—")+"    Plate   "+(x.plate??"—")+"\nRings   "+(x.rings??"—")+"\nPet   "+(x.pet??"—")+"   Passive   "+(x.passive??"—");
   var info=new ToolStripMenuItem("     ▸ Preview");info.Tag=true;info.Click+=(s,e)=>{info.Text=info.Text.Contains("▸")?"     ▾ "+text:"     ▸ Preview";menu.PerformLayout();};
   menu.Items.Add(info);
  }
  menu.Items.Add("Edit slots / review events",null,(s,e)=>{main.WindowState=FormWindowState.Normal;send("edit");});
  menu.Show(b,0,b.Height);
 }
 internal bool Command(string chord,bool repeat,bool input){
  if(input||repeat||state==null||state.paused||state.ended)return false;
  var matches=state.slots.Where(x=>x.key==chord&&!String.IsNullOrEmpty(chord)).ToArray();
  if(matches.Length!=1)return false;
  send("activate:"+matches[0].id);return true;
 }
 public bool PreFilterMessage(ref Message m){
  if(m.Msg!=0x100&&m.Msg!=0x104)return false;
  var c=Control.FromHandle(m.HWnd);if(c==null||c is TextBoxBase||c is ComboBox||!c.ContainsFocus)return false;
  int k=m.WParam.ToInt32()-48;
  if(k<1||k>9||Control.ModifierKeys!=(Keys.Control|Keys.Alt))return false;
  return Command("Ctrl+Alt+"+k,(m.LParam.ToInt64()&0x40000000)!=0,false);
 }
 public void Dispose(){if(menu!=null)menu.Dispose();current=null;}
}


