param([Parameter(Mandatory)][string]$Runtime,[switch]$Test,[string]$Catalog)
$ErrorActionPreference='Stop'
$runtime=(Resolve-Path $Runtime).Path
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force local-data | Out-Null
$stage=$PWD.Path
$sdk=Join-Path $runtime 'sdk\lib\net462'
$zip=Join-Path $PWD 'local-data\desktop-payload.zip'
$out=Join-Path $PWD 'local-data\Entropia Atlas Tracker.exe'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$payload=@{
 'node.exe'="$runtime\node.exe"
 'Node-LICENSE.txt'="$runtime\Node-LICENSE.txt"
 'WebView2-LICENSE.txt'="$runtime\sdk\LICENSE.txt"
 'WebView2-NOTICE.txt'="$runtime\sdk\NOTICE.txt"
 'WebView2Loader.dll'="$runtime\sdk\runtimes\win-x64\native\WebView2Loader.dll"
 'Microsoft.Web.WebView2.WinForms.dll'="$sdk\Microsoft.Web.WebView2.WinForms.dll"
 'Microsoft.Web.WebView2.Core.dll'="$sdk\Microsoft.Web.WebView2.Core.dll"
}
$expected=((Get-Content "$runtime\sums.txt" | Where-Object {$_ -match ' win-x64/node.exe$'}) -split ' ')[0]
if((Get-FileHash "$runtime\node.exe").Hash -ne $expected){throw 'Node verification failed'}
foreach($f in $payload.Values){if(!(Test-Path -LiteralPath $f)){throw "Missing $f"}}
Get-ChildItem "$stage\tools","$stage\lib" -File | Where-Object Extension -ne ".cs" | ForEach-Object {$payload[$_.FullName.Substring($stage.Length+1)]=$_.FullName}

if(!$Catalog){$Catalog=Join-Path $PWD 'sample.json'}
$catalogFile=(Resolve-Path -LiteralPath $Catalog).Path
$gear=Get-Content -Raw -LiteralPath $catalogFile | ConvertFrom-Json
if(!$gear.weapons.Count -or !$gear.pieces -or !$gear.professions){throw 'Expected Atlas equipment schema'}
$payload['tools/gear.json']=$catalogFile
Add-Type -AssemblyName System.Drawing
$pixel=New-Object Drawing.Bitmap(1,1)
try{$pixel.Save((Join-Path $PWD 'local-data/empty.png'),[Drawing.Imaging.ImageFormat]::Png)}finally{$pixel.Dispose()}
$payload['tools/atlas-logo-v4.png']=$payload['tools/atlas-flight.png']=Join-Path $PWD 'local-data/empty.png'
$stream=[IO.File]::Create($zip)
try{
 $archive=New-Object IO.Compression.ZipArchive($stream,[IO.Compression.ZipArchiveMode]::Create)
 foreach($name in $payload.Keys){[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$payload[$name],$name,[IO.Compression.CompressionLevel]::Fastest) | Out-Null}
}finally{if($archive){$archive.Dispose()};$stream.Dispose()}

$version=(Get-FileHash $zip).Hash.Substring(0,12)
$src=(Get-Content -Raw -Encoding UTF8 'tools\AtlasLauncher.cs').Replace('BUILD_ID',$version)
$src | Set-Content -Encoding utf8 'local-data\AtlasLauncher.cs'
Add-Type -AssemblyName System.Drawing
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" "/r:$sdk\Microsoft.Web.WebView2.WinForms.dll" "/r:$sdk\Microsoft.Web.WebView2.Core.dll" /nologo /target:winexe /platform:x64 /optimize+ /r:System.Web.Extensions.dll /r:System.Security.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/resource:$zip,Atlas.zip" "/out:$out" local-data\AtlasLauncher.cs tools\AtlasFloat.cs tools\Keys.cs tools\Picker.cs tools\Rail.cs tools\ClockBox.cs tools\AtlasUpdates.cs tools\TrackerReleaseKey.cs
if($LASTEXITCODE -ne 0){throw 'EXE build failed'}

Get-Item -LiteralPath $out | Select-Object Name,Length

if($Test){
 & "$runtime/node.exe" --test tests/rotation.test.mjs tests/hunt-breakdown.test.mjs
 if($LASTEXITCODE){throw 'Rotation tests failed'}
$env:ATLAS_TRACKER_WINDOW_QA=[guid]::NewGuid().ToString('N')
 $tmp=Join-Path $PWD ('local-data/test-'+$env:ATLAS_TRACKER_WINDOW_QA)
 New-Item -Type Directory -Path "$tmp/tools","$tmp/tests" | Out-Null
 Copy-Item lib $tmp -Recurse
 Copy-Item tests/segments.mjs "$tmp/tests"
 Copy-Item sample.json "$tmp/tools/gear.json"
 Push-Location $tmp
 try {
   & "$runtime/node.exe" tests/segments.mjs
   if($LASTEXITCODE){throw 'Slot accounting tests failed'}
 } finally {Pop-Location}
 & "$runtime/node.exe" tests/smoke.mjs $out $catalogFile
 if($LASTEXITCODE){throw 'Smoke test failed'}
}
