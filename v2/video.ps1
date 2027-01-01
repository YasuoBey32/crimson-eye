Add-Type -AssemblyName System.Windows.Forms,System.Drawing
$desk=[Environment]::GetFolderPath('Desktop')
foreach($n in 'Odevler','Oyunlar','Fotograflar','Notlar.txt','Proje.docx','Muzik'){ if($n -like '*.*'){Set-Content -Path (Join-Path $desk $n) -Value 'x'} else {New-Item -ItemType Directory -Force -Path (Join-Path $desk $n) | Out-Null} }
# hide console windows
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class W { [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int c); [DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow(); }
"@
[W]::ShowWindow([W]::GetConsoleWindow(),6) | Out-Null
Get-Process | Where-Object { $_.MainWindowTitle -and $_.ProcessName -match 'conhost|WindowsTerminal|cmd|pwsh|powershell' } | ForEach-Object { [W]::ShowWindow($_.MainWindowHandle,6) | Out-Null }
Start-Sleep -Seconds 2
$env:CRIMSON_TEST="1"
$p = Start-Process -FilePath ".\CrimsonEye.exe" -PassThru
Start-Sleep -Seconds 2
$rec = Start-Process -FilePath "ffmpeg" -ArgumentList "-y -f gdigrab -framerate 30 -draw_mouse 1 -t 42 -i desktop -vf scale=trunc(iw/2)*2:trunc(ih/2)*2 -c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p raw.mp4" -PassThru -WindowStyle Hidden
$b = [System.Windows.Forms.SystemInformation]::VirtualScreen
$t0 = Get-Date
while(((Get-Date)-$t0).TotalSeconds -lt 40){
  $s=((Get-Date)-$t0).TotalSeconds
  $x=[int]($b.Width*(0.5+0.42*[Math]::Sin($s*0.55)))
  $y=[int]($b.Height*(0.5+0.38*[Math]::Sin($s*0.83+1)))
  [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point($x,$y)
  Start-Sleep -Milliseconds 30
}
$rec.WaitForExit(20000) | Out-Null
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
Get-Item raw.mp4 | Format-List Name,Length
# thin-leg
