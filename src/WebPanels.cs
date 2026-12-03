using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace PortTray {
    internal static class WebPanels {
        internal static Uri Parse(string value) {
            Uri url;
            if(!Uri.TryCreate(value,UriKind.Absolute,out url)||!url.IsWellFormedOriginalString()
                ||(url.Scheme!="http"&&url.Scheme!="https")||url.Host.Length==0||url.UserInfo.Length!=0)
                throw new FormatException("Web UI 必须是没有用户凭据的 HTTP(S) 地址。");
            return url;
        }
        internal static bool Matches(SocketRow e,Uri url) {
            if(e.Protocol!="TCP"||e.State!="监听"||e.Port!=url.Port)return false;
            string host=url.DnsSafeHost;
            IPAddress local;
            if(!IPAddress.TryParse(e.Local,out local))return false;
            bool any=local.Equals(IPAddress.Any)||local.Equals(IPAddress.IPv6Any);
            if(host.Equals("localhost",StringComparison.OrdinalIgnoreCase))return any||IPAddress.IsLoopback(local);
            IPAddress target;
            return IPAddress.TryParse(host,out target)&&(local.Equals(target)||(any&&local.AddressFamily==target.AddressFamily));
        }
        static string Unique(IEnumerable<string> urls) {
            var choices=urls.Where(u=>u!=null).Distinct(StringComparer.Ordinal).Take(2).ToArray();
            return choices.Length==1?choices[0]:null;
        }
        static bool ServesPanel(SocketRow e,Entry record,Uri url) {
            if(Matches(e,url))return true;
            // A published UI may reverse-proxy one of the task's declared local ports.
            return !url.IsLoopback&&record.Registration.webUiUrl!=null&&e.State=="监听"&&e.Protocol=="TCP"
                &&record.Registration.ports!=null&&record.Registration.ports.Contains(e.Port)
                &&record.Endpoints.Any(endpoint=>endpoint.Pid==e.Pid&&endpoint.Port==e.Port&&endpoint.Local==e.Local&&endpoint.Protocol=="TCP");
        }
        internal static void Attach(List<Entry> rows) {
            var builtIn=rows.Where(r=>r.Group==Inventory.Billion&&r.Url!=null).ToList();
            var records=rows.Where(r=>r.Group==Inventory.Registered).ToList();
            foreach(var r in records) {
                if(r.Registration.startWith!=null)r.StartPanelId=r.Id;
                if(!String.IsNullOrEmpty(r.Registration.webUiUrl)) {
                    var url=new Uri(r.Registration.webUiUrl);
                    if(!url.IsLoopback||r.Endpoints.Any(e=>Matches(e,url)))r.Url=url.AbsoluteUri;
                } else {
                    r.Url=Unique(builtIn.Where(b=>r.MatchedPids.Contains(b.Pid)
                        ||Launch.IsBiliPath(r.Registration.entry)&&r.Endpoints.Any(e=>e.Pid==b.Pid&&Matches(e,new Uri(b.Url)))).Select(b=>b.Url));
                }
            }
            var byId=records.ToDictionary(r=>r.Id);
            foreach(var alias in rows.Where(r=>r.Group==Inventory.Billion&&r.RelatedIds!=null&&r.RelatedIds.Count==1)){
                Entry owner;
                if(byId.TryGetValue(alias.RelatedIds[0],out owner)&&owner.StartPanelId!=null
                    &&(alias.Pid==0||alias.Url==owner.Registration.webUiUrl))alias.StartPanelId=owner.Id;
            }
            foreach(var row in rows.Where(r=>r.Group==Inventory.Apps||r.Group==Inventory.Ports||r.Group==Inventory.Starts
                ||r.Group==Inventory.Billion&&r.Pid>0&&r.Url==null)) {
                bool processRow=row.Group==Inventory.Apps||row.Group==Inventory.Billion;
                var links=new List<string>();
                foreach(var b in builtIn.Where(b=>b.Pid==row.Pid))
                    if(processRow||row.Group==Inventory.Ports&&Matches(row.Endpoints[0],new Uri(b.Url)))links.Add(b.Url);
                if(row.RelatedIds!=null)foreach(string id in row.RelatedIds){
                    Entry r;if(!byId.TryGetValue(id,out r)||r.Url==null)continue;
                    var url=new Uri(r.Url);
                    if(row.Group==Inventory.Starts||processRow&&(r.MatchedPids.Contains(row.Pid)
                        ||r.Endpoints.Any(e=>e.Pid==row.Pid&&ServesPanel(e,r,url)))
                        ||row.Group==Inventory.Ports&&ServesPanel(row.Endpoints[0],r,url))links.Add(r.Url);
                }
                row.Url=Unique(links);
            }
        }
    }
}
