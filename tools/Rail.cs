using System;
using System.Drawing;
using System.Windows.Forms;
class Rail:Control{
 readonly bool knob;
 int value,grab=-1,rest;
 public int Minimum=0,Maximum=0,SmallChange=1,LargeChange=1;
 public event EventHandler ValueChanged;
 public int limit{get{return Math.Max(Minimum,Maximum-(knob?0:LargeChange-1));}}

 int D(int n){return Math.Max(1,(int)Math.Round(n*DeviceDpi/96.0));}
 int pad{get{return D(4);}}
 int span{get{return Math.Max(1,Width-pad*2);}}
 int thumb{get{return Math.Min(span,knob?D(8):Math.Max(D(24),span*LargeChange/Math.Max(1,Maximum+1)));}}
 int travel{get{return Math.Max(1,span-thumb);}}
 int start{get{return pad+(int)Math.Round((Value-Minimum)*(double)travel/Math.Max(1,limit-Minimum));}}
 public int Value{get{return value;}set{
  int n=Math.Min(limit,Math.Max(Minimum,value));if(n==this.value)return;
  this.value=n;Invalidate();if(ValueChanged!=null)ValueChanged(this,EventArgs.Empty);
  if(IsHandleCreated)AccessibilityNotifyClients(AccessibleEvents.ValueChange,-1);
 }}
 public Rail(bool alpha){
  knob=alpha;DoubleBuffered=true;ResizeRedraw=true;TabStop=true;Height=alpha?24:12;BackColor=Color.FromArgb(15,19,24);
  AccessibleRole=alpha?AccessibleRole.Slider:AccessibleRole.ScrollBar;
  AccessibleName=alpha?"Background fill":"Scroll banner modules";
  if(alpha){Minimum=0;Maximum=100;LargeChange=10;value=88;}
 }
 protected override AccessibleObject CreateAccessibilityInstance(){return new Access(this);}
 class Access:ControlAccessibleObject{
  Rail r;public Access(Rail rail):base(rail){r=rail;}
  public override string Value{get{return r.Value+(r.knob?"%":"");}set{int n;if(int.TryParse(value.TrimEnd('%'),out n))r.Value=n;}}
  public override string Description{get{return r.Minimum+" to "+r.limit+" · arrows, Page Up/Down, Home/End";}}
 }
 protected override void OnPaint(PaintEventArgs e){
  int y=Height/2,t=D(1);var g=e.Graphics;g.Clear(BackColor);
  using(var b=new SolidBrush(Color.FromArgb(Focused?170:85,255,255,255)))g.FillRectangle(b,pad,y,span,t);
  if(knob){g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;g.FillEllipse(Brushes.White,start,y-thumb/2,thumb,thumb);}
  else g.FillRectangle(Brushes.White,start,y-t,thumb,t*3);
  if(Focused)ControlPaint.DrawFocusRectangle(g,new Rectangle(1,1,Width-2,Height-2),Color.White,BackColor);
 }
 protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
 protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
 protected override bool IsInputKey(Keys k){return k>=Keys.PageUp&&k<=Keys.Down||base.IsInputKey(k);}
 protected override void OnKeyDown(KeyEventArgs e){
  switch(e.KeyCode){
   case Keys.Home:Value=Minimum;break;case Keys.End:Value=limit;break;
   case Keys.PageDown:Value+=LargeChange;break;case Keys.PageUp:Value-=LargeChange;break;
   case Keys.Up:Value+=knob?SmallChange:-SmallChange;break;case Keys.Down:Value+=knob?-SmallChange:SmallChange;break;
   case Keys.Left:Value-=SmallChange;break;case Keys.Right:Value+=SmallChange;break;
   default:base.OnKeyDown(e);return;
  }e.Handled=e.SuppressKeyPress=true;
 }
 protected override void OnMouseWheel(MouseEventArgs e){rest+=e.Delta;Value+=(knob?1:-1)*SmallChange*(rest/120);rest%=120;var h=e as HandledMouseEventArgs;if(h!=null)h.Handled=true;}
 protected override void OnMouseDown(MouseEventArgs e){
  if(e.Button!=MouseButtons.Left)return;
  Focus();
  if(e.X>=start&&e.X<=start+thumb)grab=e.X-start;
  else if(knob)grab=thumb/2;
  else{Value+=e.X<start?-LargeChange:LargeChange;return;}
  Capture=true;OnMouseMove(e);
 }
 protected override void OnMouseMove(MouseEventArgs e){if(grab>=0&&Capture)Value=Minimum+(int)Math.Round((limit-Minimum)*(double)(e.X-pad-grab)/travel);}
 protected override void OnMouseUp(MouseEventArgs e){grab=-1;Capture=false;}
 protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)grab=-1;base.OnMouseCaptureChanged(e);}
}
