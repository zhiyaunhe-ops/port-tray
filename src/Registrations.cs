using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace PortTray {
    // DataContractJsonSerializer fills these fields from the local registration.
    #pragma warning disable 0649
    [DataContract] internal class Record {
        [DataMember(IsRequired=true)] public string id, name, purpose, harness, workspace, entry, kind;
        [DataMember] public string log, schedule, taskPath, serviceName, stopHint, updated, stopMode;
        [DataMember(EmitDefaultValue=false)] public string webUiUrl;
        [DataMember(EmitDefaultValue=false)] public string startWith;
        [DataMember] public int[] ports;
    }
    #pragma warning restore 0649
    internal static class Registrations {
        internal static List<Record> Read(List<string> warnings) {
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PortTray","entries");
            var result=new List<Record>();
            if(!Directory.Exists(folder)) return result;
            foreach(string path in Directory.GetFiles(folder,"*.json")) {
                try {
                    using(var f=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                        var r=(Record)new DataContractJsonSerializer(typeof(Record)).ReadObject(f);
                        if(r==null||r.id!=Path.GetFileNameWithoutExtension(path)||new[]{r.name,r.purpose,r.harness,r.workspace,r.entry,r.kind}.Any(String.IsNullOrWhiteSpace))throw new InvalidDataException("缺少有效的登记字段");
                        if(r.webUiUrl!=null) {
                            try { r.webUiUrl=WebPanels.Parse(r.webUiUrl).AbsoluteUri; }
                            catch(FormatException ex){warnings.Add("登记 "+r.id+"："+ex.Message);r.webUiUrl=null;}
                        }
                        if(r.startWith!=null&&!PanelLauncher.Supported(r)) {
                            warnings.Add("登记 "+r.id+"：按需启动配置无效，只保留查看。");r.startWith=null;
                        }
                        result.Add(r);
                    }
                }catch(Exception ex){warnings.Add("登记 "+Path.GetFileName(path)+"："+ex.Message);}
            }
            return result;
        }
        static bool Eq(string x,string y){return !String.IsNullOrEmpty(x)&&String.Equals(x.Replace('/','\\'),(y??"").Replace('/','\\'),StringComparison.OrdinalIgnoreCase);}
        public static void Join(List<Record> records,List<Entry> rows,List<Proc> ps,List<SocketRow> sockets,List<Origin> sources) {
            foreach(var r in records) {
                var source=sources.FirstOrDefault(o=>o.Kind=="计划任务"&&Eq(o.SystemId,r.taskPath)||o.Kind=="服务"&&Eq(o.SystemId,r.serviceName));
                bool unique=records.Count(o=>Eq(o.entry,r.entry))==1;
                var owners=ps.Where(p=>unique&&(Eq(p.Scripts.FirstOrDefault(),r.entry)||!Launch.IsRuntime(p.Name)&&Eq(p.File,r.entry))
                    ||source!=null&&(source.ServicePid>0&&source.ServicePid==p.Id||source.Key!=null&&source.Key==p.Identity)).ToList();
                var pids=new HashSet<int>(owners.Select(p=>p.Id));
                var tree=new Dictionary<int,Proc>(); foreach(var p in owners)tree[p.Id]=p;
                // Shared service hosts do not establish ownership of their child processes.
                if(source==null||source.Kind!="服务"){
                    var frontier=owners;var children=ps.ToLookup(p=>p.Parent);
                    while(frontier.Count!=0){
                        var next=new List<Proc>();
                        foreach(var parent in frontier)foreach(var child in children[parent.Id]){
                            if(tree.ContainsKey(child.Id)||String.IsNullOrEmpty(parent.Born)||String.IsNullOrEmpty(child.Born)||String.CompareOrdinal(parent.Born,child.Born)>0)continue;
                            tree[child.Id]=child;next.Add(child);
                        }
                        frontier=next;
                    }
                }
                var live=sockets.Where(e=>!e.Connection&&tree.ContainsKey(e.Pid)).ToList();
                string actual=String.Join("  ",live.OrderBy(e=>e.Port).Select(e=>e.Protocol+" "+e.Port).Distinct());
                string summary="用途："+r.purpose+"\r\n登记方："+r.harness+"    类型："+r.kind+"\r\n工作区："+r.workspace+"\r\n登记入口："+r.entry
                    +(String.IsNullOrEmpty(r.schedule)?"":"\r\n调度说明："+r.schedule)+(String.IsNullOrEmpty(r.taskPath)?"":"\r\n登记任务："+r.taskPath)
                    +(String.IsNullOrEmpty(r.serviceName)?"":"\r\n登记服务："+r.serviceName)
                    +(r.webUiUrl==null?"":"\r\nWeb UI："+r.webUiUrl)
                    +(String.IsNullOrEmpty(r.log)?"":"\r\n日志："+r.log)+(r.ports==null||r.ports.Length==0?"":"\r\n预设本地端口："+String.Join(", ",r.ports))
                    +(String.IsNullOrEmpty(r.stopHint)?"":"\r\n如何停止："+r.stopHint)+"\r\n登记更新："+r.updated;
                string state=pids.Count>0?"运行中":source!=null?source.Status:"未匹配";
                string evidence=(pids.Count>0?"入口匹配 PID："+String.Join(", ",pids):"未匹配到当前进程")
                    +(live.Count==0?"":"\r\n实际端点："+String.Join("；",live.Select(e=>e.Protocol+" "+SocketRow.Address(e.Local,e.Port)+" (PID "+e.Pid+")")))
                    +(source==null?"":"\r\n系统来源："+source.Status+"\r\n"+source.Detail);
                foreach(var item in rows.Where(e=>e.Group!=Inventory.Registered && (e.Pid>0 && tree.ContainsKey(e.Pid)
                    || source!=null && e.Group==Inventory.Starts && e.Name==source.Name && e.Detail.StartsWith(source.Detail,StringComparison.Ordinal)))) {
                    item.Detail+="\r\n\r\n登记："+r.name+"\r\n"+summary;
                    if(item.RelatedIds==null)item.RelatedIds=new List<string>();item.RelatedIds.Add(r.id);
                }
                rows.Add(new Entry{Group=Inventory.Registered,Name=r.name,Id=r.id,StopMode=r.stopMode,Status=state,Value=actual.Length>0?actual:r.kind,Source=r.purpose,
                    Pid=pids.Count==1?pids.First():0,Registration=r,MatchedPids=pids.OrderBy(n=>n).ToArray(),Endpoints=live.ToArray(),Detail=summary+"\r\n\r\n"+evidence});
            }
        }
    }
}
