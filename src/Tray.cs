using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PortTray {
    internal sealed class Tray : ApplicationContext {
        const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run", RunName="PortTray";
        readonly Icon icon=new Icon(Path.Combine(Desktop.Home,"PortTray.ico"),Dpi.SmallIcon()); readonly NotifyIcon tray; readonly ContextMenuStrip menu=new ContextMenuStrip();
        readonly Control dispatcher=new Control(); Window window;
        readonly LocalApi api=new LocalApi();
        readonly RegisteredWaitHandle signal;
        public Tray(EventWaitHandle show, bool background) {
            var unused=dispatcher.Handle;
            signal=ThreadPool.RegisterWaitForSingleObject(show,(s,t)=>{if(!dispatcher.IsDisposed)dispatcher.BeginInvoke(new Action(()=>Open(null)));},null,Timeout.Infinite,false);
            menu.Items.Add("打开端口与后台",null,(s,e)=>Open(null));
            menu.Items.Add("Billion Context",null,(s,e)=>Open(Inventory.Billion));menu.Items.Add(new ToolStripSeparator());
            var login=new ToolStripMenuItem("登录时启动");
            menu.Opening+=(s,e)=>{using(var k=Registry.CurrentUser.OpenSubKey(Run))login.Checked=k!=null&&Object.Equals(k.GetValue(RunName),QuotePath());};
            login.Click+=(s,e)=>{try{using(var k=Registry.CurrentUser.CreateSubKey(Run)){if(login.Checked)k.DeleteValue(RunName,false);else k.SetValue(RunName,QuotePath());}}
                catch(Exception ex){MessageBox.Show(ex.Message,"登录启动设置失败");}};
            menu.Items.Add(login);menu.Items.Add("退出托盘",null,(s,e)=>ExitThread());
            tray=new NotifyIcon{Icon=icon,ContextMenuStrip=menu,Text="端口与后台 · 单击查看",Visible=true};
            tray.MouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left)Open(null);};
            if(!background)dispatcher.BeginInvoke(new Action(()=>Open(null)));
        }
        static string QuotePath(){return "\""+System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName+"\" -NoProfile -STA -WindowStyle Hidden -File \""+Path.Combine(Desktop.Home,"start.ps1")+"\" -TrayOnly";}
        void Open(string group){
            if(window==null||window.IsDisposed){window=new Window(icon);if(group!=null)window.SelectGroup(group);window.Show();window.LoadNow();}
            else{if(group!=null)window.SelectGroup(group);if(window.WindowState==FormWindowState.Minimized)window.WindowState=FormWindowState.Normal;window.Show();window.Activate();}
        }
        protected override void ExitThreadCore(){
            api.Dispose();signal.Unregister(null);tray.Visible=false;tray.Dispose();menu.Dispose();if(window!=null)window.Dispose();dispatcher.Dispose();icon.Dispose();base.ExitThreadCore();
        }
    }
    public static class Desktop {
        internal static string Home {get{return Path.GetDirectoryName(typeof(Desktop).Assembly.Location);}}
        public static void Run(bool background) {
            string key=@"Local\PortTray."+WindowsIdentity.GetCurrent().User.Value;
            bool first; using(var gate=new Mutex(true,key,out first)) using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,key+".Open")) {
                if(!first){if(!background)show.Set();return;}
                Dpi.Initialize();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new Tray(show,background));
                gate.ReleaseMutex();
            }
        }
    }
}
