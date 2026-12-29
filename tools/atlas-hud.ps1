$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing,System.Net.Http
[Windows.Forms.Application]::EnableVisualStyles()
$window=New-Object Windows.Forms.Form
$window.Text='Atlas  /  Hunt'
$window.FormBorderStyle='SizableToolWindow'
$window.TopMost=$true
$window.Width=355
$window.MinimumSize=New-Object Drawing.Size(260,90)
$window.BackColor=[Drawing.Color]::FromArgb(10,21,32)
$window.Padding=New-Object Windows.Forms.Padding(14,9,14,9)
$panel=New-Object Windows.Forms.FlowLayoutPanel
$panel.Dock='Fill'
$panel.FlowDirection='TopDown'
$panel.WrapContents=$false
$panel.AutoScroll=$true
$window.Controls.Add($panel)
$labels=foreach($i in 0..8){
 $l=New-Object Windows.Forms.Label
 $l.AutoSize=$true
 $l.UseMnemonic=$false
 $l.Margin=New-Object Windows.Forms.Padding(0,3,0,3)
 $panel.Controls.Add($l)
 $l
}
$handler=New-Object Net.Http.HttpClientHandler
$handler.UseProxy=$false
$handler.AllowAutoRedirect=$false
$client=New-Object Net.Http.HttpClient($handler)
$client.Timeout=[TimeSpan]::FromSeconds(4)
$timer=New-Object Windows.Forms.Timer
$timer.Interval=500
$script:task=$null
$timer.Add_Tick({
 try {
  if($null -eq $script:task){$script:task=$client.GetStringAsync($env:ATLAS_PANEL);return}
  if(!$script:task.IsCompleted){return}
  $state=$script:task.Result | ConvertFrom-Json
  $script:task=$null
  if(!$state.open){$window.Close();return}
  $window.Opacity=[double]$state.opacity/100
  $window.BackColor=[Drawing.ColorTranslator]::FromHtml($state.bg)
  $accent=[Drawing.ColorTranslator]::FromHtml($state.accent)
  $panel.SuspendLayout()
  foreach($i in 0..8){
   $l=$labels[$i]
   $value=[string]$state.lines[$i]
   $l.Visible=!!$value
   $l.Text=$value
   $l.MaximumSize=New-Object Drawing.Size(($panel.Width-20),0)
   $l.ForeColor=if($i -eq 8){[Drawing.Color]::Gold}elseif($i -in 0,1){$accent}else{[Drawing.Color]::WhiteSmoke}
   if($script:size -ne $state.size){
    $points=[float]$state.size
    if($i -eq 1){$points+=5}
    $l.Font=New-Object Drawing.Font('Segoe UI Semibold',$points)
   }
  }
  $script:size=$state.size
  $panel.ResumeLayout()
  $window.Height=[Math]::Min(600,[Math]::Max(92,$panel.PreferredSize.Height+58))
 }catch{$window.Close()}
})
$timer.Start()
try{[Windows.Forms.Application]::Run($window)}finally{$timer.Dispose();$client.Dispose();$window.Dispose()}
