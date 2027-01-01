using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Reflection;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
[assembly: AssemblyTitle("Crimson Eye")]
[assembly: AssemblyProduct("Crimson Eye")]
[assembly: AssemblyDescription("İşaret parmağı takibi ve hareketli ASCII göz")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]
namespace CrimsonEye {
  sealed class EyeForm : Form {
    const string Host = "crimsoneye.example";
    const string StartPage = "https://" + Host + "/CrimsonEye.html";
    readonly WebView2 view = new WebView2();
    readonly Timer cursorTimer = new Timer();
    Point lastCursor = new Point(int.MinValue, int.MinValue);
    Size lastSize;
    bool full;
    FormWindowState oldState;
    Rectangle oldBounds;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr handle, int attr, ref int value, int size);
    public EyeForm(){
      Text = "Crimson Eye";
      BackColor = Color.FromArgb(6,5,6);
      StartPosition = FormStartPosition.CenterScreen;
      MinimumSize = new Size(710,460);
      var screen = Screen.PrimaryScreen.WorkingArea;
      ClientSize = new Size(Math.Min(1350,(int)(screen.Width*.83)),Math.Min(845,(int)(screen.Height*.84)));
      Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
      view.DefaultBackgroundColor = BackColor;
      view.Dock = DockStyle.Fill;
      Controls.Add(view);
      SizeChanged += delegate {
        if(WindowState==FormWindowState.Minimized && view.CoreWebView2!=null)
           view.CoreWebView2.PostWebMessageAsString("minimize");
      };
      Shown += Launch;
    }
    async void Launch(object sender, EventArgs args) {
      try {
        int dark=1;
        DwmSetWindowAttribute(Handle,20,ref dark,4);
        string assetDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Goz");
        if(!File.Exists(Path.Combine(assetDir,"CrimsonEye.html"))){
          MessageBox.Show(this,"Goz klasörü bulunamadı. ZIP dosyasının tamamını bir klasöre çıkarıp yeniden dene.","Crimson Eye",MessageBoxButtons.OK,MessageBoxIcon.Warning);
          Close();return;
        }
        string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CrimsonEye","WebView");
        var env = await CoreWebView2Environment.CreateAsync(null,data);
        if(IsDisposed)return;
        await view.EnsureCoreWebView2Async(env);
        if(IsDisposed)return;
        var core = view.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled=false;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsStatusBarEnabled=false;
        core.Settings.IsZoomControlEnabled=false;
        core.Settings.AreBrowserAcceleratorKeysEnabled=false;
        core.SetVirtualHostNameToFolderMapping(Host,assetDir,CoreWebView2HostResourceAccessKind.Deny);
        core.NavigationStarting += (s,e)=>{ if(!String.Equals(e.Uri,StartPage,StringComparison.OrdinalIgnoreCase)) e.Cancel=true; };
        core.NewWindowRequested += (s,e)=>{e.Handled=true;};
        core.ContainsFullScreenElementChanged += (s,e)=>SetFull(core.ContainsFullScreenElement);
        core.PermissionRequested += Ask;
        core.Navigate(StartPage);
        // Global cursor feed: the eye follows the mouse even outside this window.
        cursorTimer.Interval = 15;
        cursorTimer.Tick += delegate { SendCursor(); };
        cursorTimer.Start();
        view.Focus();
      }catch(Exception ex) {
        if(IsDisposed)return;
        MessageBox.Show(this,"Pencere başlatılamadı. Microsoft Edge WebView2 Runtime bileşenini güncelle veya Goz klasöründeki CrimsonEye.html dosyasını Edge ile aç.\n\n"+ex.Message, "Crimson Eye",MessageBoxButtons.OK,MessageBoxIcon.Information);
        Close();
      }
    }
    void SendCursor(){
      try {
        if(view.CoreWebView2==null || WindowState==FormWindowState.Minimized) return;
        Point p = view.PointToClient(Cursor.Position);
        Size sz = view.ClientSize;
        if(p==lastCursor && sz==lastSize) return;
        lastCursor=p; lastSize=sz;
        if(sz.Width<2 || sz.Height<2) return;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        string json = "{\"cursor\":1,\"x\":" + ((double)p.X/sz.Width).ToString("0.#####",ci) +
                      ",\"y\":" + ((double)p.Y/sz.Height).ToString("0.#####",ci) + "}";
        view.CoreWebView2.PostWebMessageAsJson(json);
      } catch(Exception) {}
    }
    void Ask(object sender,CoreWebView2PermissionRequestedEventArgs e){
      Uri source;
      if(e.PermissionKind!=CoreWebView2PermissionKind.Camera ||
         !Uri.TryCreate(e.Uri,UriKind.Absolute,out source) || source.Scheme!="https" || source.Host!=Host || !source.IsDefaultPort) {
        e.State=CoreWebView2PermissionState.Deny;
        return;
      }
      e.SavesInProfile=false;
      var pending=e.GetDeferral();
      BeginInvoke(new Action(delegate {
        try {
          var consent=MessageBox.Show(this,"İşaret parmağını takip etmek için kameraya izin veriyor musun?\n\nGörüntü bu bilgisayarda işlenir, kaydedilmez ve gönderilmez. Mikrofon kullanılmaz. K tuşuyla kamerayı kapatabilirsin.","Crimson Eye · Kamera izni",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2);
          e.State=consent==DialogResult.Yes ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
        }finally{pending.Complete();}
      }));
    }
    void SetFull(bool show){
      if(show==full)return;
      full=show;
      SuspendLayout();
      if(show){
        oldState=WindowState;
        oldBounds=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
        var screen=Screen.FromControl(this).Bounds;
        WindowState=FormWindowState.Normal;
        FormBorderStyle=FormBorderStyle.None;
        Bounds=screen;
      }else{
        FormBorderStyle=FormBorderStyle.Sizable;
        Bounds=oldBounds;
        WindowState=oldState;
      }
      ResumeLayout();
    }
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [STAThread] static void Main(){
      try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch(EntryPointNotFoundException) {}

      Application.EnableVisualStyles();
      Application.SetCompatibleTextRenderingDefault(false);
      Application.Run(new EyeForm());
    }
  }
}
