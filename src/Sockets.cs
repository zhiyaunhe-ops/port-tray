using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

namespace PortTray {
    [DataContract] internal sealed class SocketRow {
        [DataMember] public string Protocol, Local, Remote, State;
        [DataMember] public int Port, RemotePort, Pid;
        public bool Connection { get { return Protocol == "TCP" && State != "监听"; } }
        public static string Address(string ip, int port) {
            return (ip.Contains(":") ? "[" + ip + "]" : ip) + ":" + port;
        }
    }

    internal static class Sockets {
        [DllImport("iphlpapi.dll")] static extern int GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int kind, int reserved);
        [DllImport("iphlpapi.dll")] static extern int GetExtendedUdpTable(IntPtr table, ref int size, bool order, int af, int kind, int reserved);
        static readonly string[] States = { "未知", "已关闭", "监听", "SYN-SENT", "SYN-RECEIVED", "已连接", "FIN-WAIT-1", "FIN-WAIT-2", "CLOSE-WAIT", "CLOSING", "LAST-ACK", "TIME-WAIT", "DELETE-TCB" };
        static int Port(byte[] b, int i) { return b[i] * 256 + b[i+1]; }
        static string Ip(byte[] b, int i, bool v6) {
            byte[] a = new byte[v6 ? 16 : 4]; Array.Copy(b, i, a, 0, a.Length);
            return (v6 ? new IPAddress(a, BitConverter.ToUInt32(b, i+16)) : new IPAddress(a)).ToString();
        }
        public static List<SocketRow> Read(List<string> warnings) {
            var rows = new List<SocketRow>();
            foreach (bool tcp in new[]{true,false}) foreach (bool v6 in new[]{false,true}) {
                string proto = tcp ? "TCP" : "UDP";
                try { ReadTable(rows, tcp, v6); }
                catch (Win32Exception e) { warnings.Add(proto + (v6 ? " IPv6" : " IPv4") + "：" + e.Message); }
            }
            return rows;
        }
        static void ReadTable(List<SocketRow> rows, bool tcp, bool v6) {
            int size = 0, af = v6 ? 23 : 2;
            for (int attempt=0; attempt<5; attempt++) {
                IntPtr ptr = size == 0 ? IntPtr.Zero : Marshal.AllocHGlobal(size);
                try {
                    int err = tcp ? GetExtendedTcpTable(ptr, ref size, false, af, 5, 0) : GetExtendedUdpTable(ptr, ref size, false, af, 1, 0);
                    if (err == 122) continue;
                    if (err != 0) throw new Win32Exception(err);
                    int count = Marshal.ReadInt32(ptr), stride = v6 ? (tcp ? 56 : 28) : (tcp ? 24 : 12);
                    var data = new byte[count*stride]; Marshal.Copy(IntPtr.Add(ptr,4),data,0,data.Length);
                    for (int i=0; i<data.Length; i+=stride) {
                        int ai = i + (!v6 && tcp ? 4 : 0), pi = ai + (v6 ? 20 : 4);
                        var r = new SocketRow { Protocol=tcp?"TCP":"UDP", Local=Ip(data,ai,v6), Port=Port(data,pi), Pid=BitConverter.ToInt32(data,i+stride-4), State="已绑定" };
                        if (tcp) {
                            int st = BitConverter.ToInt32(data, i + (v6 ? 48 : 0));
                            r.State = st >= 0 && st < States.Length ? States[st] : st.ToString();
                            if (r.Connection) { r.Remote=Ip(data, pi+4,v6); r.RemotePort=Port(data, pi+(v6 ? 24 : 8)); }
                        }
                        rows.Add(r);
                    }
                    return;
                } finally { if (ptr != IntPtr.Zero) Marshal.FreeHGlobal(ptr); }
            }
            throw new Win32Exception(122);
        }
    }
}
