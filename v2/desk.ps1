Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -ReferencedAssemblies System.Drawing,System.Drawing.Primitives,System.Drawing.Common -TypeDefinition @"
using System; using System.Drawing; using System.Runtime.InteropServices;
public static class Shot {
  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
  [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
  [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d,int x,int y,int w,int h,IntPtr s,int sx,int sy,int op);
  public static void Save(int x,int y,int w,int h,string path){
    using(var bmp=new Bitmap(w,h)){ using(var g=Graphics.FromImage(bmp)){ IntPtr hd=g.GetHdc(); IntPtr sd=GetDC(IntPtr.Zero);
      BitBlt(hd,0,0,w,h,sd,x,y,0x00CC0020|0x40000000); ReleaseDC(IntPtr.Zero,sd); g.ReleaseHdc(hd);} bmp.Save(path);} }
}
"@
$env:CRIMSON_TEST="1"
$p = Start-Process -FilePath ".\CrimsonEye.exe" -PassThru
Start-Sleep -Seconds 6
$b = [System.Windows.Forms.SystemInformation]::VirtualScreen
foreach ($i in 1..4) {
  [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point(([int]($b.Width*(0.15+0.2*$i))), ([int]($b.Height*0.3)))
  Start-Sleep -Milliseconds 1700
  [Shot]::Save($b.X,$b.Y,$b.Width,$b.Height,"$PWD\desk$i.png")
}
Get-Process CrimsonEye -ErrorAction SilentlyContinue | Select-Object Id,Responding,MainWindowTitle | Format-Table
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
