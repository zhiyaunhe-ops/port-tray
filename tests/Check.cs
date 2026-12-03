using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;

namespace PortTray {
    public class Check {
        static void Need(bool ok,string why){if(!ok)throw new Exception(why);}
        [STAThread] public static void Main(string[] args) {
            var timer=Stopwatch.StartNew();
            var server=new TcpListener(IPAddress.Loopback,0); server.Start();
            Inventory inv;
            try {using(var udp=new UdpClient(new IPEndPoint(IPAddress.IPv6Loopback,0)))
                 using(var client=new TcpClient(AddressFamily.InterNetwork)){
                    int tcp=((IPEndPoint)server.LocalEndpoint).Port,v6=((IPEndPoint)udp.Client.LocalEndPoint).Port,me=Process.GetCurrentProcess().Id;
                    client.Connect(IPAddress.Loopback,tcp);
                    using(var peer=server.AcceptTcpClient()){
                        inv=Inventory.ReadLocal();
                        var own=inv.Rows.Where(r=>r.Group==Inventory.Ports&&r.Pid==me).ToArray();
                        Need(own.Any(r=>r.Port==tcp&&!r.Secondary&&r.Value.Contains("127.0.0.1:")),"TCP4 监听与 PID");
                        Need(own.Any(r=>r.Port==tcp&&r.Secondary&&r.Detail.Contains(SocketRow.Address("127.0.0.1",((IPEndPoint)client.Client.LocalEndPoint).Port))),"TCP 对端与状态");
                        Need(own.Any(r=>r.Port==v6&&r.Value.Contains("UDP  [::1]")),"UDP6 绑定与 PID");
                    }
                 }
            }finally{server.Stop();}
            foreach(var g in inv.Rows.GroupBy(r=>r.Group))Console.WriteLine("{0}: {1}",g.Key,g.Count());
            foreach(string w in inv.Warnings)Console.WriteLine("WARNING "+w);
            Need(inv.Rows.Any(r=>r.Group==Inventory.Starts&&r.Value=="计划任务"),"应可读取本机已存在的计划任务");
            Need(inv.Rows.Any(r=>r.Group==Inventory.Apps),"应可读取启动本次检查的运行时进程");
            foreach(var r in inv.Rows.Where(r=>r.Group==Inventory.Billion || r.Group==Inventory.Registered))
                Console.WriteLine("{0} | {1} | {2} | {3}",r.Group,r.Name,r.Status,r.Value);
            Console.WriteLine("snapshot ms="+timer.ElapsedMilliseconds);
            var secret=Launch.Split("pwsh -Command \"echo private.py\"");
            Need(Launch.Scripts(secret).Length==0,"内联命令不应显示");
            var details=new List<Entry>();
            var testRecord=new Record{id="test",name="未启动",entry=@"C:\work\task.py",purpose="登记不代表在线",kind="按需",harness="test",workspace=@"C:\work",ports=new[]{12345}};
            var other=new Proc{Id=73,Name="python.exe",Scripts=new[]{@"C:\work\other.py",testRecord.entry}};
            Registrations.Join(new List<Record>{testRecord},details,new List<Proc>{other},new List<SocketRow>{new SocketRow{Pid=73,Port=12345,State="监听"}},new List<Origin>());
            Need(details.Single().Status=="未匹配"&&details.Single().Pid==0,"端口撞号或脚本参数不能作为归属依据");
            Dpi.Initialize();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            using(var icon=new Icon(Path.Combine(args[0],"PortTray.ico")))using(var w=new Window(icon)){
                w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-24000,-24000);w.ShowInTaskbar=false;w.Show();
                w.Present(inv);w.SelectGroup(Inventory.Ports);w.Filter("65536");Need(w.VisibleRows==0,"无匹配筛选");
                var socket=inv.Rows.First(r=>r.Group==Inventory.Ports&&!r.Secondary&&r.Port>0); w.Filter(socket.Port.ToString());Need(w.VisibleRows>0,"端口查询");
                w.Filter(""); w.SelectGroup(Inventory.Billion);
                Need(w.VisibleRows==inv.Rows.Count(r=>r.Group==Inventory.Billion),"Billion 页面");
                w.SelectGroup(Inventory.Registered);Need(w.VisibleRows==inv.Rows.Count(r=>r.Group==Inventory.Registered),"登记页面");
                Console.WriteLine("render: "+Dpi.GetDpiForWindow(w.Handle)+" dpi; "+w.Width+" x "+w.Height);
                using(var bmp=new Bitmap(w.Width,w.Height)){w.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));bmp.Save(Path.Combine(args[0],"registry-preview.png"));}
            }
        }
    }
}
