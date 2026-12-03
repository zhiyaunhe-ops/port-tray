using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PortTray {
    internal static class Dpi {
        [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")]internal static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")]static extern uint GetDpiForSystem();
        [DllImport("user32.dll")]static extern int GetSystemMetricsForDpi(int metric,uint dpi);
        internal static void Initialize() {
            var method=typeof(Application).GetMethod("SetHighDpiMode");
            if(method!=null){var mode=Enum.Parse(method.GetParameters()[0].ParameterType,"PerMonitorV2");method.Invoke(null,new[]{mode});}
            // A host can already have an HWND. Set awareness for the STA that owns our windows.
            if(SetThreadDpiAwarenessContext(new IntPtr(-4))==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        internal static Size SmallIcon(){uint dpi=GetDpiForSystem();return new Size(GetSystemMetricsForDpi(49,dpi),GetSystemMetricsForDpi(50,dpi));}
    }
}
