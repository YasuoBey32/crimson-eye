Add-Type -AssemblyName System.Windows.Forms,System.Drawing
$env:CRIMSON_TEST="1"
$p = Start-Process -FilePath ".\CrimsonEye.exe" -PassThru
Start-Sleep -Seconds 6
$b = [System.Windows.Forms.SystemInformation]::VirtualScreen
foreach ($i in 1..4) {
  [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point(([int]($b.Width*(0.2+0.18*$i))), ([int]($b.Height*0.3)))
  Start-Sleep -Milliseconds 1700
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $gr = [System.Drawing.Graphics]::FromImage($bmp)
  $gr.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size, [System.Drawing.CopyPixelOperation]::SourceCopy -bor [System.Drawing.CopyPixelOperation]::CaptureBlt)
  $bmp.Save("$PWD\desk$i.png"); $gr.Dispose(); $bmp.Dispose()
}
Get-Process CrimsonEye -ErrorAction SilentlyContinue | Select-Object Id,Responding,MainWindowTitle | Format-Table
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
