using System;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Collections.Generic;
partial class AtlasLauncher{
 readonly Dictionary<int,int> slotKeys=new Dictionary<int,int>();
 int serialKey=0x2000;
 internal Picker slotPicker;
 internal Label keyStatus;
 internal void ReleaseSlotKeys(){
  foreach(var id in slotKeys.Keys)UnregisterHotKey(Handle,id);
  slotKeys.Clear();
  if(keyStatus!=null)keyStatus.Text="";
 }
 void SyncSlotKeys(){
  ReleaseSlotKeys();var state=slotPicker.state;
  if(uiTest||state==null||state.paused||state.ended||closing)return;
  var errors=new List<string>();
  foreach(var slot in state.slots){
   if(String.IsNullOrEmpty(slot.key))continue;
   if(!System.Text.RegularExpressions.Regex.IsMatch(slot.key,@"^Ctrl\+Alt\+[1-9]$")){errors.Add("Invalid binding");continue;}
   int id=++serialKey;if(id>0xBFFF)id=serialKey=0x2000;
   uint key=(uint)slot.key[slot.key.Length-1];
   if(RegisterHotKey(Handle,id,0x4003,key))slotKeys.Add(id,slot.id);
   else errors.Add(slot.key+" unavailable ("+Marshal.GetLastWin32Error()+")");
  }
  keyStatus.Text=errors.Count>0?String.Join(", ",errors):slotKeys.Count>0?slotKeys.Count+" global shortcut(s) enabled":"";
  keyStatus.ForeColor=errors.Count>0?System.Drawing.Color.Orange:System.Drawing.Color.Silver;
 }
}
