using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal sealed class DesktopProgram:ApplicationContext
{
    readonly string root,folder;
    readonly Control dispatch=new Control();
    readonly RegisteredWaitHandle[] listeners=new RegisteredWaitHandle[3];
    StudioForm studio;SettingsForm settings;
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    internal DesktopProgram(string data,EventWaitHandle[] events,bool openSettings){
        root=data;folder=AppDomain.CurrentDomain.BaseDirectory;
        dispatch.CreateControl();IntPtr handle=dispatch.Handle;
        Action[] actions={OpenSettings,OpenStudio,CloseRequested};
        for(int i=0;i<3;i++){var act=actions[i];listeners[i]=ThreadPool.RegisterWaitForSingleObject(events[i],delegate{
            try{dispatch.BeginInvoke(act);}catch(InvalidOperationException){}
        },null,Timeout.Infinite,false);}
        if(openSettings)OpenSettings();else OpenStudio();
    }
    static void Front(Form f){if(f.WindowState==FormWindowState.Minimized)f.WindowState=FormWindowState.Normal;f.Show();f.Activate();SetForegroundWindow(f.Handle);}
    void InstallIcon(Form f){string exe=Path.Combine(folder,"Blockmate.exe");if(File.Exists(exe)){using(var icon=Icon.ExtractAssociatedIcon(exe))if(icon!=null)f.Icon=(Icon)icon.Clone();}}
    void OpenSettings(){
        if(settings==null||settings.IsDisposed){settings=new SettingsForm(folder,root,OpenStudio);InstallIcon(settings);
            settings.FormClosing+=delegate(object sender,FormClosingEventArgs e){
                if(studio==null||studio.Visible)return;
                if(studio.Dirty)Front(studio);
                studio.Close();
                if(studio!=null&&!studio.IsDisposed){
                    e.Cancel=true;settings.Hide();Front(studio);
                    var dialog=settings;dispatch.BeginInvoke(new Action(delegate{if(!dialog.IsDisposed)dialog.Close();}));
                }
            };
            settings.FormClosed+=delegate{settings=null;TryExit();};}
        if(studio!=null)studio.Hide();
        Front(settings);
    }
    void OpenStudio(){
        if(studio==null||studio.IsDisposed){
            var launcher=Path.Combine(folder,"Blockmate.exe");
            if(File.Exists(launcher)){
                var version=new Version(System.Diagnostics.FileVersionInfo.GetVersionInfo(launcher).FileVersion);
                try{ProfileBackup.Prepare(root,version,false);}
                catch(Exception ex){
                    if(settings==null||settings.IsDisposed)throw;
                    MessageBox.Show(settings,ex.Message,"升级备份",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;
                }
            }
            studio=new StudioForm(root,Path.Combine(folder,"assets","default.png"),OpenSettings);InstallIcon(studio);studio.FormClosed+=delegate{studio=null;TryExit();};}
        Front(studio);
        if(settings!=null)settings.Close();
    }
    void TryExit(){if(studio==null&&settings==null)ExitThread();}
    void CloseRequested(){if(studio!=null&&studio.Dirty){OpenStudio();return;}if(settings!=null)settings.Close();if(studio!=null)studio.Close();}
    protected override void Dispose(bool disposing){if(disposing){foreach(var l in listeners)if(l!=null)l.Unregister(null);dispatch.Dispose();}base.Dispose(disposing);}
    static bool Acquire(Mutex gate,int ms){try{return gate.WaitOne(ms);}catch(AbandonedMutexException){return true;}}
    static string SessionName(string root){using(var sha=SHA256.Create()){return @"Local\BlockmateSkinStudio-"+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(root).TrimEnd('\\','/').ToUpperInvariant())),0,16).Replace("-","");}}
    [STAThread]
    static int Main(string[] args){
        try{
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            string root=ProfileBackup.DataRoot;
            string arg=args.Length==0?"--studio":args[0];if(args.Length>1||(arg!="--studio"&&arg!="--settings"&&arg!="--close"))return 2;
            string key=SessionName(root);
            using(var settings=new EventWaitHandle(false,EventResetMode.AutoReset,key+".Settings"))
            using(var studio=new EventWaitHandle(false,EventResetMode.AutoReset,key+".Studio"))
            using(var close=new EventWaitHandle(false,EventResetMode.AutoReset,key+".Close"))
            using(var gate=new Mutex(false,key+".Owner")){
                if(arg=="--close"){if(!Acquire(gate,0)){close.Set();if(!Acquire(gate,4000))return 2;}gate.ReleaseMutex();return 0;}
                if(!Acquire(gate,0)){AllowSetForegroundWindow(-1);(arg=="--settings"?settings:studio).Set();return 0;}
                try{using(var app=new DesktopProgram(root,new[]{settings,studio,close},arg=="--settings"))Application.Run(app);}
                finally{gate.ReleaseMutex();}
            }
            return 0;
        }catch(Exception ex){MessageBox.Show(ex.Message,"Blockmate",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
    }
}
