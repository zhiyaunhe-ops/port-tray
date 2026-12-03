using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Threading;

namespace PortTray {
    internal static class PanelLauncher {
        internal static bool Supported(Record r) {
            Uri url;
            if(r.kind!="按需"||!String.IsNullOrEmpty(r.taskPath)||!String.IsNullOrEmpty(r.serviceName)
                ||!Uri.TryCreate(r.webUiUrl,UriKind.Absolute,out url)||!url.IsLoopback
                ||(url.Scheme!="http"&&url.Scheme!="https")||!String.IsNullOrEmpty(url.UserInfo))return false;
            foreach(string path in new[]{r.startWith,r.entry,r.workspace})
                if(String.IsNullOrWhiteSpace(path)||!System.Text.RegularExpressions.Regex.IsMatch(path,@"^[a-zA-Z]:[\\/]"))return false;
            string name=Path.GetFileName(r.startWith).ToLowerInvariant(),ext=Path.GetExtension(r.entry).ToLowerInvariant();
            return (name=="python.exe"||name=="pythonw.exe")&&(ext==".py"||ext==".pyw")
                ||name=="pwsh.exe"&&ext==".ps1"||name=="node.exe"&&new[]{".js",".cjs",".mjs"}.Contains(ext);
        }
        static Process Existing(Record r) {
            var ids=new List<int>();
            using(var q=new ManagementObjectSearcher("SELECT Name,ProcessId,CommandLine FROM Win32_Process WHERE Name='pwsh.exe' OR Name='node.exe' OR Name='python.exe' OR Name='pythonw.exe'"))
            using(var rows=q.Get())foreach(ManagementBaseObject w in rows)using(w)
                if(Launch.OwnsScript(w,r.entry))ids.Add(Convert.ToInt32(w["ProcessId"]));
            if(ids.Count>1)throw new InvalidOperationException("同一脚本已有多个实例，请先确认要打开的面板。");
            if(ids.Count==0)return null;
            var p=Process.GetProcessById(ids[0]);
            try {
                var handle=p.Handle; // Pin this process while checking its entry point and listener.
                using(var q=new ManagementObjectSearcher("SELECT Name,CommandLine FROM Win32_Process WHERE ProcessId="+p.Id))
                using(var rows=q.Get())if(!rows.Cast<ManagementBaseObject>().Any(w=>Launch.OwnsScript(w,r.entry)))
                    throw new InvalidOperationException("进程已变化，请刷新后再点名称。");
                return p;
            } catch {p.Dispose();throw;}
        }
        static bool Listening(Uri url,Process process) {
            var warnings=new List<string>();var endpoints=Sockets.Read(warnings);
            if(warnings.Any(w=>w.StartsWith("TCP")))throw new InvalidOperationException("未能核对 TCP 端口归属。");
            var listeners=endpoints.Where(e=>WebPanels.Matches(e,url)).ToList();
            if(listeners.Any(e=>process==null||e.Pid!=process.Id))
                throw new InvalidOperationException("端口 "+url.Port+" 已由其他进程监听，未打开网页。");
            return listeners.Count!=0;
        }
        static bool PageReady(Uri url) {
            var request=(HttpWebRequest)WebRequest.Create(url);
            request.Method="GET";request.AllowAutoRedirect=false;request.Proxy=null;request.KeepAlive=false;
            request.Timeout=1200;request.ReadWriteTimeout=1200;
            try {using(var resp=(HttpWebResponse)request.GetResponse())return (int)resp.StatusCode>=200&&(int)resp.StatusCode<300;}
            catch(WebException ex){using(var resp=ex.Response as HttpWebResponse)
                return resp!=null&&resp.StatusCode==HttpStatusCode.Unauthorized&&!String.IsNullOrEmpty(resp.Headers["WWW-Authenticate"]);}
        }
        internal static string Ready(Record selected,CancellationToken cancel) {
            var problems=new List<string>();
            var all=Registrations.Read(problems);var r=all.SingleOrDefault(x=>x.id==selected.id);
            if(r==null||!Supported(r)||!Launch.SamePath(r.startWith,selected.startWith)||!Launch.SamePath(r.entry,selected.entry)
                ||!Launch.SamePath(r.workspace,selected.workspace)||r.webUiUrl!=selected.webUiUrl)
                throw new InvalidOperationException("启动配置已变化，请刷新后重新选择。");
            if(all.Count(x=>Launch.SamePath(x.entry,r.entry))!=1)throw new InvalidOperationException("多个任务共用这一入口，无法确定启动目标。");
            var url=new Uri(r.webUiUrl);
            Process process=Existing(r);
            try {
                cancel.ThrowIfCancellationRequested();
                if(process==null){
                    Listening(url,null);
                    if(!File.Exists(r.startWith)||!File.Exists(r.entry)||!Directory.Exists(r.workspace))
                        throw new FileNotFoundException("找不到登记的解释器、脚本或工作区，请更新登记。");
                    string prefix=Path.GetExtension(r.entry).Equals(".ps1",StringComparison.OrdinalIgnoreCase)?"-NoProfile -NonInteractive -File ":"";
                    process=Process.Start(new ProcessStartInfo(r.startWith,prefix+"\""+r.entry+"\""){
                        WorkingDirectory=r.workspace,UseShellExecute=false,CreateNoWindow=true});
                }
                var clock=Stopwatch.StartNew();
                do {
                    cancel.ThrowIfCancellationRequested();
                    if(process.HasExited)throw new InvalidOperationException("面板进程已退出（退出码 "+process.ExitCode+"），未打开网页。");
                    if(Listening(url,process)&&PageReady(url)&&!process.HasExited&&Listening(url,process))return url.AbsoluteUri;
                    cancel.WaitHandle.WaitOne(300);
                }while(clock.ElapsedMilliseconds<20000);
                throw new TimeoutException("网页在 20 秒内未就绪。进程未被停止；可检查日志后再次点击。");
            } finally {if(process!=null)process.Dispose();}
        }
    }
}
