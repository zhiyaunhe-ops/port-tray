using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Security.Principal;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PortTray {
    [DataContract] internal class Request {
        [DataMember] public string op {get;set;}
        [DataMember] public string id {get;set;}
        [DataMember] public string target {get;set;}
        [DataMember] public int port {get;set;}
    }
    internal static class Json {
        internal static string Write(object obj){using(var s=new MemoryStream()){new DataContractJsonSerializer(obj.GetType()).WriteObject(s,obj);return Encoding.UTF8.GetString(s.ToArray());}}
        internal static T Read<T>(string str){using(var s=new MemoryStream(Encoding.UTF8.GetBytes(str)))return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(s);}
    }
    internal sealed class LocalApi : IDisposable {
        readonly Thread thread;volatile bool closed;NamedPipeServerStream listener;readonly object sync=new object();
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool GetNamedPipeClientComputerName(SafePipeHandle pipe,StringBuilder name,uint length);
        internal LocalApi(){thread=new Thread(Serve){IsBackground=true,Name="PortTray local API"};thread.Start();}
        static string Dispatch(string line) {
            var r=Json.Read<Request>(line);if(r==null)throw new ArgumentException("请求不能为空");
            if(r.op=="ping")return "{\"version\":1}";
            if(r.op=="prepareShutdown" || r.op=="shutdown"){
                if(String.IsNullOrWhiteSpace(r.id))throw new ArgumentException("缺少 id");
                if(r.op=="shutdown"&&String.IsNullOrWhiteSpace(r.target))throw new ArgumentException("需要 prepareShutdown 返回的 target");
                return Json.Write(Shutdown.Run(r.id,r.op=="shutdown"?r.target:null));
            }
            if(r.op!="list"&&r.op!="get"&&r.op!="ports"&&r.op!="snapshot")throw new ArgumentException("未知 op");
            var data=Inventory.ReadLocal();
            if(r.op=="snapshot")return Json.Write(data);
            if(r.op=="get"){
                var item=data.Rows.SingleOrDefault(o=>o.Group==Inventory.Registered&&o.Id==r.id);
                if(item==null)throw new ArgumentException("没有这项登记");return Json.Write(item);
            }
            if(r.port<0||r.port>65535)throw new ArgumentException("port 必须在 1–65535 之间");
            data.Rows.RemoveAll(x=>r.op=="list"?x.Group!=Inventory.Registered:x.Group!=Inventory.Ports||r.port>0&&x.Port!=r.port);
            return Json.Write(data);
        }
        static string ReadRequest(Stream s) {
            using(var b=new MemoryStream()){byte[] part=new byte[512];var deadline=DateTime.UtcNow.AddSeconds(5);
                while(b.Length<=8192){var read=s.ReadAsync(part,0,part.Length);int left=(int)(deadline-DateTime.UtcNow).TotalMilliseconds;
                    if(left<=0||!read.Wait(left))throw new IOException("请求超时");int n=read.Result;if(n==0)throw new IOException("请求不完整");
                    int end=Array.IndexOf(part,(byte)10,0,n);b.Write(part,0,end<0?n:end);
                    if(b.Length>8192)break;if(end>=0)return Encoding.UTF8.GetString(b.ToArray());}
                throw new ArgumentException("请求超过 8 KiB");}
        }
        void Serve(){
            string name="PortTray.v1."+WindowsIdentity.GetCurrent().User.Value+"."+System.Diagnostics.Process.GetCurrentProcess().SessionId;
            while(!closed){
                try{
                    using(var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous|(PipeOptions)0x20000000)){ // PipeOptions.CurrentUserOnly on PowerShell 7's .NET
                        lock(sync){if(closed)return;listener=pipe;}
                        pipe.WaitForConnection();string response;
                        try{string line=ReadRequest(pipe);var computer=new StringBuilder(256);
                            // Windows returns ERROR_PIPE_LOCAL (229) for a local client.
                            if(GetNamedPipeClientComputerName(pipe.SafePipeHandle,computer,256)||Marshal.GetLastWin32Error()!=229)throw new UnauthorizedAccessException("仅允许本机客户端");
                            response="{\"ok\":true,\"data\":"+Dispatch(line)+"}";
                        }catch(Exception e){response="{\"ok\":false,\"error\":"+Json.Write(e.GetBaseException().Message)+"}";}
                        var bytes=Encoding.UTF8.GetBytes(response+"\n");pipe.WriteAsync(bytes,0,bytes.Length).Wait(5000);
                    }
                }catch(ObjectDisposedException){if(closed)return;}
                catch(IOException){if(closed)return;Thread.Sleep(100);}
                finally{lock(sync){listener=null;}}
            }
        }
        public void Dispose(){lock(sync){closed=true;if(listener!=null)listener.Dispose();}}
    }
}
