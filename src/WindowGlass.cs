using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Playtick {
    static class WindowGlass {
        const int DWMWA_USE_IMMERSIVE_DARK_MODE=20, DWMWA_WINDOW_CORNER_PREFERENCE=33;
        const int DWMWA_BORDER_COLOR=34, DWMWA_COLOR_NONE=-2, DWMWA_SYSTEMBACKDROP_TYPE=38;
        const int WCA_ACCENT_POLICY=19, ACCENT_ENABLE_ACRYLICBLURBEHIND=4;
        [StructLayout(LayoutKind.Sequential)]
        struct Margins { public int left, right, top, bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct Accent { public int state, flags; public uint color; public int animation; }
        [StructLayout(LayoutKind.Sequential)]
        struct Attribute { public int key; public IntPtr data; public UIntPtr size; }

        [DllImport("dwmapi.dll")]
        static extern int DwmExtendFrameIntoClientArea(IntPtr h,ref Margins margins);
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr h,int attribute,ref int value,int size);
        [DllImport("dwmapi.dll")]
        static extern int DwmGetColorizationColor(out uint color,out bool opaque);
        [DllImport("user32.dll")]
        static extern bool SetWindowCompositionAttribute(IntPtr h,ref Attribute attribute);

        static bool Set(IntPtr h,int key,int value) {
            return DwmSetWindowAttribute(h,key,ref value,4)==0;
        }
        public static void RemoveFrame(IntPtr h) {
            Set(h,DWMWA_WINDOW_CORNER_PREFERENCE,1); // The overlay supplies its own alpha mask.
            Set(h,DWMWA_BORDER_COLOR,DWMWA_COLOR_NONE);
        }
        static bool Acrylic(IntPtr h,uint tint) {
            // The desktop backdrop fades to solid grey on deactivation. A tinted
            // accent policy keeps the material on the window across focus changes.
            int size=Marshal.SizeOf(typeof(Accent));
            var attr=new Attribute {key=WCA_ACCENT_POLICY,data=Marshal.AllocHGlobal(size),size=(UIntPtr)size};
            try {
                var accent=new Accent {state=tint==0?0:ACCENT_ENABLE_ACRYLICBLURBEHIND,color=tint};
                Marshal.StructureToPtr(accent,attr.data,false);
                return SetWindowCompositionAttribute(h,ref attr);
            } catch (EntryPointNotFoundException) {return false;}
            finally {Marshal.FreeHGlobal(attr.data);}
        }
        public static bool Apply(IntPtr h, out Color tint,byte opacity=0x98) {
            uint raw;
            bool opaque;
            var accent=DwmGetColorizationColor(out raw,out opaque)==0?Color.FromArgb((int)raw):Color.DarkSlateGray;
            tint=Color.FromArgb(8+accent.R/8,9+accent.G/8,13+accent.B/8);
            Set(h,DWMWA_USE_IMMERSIVE_DARK_MODE,1);
            Set(h,DWMWA_WINDOW_CORNER_PREFERENCE,2);
            Set(h,DWMWA_BORDER_COLOR,DWMWA_COLOR_NONE);
            const string key=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            bool enabled=!SystemInformation.HighContrast && Convert.ToInt32(Registry.GetValue(key,"EnableTransparency",1))!=0;
            if (!enabled) {
                Acrylic(h,0);
                Set(h,DWMWA_SYSTEMBACKDROP_TYPE,1);
                return false;
            }
            var margins=new Margins {left=-1,right=-1,top=-1,bottom=-1};
            if (DwmExtendFrameIntoClientArea(h,ref margins)!=0) return false;
            // Windows reports ARGB, the composition policy takes ABGR.
            uint abgr=((uint)opacity<<24) | ((uint)tint.B<<16) | ((uint)tint.G<<8) | tint.R;
            return Acrylic(h,abgr) || Set(h,DWMWA_SYSTEMBACKDROP_TYPE,3);
        }
    }
}
