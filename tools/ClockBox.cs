using System;
using System.Drawing;
using System.Windows.Forms;
using System.Text.RegularExpressions;
sealed class ClockBox:Form{
 internal readonly TextBox input;
 internal readonly Button ok;
 internal static Point? anchor;
 internal ClockBox(string name,int max,string initial){
  AutoScaleMode=AutoScaleMode.None;AccessibleName="Set remaining time for "+name;StartPosition=FormStartPosition.Manual;FormBorderStyle=FormBorderStyle.None;
  BackColor=Color.FromArgb(21,27,34);ForeColor=Color.WhiteSmoke;ShowInTaskbar=false;TopMost=true;
  input=new TextBox{Text=initial,MaxLength=9,AccessibleName="Remaining time MM:SS or HH:MM:SS",BackColor=BackColor,ForeColor=ForeColor,BorderStyle=BorderStyle.None,TextAlign=HorizontalAlignment.Center};
  ok=AtlasFloat.Chip("✓",26);ok.Dock=DockStyle.None;ok.AccessibleName="Confirm time";ok.DialogResult=DialogResult.OK;AcceptButton=ok;
  var tip=new ToolTip();tip.SetToolTip(input,"MM:SS or HH:MM:SS · up to "+TimeSpan.FromSeconds(max));Disposed+=(s,e)=>tip.Dispose();
  EventHandler check=(s,e)=>{
   var m=Regex.Match(input.Text.Trim(),@"^(?:(\d{1,2}):([0-5]\d)|(\d{1,3})):([0-5]\d)$");
   int span=m.Success?int.Parse("0"+m.Groups[1].Value)*3600+int.Parse("0"+m.Groups[2].Value+m.Groups[3].Value)*60+int.Parse(m.Groups[4].Value):0;
   ok.Enabled=span>0&&span<=max;
   input.ForeColor=ok.Enabled||input.Text==""?Color.WhiteSmoke:Color.Salmon;
  };
  input.TextChanged+=check;check(null,null);Controls.AddRange(new Control[]{input,ok});
  Position(anchor??Cursor.Position);anchor=null;
  Shown+=(s,e)=>{input.Focus();input.SelectAll();};
  Deactivate+=(s,e)=>{if(Visible&&DialogResult==DialogResult.None)DialogResult=DialogResult.Cancel;};
 }
 internal void Position(Point pt){
  int dpi=DeviceDpi;
  ClientSize=new Size(125*dpi/96,34*dpi/96);
  input.Font=new Font("Consolas",15*dpi/96f,FontStyle.Bold,GraphicsUnit.Pixel);
  input.SetBounds(6*dpi/96,(Height-input.PreferredHeight)/2,82*dpi/96,input.PreferredHeight);
  ok.SetBounds(91*dpi/96,4*dpi/96,29*dpi/96,26*dpi/96);
  var w=Screen.FromPoint(pt).WorkingArea;
  Location=new Point(Math.Max(w.Left,Math.Min(w.Right-Width,pt.X-Width/2)),Math.Max(w.Top,pt.Y+Height+4>w.Bottom?pt.Y-Height-4:pt.Y+4));
 }
 protected override void OnPaint(PaintEventArgs e){using(var p=new Pen(Color.FromArgb(89,101,110)))e.Graphics.DrawRectangle(p,0,0,Width-1,Height-1);}
 protected override bool ProcessCmdKey(ref Message m,Keys k){if(k==Keys.Escape){DialogResult=DialogResult.Cancel;return true;}return base.ProcessCmdKey(ref m,k);}
}
