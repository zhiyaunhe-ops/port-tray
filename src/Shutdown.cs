using System;
using System.IO;
using System.Linq;
using System.Management;
using System.Diagnostics;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Runtime.Serialization;

namespace PortTray {
    [DataContract] internal sealed class StopPlan {
        [DataMember] public string id, target, description;
    }
    internal static class Shutdown {
        [DllImport("kernel32.dll",SetLastError=true)]static extern SafeProcessHandle OpenProcess(int access,bool inherit,int pid);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetProcessTimes(SafeProcessHandle h,out long created,out long exited,out long kernel,out long user);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool TerminateProcess(SafeProcessHandle h,uint code);
        [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(SafeProcessHandle h,uint ms);
        static bool Same(string x,string y){return String.Equals((x??"").Replace('/','\\'),(y??"").Replace('/','\\'),StringComparison.OrdinalIgnoreCase);}
        static bool Owns(ManagementBaseObject w,string entry) {
            var a=Launch.Split(Convert.ToString(w["CommandLine"])); if(a.Length<2)return false;
            string host=Path.GetFileNameWithoutExtension(Convert.ToString(w["Name"])).ToLowerInvariant();
            string ext=Path.GetExtension(entry).ToLowerInvariant();
            if((host=="python"||host=="pythonw")&&(ext==".py"||ext==".pyw")){
                int i=1;while(i<a.Length && new[]{"-u","-B","-I","-E","-s","-S","-O","-OO","-Xutf8"}.Contains(a[i]))i++;
                return i<a.Length && Same(a[i],entry);
            }
            if(host=="node"&&new[]{".js",".mjs",".cjs"}.Contains(ext))return Same(a[1],entry);
            if(host=="pwsh" && ext==".ps1"){
                int i=1;while(i<a.Length && new[]{"-NoProfile","-NoLogo","-NonInteractive"}.Contains(a[i],StringComparer.OrdinalIgnoreCase))i++;
                return i+1<a.Length && a[i].Equals("-File",StringComparison.OrdinalIgnoreCase) && Same(a[i+1],entry);
            }
            return false;
        }
        static void Check(string expected,string actual){if(expected!=null && !String.Equals(expected,actual,StringComparison.Ordinal))throw new InvalidOperationException("目标已变化，请重新预览。");}
        internal static StopPlan Run(string id,string expected) {
            var problems=new List<string>();var all=Registrations.Read(problems);var r=all.SingleOrDefault(x=>x.id==id);
            if(r==null)throw new InvalidOperationException("找不到登记。");
            if(r.stopMode=="task" && !String.IsNullOrEmpty(r.taskPath) && r.taskPath.StartsWith(@"\") && !r.taskPath.StartsWith(@"\Microsoft\",StringComparison.OrdinalIgnoreCase)){
                dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); scheduler.Connect();
                var instances=new List<dynamic>();foreach(dynamic t in scheduler.GetRunningTasks(1))if(Same((string)t.Path,r.taskPath))instances.Add(t);
                if(instances.Count!=1)throw new InvalidOperationException("需要唯一一个正在执行的计划任务实例；实际："+instances.Count);
                dynamic task=instances[0];string key="task:"+(string)task.InstanceGuid; Check(expected,key);
                if(expected!=null){task.Stop();var wait=Stopwatch.StartNew();
                    while(true){bool found=false;foreach(dynamic item in scheduler.GetRunningTasks(1))if(String.Equals((string)item.InstanceGuid,(string)key.Substring(5),StringComparison.OrdinalIgnoreCase)){found=true;break;}
                        if(!found)break;if(wait.ElapsedMilliseconds>=3000)throw new InvalidOperationException("已请求停止，任务计划程序尚未确认退出。");System.Threading.Thread.Sleep(100);}
                }
                return new StopPlan{id=id,target=key,description="结束 "+r.taskPath+" 的本次执行。保留后续调度；独立派生的进程不在操作范围内。"};
            }
            if(r.stopMode!="process"||!String.IsNullOrEmpty(r.taskPath)||!String.IsNullOrEmpty(r.serviceName))throw new InvalidOperationException("这项登记只供查看，未启用受管停止。");
            if(all.Count(o=>Same(o.entry,r.entry))!=1)throw new InvalidOperationException("入口由多项登记共用，不能唯一归属。");
            var ids=new List<int>();
            using(var q=new ManagementObjectSearcher("SELECT ProcessId,Name,CommandLine FROM Win32_Process"))using(var group=q.Get())
                foreach(ManagementBaseObject w in group)using(w)if(Owns(w,r.entry))ids.Add(Convert.ToInt32(w["ProcessId"]));
            if(ids.Count!=1)throw new InvalidOperationException("需要唯一一个以登记脚本为入口的进程；实际："+ids.Count);
            int pid=ids[0]; if(pid==Process.GetCurrentProcess().Id)throw new InvalidOperationException("不能在这里结束托盘自身。");
            using(var handle=OpenProcess(0x1000|0x100000|(expected==null?0:1),false,pid)){
                if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
                long born,exit,k,u;if(!GetProcessTimes(handle,out born,out exit,out k,out u))throw new Win32Exception(Marshal.GetLastWin32Error());
                string key="process:"+pid+":"+born; Check(expected,key);
                using(var q=new ManagementObjectSearcher("SELECT Name,CommandLine FROM Win32_Process WHERE ProcessId="+pid))using(var rows=q.Get()){
                    if(!rows.Cast<ManagementBaseObject>().Any(w=>Owns(w,r.entry)))throw new InvalidOperationException("进程入口已经变化。");
                }
                using(var q=new ManagementObjectSearcher("SELECT CreationDate,ExecutablePath FROM Win32_Process WHERE ParentProcessId="+pid))using(var children=q.Get()){
                    string consoleHost=Path.Combine(Environment.SystemDirectory,"conhost.exe");
                    if(children.Cast<ManagementBaseObject>().Any(w=>!Same(Convert.ToString(w["ExecutablePath"]),consoleHost)
                        && ManagementDateTimeConverter.ToDateTime(Convert.ToString(w["CreationDate"])).ToUniversalTime()>=DateTime.FromFileTimeUtc(born).AddMilliseconds(-1)))
                        throw new InvalidOperationException("进程有活动子进程，请通过它自己的管理入口停止。");
                }
                if(expected!=null){if(!TerminateProcess(handle,1))throw new Win32Exception(Marshal.GetLastWin32Error());
                    if(WaitForSingleObject(handle,3000)!=0)throw new InvalidOperationException("已发出终止请求，尚未确认退出。");}
                return new StopPlan{id=id,target=key,description="终止 "+r.name+"（PID "+pid+"）\r\n"+r.entry+"\r\n进程不能清理未保存的数据。"};
            }
        }
    }
}
