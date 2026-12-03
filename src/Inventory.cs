using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Xml;

namespace PortTray {
    [DataContract] internal class Entry {
        [DataMember] public string Group, Name, Status, Value, Source, Detail, Url, Id, StopMode;
        [DataMember] public bool Secondary;
        [DataMember] public int Pid, Port;
        [DataMember(EmitDefaultValue=false)] public Record Registration;
        [DataMember(EmitDefaultValue=false)] public int[] MatchedPids;
        [DataMember(EmitDefaultValue=false)] public SocketRow[] Endpoints;
        [DataMember(EmitDefaultValue=false)] public List<string> RelatedIds;
        [DataMember(EmitDefaultValue=false)] public string StartPanelId;
        public bool HasPanel { get { return Url!=null||StartPanelId!=null; } }
        public string SearchText { get { return Name+"\n"+Status+"\n"+Value+"\n"+Source+"\n"+Detail; } }
    }
    internal class Proc {
        public int Id, Parent;
        public string Name, File, Born, Identity;
        public string[] Args, Scripts;
        public bool Dev, Bili;
        public string Display { get { return Scripts.Length == 0 ? Name : Launch.Leaf(Scripts[0]); } }
    }
    internal class Origin {
        public string Name, Kind, Status, Detail, Key, Hint, SystemId;
        public int ServicePid;
        public bool Secondary;
    }
    internal static class Launch {
        [DllImport("shell32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr CommandLineToArgvW(string line, out int count);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        static readonly Regex Script = new Regex(@"\.(pyw?|ps1|js|mjs|cjs|ts|vbs|bat|cmd|sh|rb|jar|pl|fsx)$",RegexOptions.IgnoreCase);
        static readonly Regex Runtime = new Regex(@"^(python(w|[0-9.]+)?|py|uv|uvx|node|deno|bun|pwsh|powershell|wscript|cscript|cmd|ssh|ssh-agent|autossh|javaw?|ruby|perl|dotnet|bash|wsl|php)(\.exe)?$", RegexOptions.IgnoreCase);
        public static string[] Split(string line) {
            if (String.IsNullOrWhiteSpace(line)) return new string[0];
            int n; IntPtr ptr = CommandLineToArgvW(line.Trim(), out n);
            if (ptr == IntPtr.Zero) return new string[0];
            try { var a=new string[n]; for(int i=0;i<n;i++) a[i]=Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr,i*IntPtr.Size)); return a; }
            finally { LocalFree(ptr); }
        }
        public static string Leaf(string s) { return (s??"").Replace('/','\\').Split('\\').Last(); }
        internal static bool SamePath(string x,string y){return String.Equals((x??"").Replace('/','\\'),(y??"").Replace('/','\\'),StringComparison.OrdinalIgnoreCase);}
        internal static bool OwnsScript(ManagementBaseObject w,string entry) {
            var a=Launch.Split(Convert.ToString(w["CommandLine"])); if(a.Length<2)return false;
            string host=Path.GetFileNameWithoutExtension(Convert.ToString(w["Name"])).ToLowerInvariant();
            string ext=Path.GetExtension(entry).ToLowerInvariant();
            if((host=="python"||host=="pythonw")&&(ext==".py"||ext==".pyw")){
                int i=1;while(i<a.Length && new[]{"-u","-B","-I","-E","-s","-S","-O","-OO","-Xutf8"}.Contains(a[i]))i++;
                return i<a.Length && SamePath(a[i],entry);
            }
            if(host=="node"&&new[]{".js",".mjs",".cjs"}.Contains(ext))return SamePath(a[1],entry);
            if(host=="pwsh" && ext==".ps1"){
                int i=1;while(i<a.Length && new[]{"-NoProfile","-NoLogo","-NonInteractive"}.Contains(a[i],StringComparer.OrdinalIgnoreCase))i++;
                return i+1<a.Length && a[i].Equals("-File",StringComparison.OrdinalIgnoreCase) && SamePath(a[i+1],entry);
            }
            return false;
        }
        public static bool IsRuntime(string name) { return Runtime.IsMatch(Leaf(name)); }
        public static string[] Scripts(string[] args) {
            var list=new List<string>();
            for(int i=1;i<args.Length;i++) {
                string s=args[i];
                if(i==1 && Regex.IsMatch(Leaf(args[0]),@"^python(w|[0-9.]*)?(\.exe)?$",RegexOptions.IgnoreCase) && Regex.IsMatch(s,@"^[A-Za-z]:[\\/].*\.exe$",RegexOptions.IgnoreCase)) list.Add(s);
                if(new[]{"-c","-command","-encodedcommand","-enc","-e","--eval","-encodedarguments","/c","/k"}.Contains(s,StringComparer.OrdinalIgnoreCase)) {
                    // Shell inline code and its remaining arguments are never displayed.
                    if((s.Equals("/c",StringComparison.OrdinalIgnoreCase)||s.Equals("/k",StringComparison.OrdinalIgnoreCase)) && i+1<args.Length && IsScript(args[i+1])) list.Add(args[i+1]);
                    break;
                }
                if(s=="-m" && i+1<args.Length && Regex.IsMatch(args[i+1],@"^[\w.-]+$")) { list.Add("-m "+args[i+1]); break; }
                if(IsScript(s)) list.Add(s);
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        static bool IsScript(string s) { return !s.StartsWith("-") && s.IndexOfAny(new[]{'|',';','&','\r','\n','"','<','>','?','='})<0 && !s.Contains("://") && Script.IsMatch(s); }
        public static string Key(string file, IEnumerable<string> args) { return Leaf(file).ToLowerInvariant()+"\0"+String.Join("\0",args); }
        public static bool IsBiliPath(string s) { return Regex.IsMatch(s??"", @"(^|[\\/])billion-context[\\/]",RegexOptions.IgnoreCase); }
        public static string Describe(string file,string[] scripts) { return String.Join("  →  ",new[]{file}.Concat(scripts).Where(x=>!String.IsNullOrWhiteSpace(x))); }
    }

    [DataContract] internal class Inventory {
        [DataMember] public readonly List<Entry> Rows=new List<Entry>();
        [DataMember] public readonly List<string> Warnings=new List<string>();
        [DataMember] public readonly DateTime Time=DateTime.Now;
        const string Missing="未取得";
        public const string Apps="后台程序", Ports="端口占用", Starts="启动来源", Billion="Billion Context", Registered="已登记";
        static string Val(ManagementBaseObject w,string k) { return Convert.ToString(w[k]); }
        static int Num(ManagementBaseObject w,string k) { return Convert.ToInt32(w[k]); }
        void Wmi(string select,Action<ManagementBaseObject> visit,string name) {
            try { using(var q=new ManagementObjectSearcher(select)) using(var list=q.Get()) foreach(ManagementBaseObject w in list) using(w) visit(w); }
            catch(Exception ex) { Warnings.Add(name+"："+ex.Message); }
        }
        static string ScheduleTime(object d) { var dt=Convert.ToDateTime(d); return dt.Year<2000 ? "—" : dt.ToString("yyyy-MM-dd HH:mm:ss"); }
        static string[] TaskStates={"未知","已禁用","排队中","就绪","运行中"};
        static string Trigger(string t) {
            switch(t) { case "CalendarTrigger": return "日历"; case "TimeTrigger":return "定时"; case "BootTrigger":return "开机"; case "LogonTrigger":return "登录"; case "EventTrigger":return "事件"; case "IdleTrigger":return "空闲"; case "SessionStateChangeTrigger":return "会话切换"; default:return t.Replace("Trigger",""); }
        }
        void Folder(dynamic folder,List<Origin> list) {
            string path=(string)folder.Path;
            try {
                foreach(dynamic task in folder.GetTasks(1)) {
                    try {
                        var xml=new XmlDocument { XmlResolver=null }; xml.LoadXml((string)task.Xml);
                        var ns=new XmlNamespaceManager(xml.NameTable); ns.AddNamespace("t",xml.DocumentElement.NamespaceURI);
                        var triggers=new List<string>();
                        foreach(XmlNode n in xml.SelectNodes("//t:Triggers/*",ns)) {
                            var rep=n.SelectSingleNode("t:Repetition/t:Interval",ns);
                            string repeat=rep==null?"":" · 每 "+XmlConvert.ToTimeSpan(rep.InnerText).ToString();
                            triggers.Add(Trigger(n.LocalName)+repeat);
                        }
                        int state=(int)task.State;
                        string times="触发："+String.Join("；",triggers)+"\r\n上次运行："+ScheduleTime(task.LastRunTime)+"    下次计划："+ScheduleTime(task.NextRunTime);
                        foreach(XmlNode a in xml.SelectNodes("//t:Actions/*",ns)) {
                            var c=a.SelectSingleNode("t:Command",ns); var arg=a.SelectSingleNode("t:Arguments",ns); var wd=a.SelectSingleNode("t:WorkingDirectory",ns);
                            string file=c==null?a.LocalName:Environment.ExpandEnvironmentVariables(c.InnerText.Trim('"'));
                            var args=Launch.Split("app "+(arg==null?"":arg.InnerText));
                            string[] scripts=Launch.Scripts(args);
                            string desc=Launch.Describe(file,scripts);
                            list.Add(new Origin {Kind="计划任务",Name=(string)task.Name,SystemId=(string)task.Path,Status=TaskStates[state],Key=c==null?null:Launch.Key(file,args.Skip(1)),
                                Hint=scripts.Length==0?Launch.Leaf(file):String.Join(" → ",scripts.Select(Launch.Leaf)),
                                Secondary=path.StartsWith(@"\Microsoft\Windows",StringComparison.OrdinalIgnoreCase),
                                Detail="任务："+(string)task.Path+"\r\n操作："+desc+(wd==null?"":"\r\n工作目录："+wd.InnerText)+"\r\n"+times});
                        }
                    } catch(Exception ex){ Warnings.Add("任务 "+(string)task.Path+"："+ex.Message); }
                }
            } catch(COMException ex){ Warnings.Add("计划任务 "+path+"："+ex.Message); }
            try { foreach(dynamic f in folder.GetFolders(0)) Folder(f,list); }
            catch(COMException ex) { Warnings.Add("计划目录 "+path+"："+ex.Message); }
        }
        internal static Inventory ReadLocal() { var inv=new Inventory(); inv.Collect(); return inv; }
        void Collect() {
            var ps=new Dictionary<int,Proc>();
            Wmi("SELECT ProcessId,ParentProcessId,Name,ExecutablePath,CommandLine,CreationDate FROM Win32_Process",w=>{
                string file=Val(w,"ExecutablePath"),name=Val(w,"Name");
                string[] a=Launch.Split(Val(w,"CommandLine")),s=Launch.Scripts(a);
                var p=new Proc{Id=Num(w,"ProcessId"),Parent=Num(w,"ParentProcessId"),Name=name,File=file,Born=Val(w,"CreationDate"),Args=a,Scripts=s,
                    Identity=a.Length==0?null:Launch.Key(name,a.Skip(1)), Dev=Launch.IsRuntime(name)||s.Length>0, Bili=s.Any(Launch.IsBiliPath)};
                ps[p.Id]=p;
            },"进程");
            var sockets=Sockets.Read(Warnings);
            var sources=new List<Origin>();
            try {dynamic svc=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); svc.Connect(); Folder(svc.GetFolder(@"\"),sources);}
            catch(Exception ex){Warnings.Add("任务计划程序："+ex.Message);}
            Wmi("SELECT Name,Command,Location FROM Win32_StartupCommand",w=>{
                var a=Launch.Split(Val(w,"Command")); string file=a.FirstOrDefault()??Missing; string[] s=Launch.Scripts(a);
                sources.Add(new Origin{Kind="登录启动",Name=Val(w,"Name"),Status="已登记",Key=Launch.Key(file,a.Skip(1)),Hint=Launch.Leaf(s.FirstOrDefault()??file),Detail="位置："+Val(w,"Location")+"\r\n启动："+Launch.Describe(file,s)});
            },"登录启动项");
            Wmi("SELECT Name,DisplayName,State,StartMode,ProcessId,PathName FROM Win32_Service",w=>{
                string cmd=Val(w,"PathName"); var a=Launch.Split(cmd); string file=a.FirstOrDefault()??Missing;
                if(!cmd.StartsWith("\"")) { var m=Regex.Match(cmd,@"^(.+?\.exe)(?:\s|$)",RegexOptions.IgnoreCase); if(m.Success) { file=m.Groups[1].Value; a=Launch.Split("\""+file+"\" "+cmd.Substring(m.Length)); } }
                var s=Launch.Scripts(a);
                sources.Add(new Origin{Kind="服务",Name=Val(w,"DisplayName"),SystemId=Val(w,"Name"),Status=Val(w,"State")=="Running"?"运行中":Val(w,"State")=="Stopped"?"已停止":Val(w,"State"),
                    ServicePid=Num(w,"ProcessId"), Hint=Launch.Leaf(s.FirstOrDefault()??file),
                    Secondary=file.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)+"\\",StringComparison.OrdinalIgnoreCase),
                    Detail="服务名："+Val(w,"Name")+"\r\n启动方式："+Val(w,"StartMode")+"\r\n程序："+Launch.Describe(file,s)});
            },"Windows 服务");
            var byKey=sources.Where(s=>s.Key!=null).ToLookup(s=>s.Key,StringComparer.Ordinal);
            var byPid=sources.Where(s=>s.ServicePid>0).ToLookup(s=>s.ServicePid);
            var ports=sockets.ToLookup(s=>s.Pid);
            foreach(var s in sources) Rows.Add(new Entry{Group=Starts,Name=s.Name,Status=s.Status,Value=s.Kind,Source=s.Hint,Detail=s.Detail+(s.ServicePid>0?"\r\n服务 PID："+s.ServicePid:""),Pid=s.ServicePid,Secondary=s.Secondary});
            var onlineDashboard=new HashSet<int>();
            foreach(var p in ps.Values) {
                var chain=new List<Proc>{p}; var parent=p;
                for(Proc up; ps.TryGetValue(parent.Parent,out up) && !chain.Contains(up); parent=up) {
                    if(String.IsNullOrEmpty(parent.Born)||String.IsNullOrEmpty(up.Born)||String.CompareOrdinal(up.Born,parent.Born)>0) break;
                    chain.Add(up);
                }
                var matched=chain.SelectMany(q=>byKey[q.Identity??""]).Select(o=>o.Name).Distinct().ToArray();
                string trace=String.Join("  ←  ",chain.Select(q=>q.Display+" ("+q.Id+")"));
                string src=String.Join("、",matched);
                string services=String.Join("、",byPid[p.Id].Select(o=>o.Name));
                var bound=ports[p.Id].Where(x=>!x.Connection).OrderBy(x=>x.Port).ToList();
                string shortPorts=String.Join("  ",bound.Select(x=>x.Protocol+" "+x.Port).Distinct());
                string detail="PID："+p.Id+"    程序："+(p.File.Length==0?p.Name:p.File)
                    +(p.Scripts.Length>0?"\r\n脚本 / 模块："+String.Join("  →  ",p.Scripts):"")
                    +"\r\n进程链："+trace+(src.Length==0?"":"\r\n启动操作匹配："+src)+(services.Length==0?"":"\r\n同 PID 服务："+services);
                string origin=src.Length>0?src:services.Length>0?services:chain.Count>1?chain[1].Display:"—";
                if(p.Dev) Rows.Add(new Entry{Group=Apps,Name=p.Display,Status=bound.Count==0?"无监听":"有端口",Value=shortPorts.Length>0?shortPorts:"—",Source=origin,Detail=detail,Pid=p.Id});
                foreach(var ep in ports[p.Id]) AddPort(ep,p.Display,origin,detail);
                if (!p.Bili) continue;
                bool dash=p.Scripts.Any(s=>Launch.Leaf(s).Equals("bili_dashboard.py",StringComparison.OrdinalIgnoreCase));
                bool proxy=p.Args.Contains("start") && p.Args.Contains("--port") && p.Scripts.Any(Launch.IsBiliPath);
                var loop=bound.FirstOrDefault(e=>e.Protocol=="TCP"&&e.Local=="127.0.0.1" && (dash?e.Port==8769:proxy && p.Args.SkipWhile(a=>a!="--port").Skip(1).FirstOrDefault()==e.Port.ToString()));
                if(dash&&loop!=null) onlineDashboard.Add(loop.Port);
                bool dsh=p.Scripts.Any(s=>s.IndexOf(@"\.dsh\",StringComparison.OrdinalIgnoreCase)>=0);
                string label=dash?"DSH + YonCode 总览":proxy?(dsh?"DSH 压缩代理":p.Scripts.Any(s=>s.IndexOf("yoncode",StringComparison.OrdinalIgnoreCase)>=0)?"YonCode 压缩代理":"Billion Context 代理"):p.Display;
                Rows.Add(new Entry{Group=Billion,Name=label,Status="运行中",Value=shortPorts.Length>0?shortPorts:"—",Source=p.Display,Detail=detail,Pid=p.Id,Port=loop==null?0:loop.Port,Url=loop==null?null:"http://127.0.0.1:"+loop.Port+(dash?"/":"/__bili/")});
            }
            foreach(var ep in sockets.Where(s=>!ps.ContainsKey(s.Pid))) AddPort(ep,ep.Pid==0?"系统 / 无所属进程":"进程已结束或不可见","—","快照未取得对应进程。");
            var records=Registrations.Read(Warnings);
            Registrations.Join(records,Rows,ps.Values.ToList(),sockets,sources);
            var dashboard=records.FirstOrDefault(x=>Launch.Leaf(x.entry).Equals("bili_dashboard.py",StringComparison.OrdinalIgnoreCase));
            if(dashboard!=null && onlineDashboard.Count==0) {
                bool busy=sockets.Any(x=>x.Protocol=="TCP" && !x.Connection && x.Port==8769 && new[]{"127.0.0.1","0.0.0.0","::"}.Contains(x.Local));
                Rows.Add(new Entry{Group=Billion,Name="DSH + YonCode 总览",Status=busy?"端口已占用":"未监听",Value="预设 TCP 8769",Source="本机已安装",Port=8769,
                    RelatedIds=new List<string>{dashboard.id},Detail="总览脚本："+dashboard.entry+"\r\n手动启动：python \""+dashboard.entry+"\"\r\n打开地址：http://127.0.0.1:8769/"});
            }
            WebPanels.Attach(Rows);
        }
        void AddPort(SocketRow e,string name,string src,string detail) {
            string value=e.Protocol+"  "+SocketRow.Address(e.Local,e.Port);
            Rows.Add(new Entry{Group=Ports,Name=name,Status=e.State,Value=value,Source=src,Secondary=e.Connection,Port=e.Port,Pid=e.Pid,Endpoints=new[]{e},
                Detail="本地："+value+(e.Connection?"    对端："+SocketRow.Address(e.Remote,e.RemotePort):"")+"\r\n"+detail});
        }
    }
}
