using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Playtick {
    // Windows' bundled SQLite. Only fixed SELECTs, opened read-only, with
    // short-lived handles so launchers are free to update their caches.
    static class LauncherDb {
        const string Library="winsqlite3.dll";
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] file,out IntPtr db,int flags,IntPtr vfs);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int length,out IntPtr stmt,IntPtr tail);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int col);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern long sqlite3_column_int64(IntPtr stmt,int col);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
        public static string Text(IntPtr stmt,int col) {
            return Marshal.PtrToStringUni(sqlite3_column_text16(stmt,col))??"";
        }
        public static long Number(IntPtr stmt,int col) {return sqlite3_column_int64(stmt,col);}
        public static long Stamp(string path) {
            return Math.Max(File.GetLastWriteTimeUtc(path).Ticks,File.GetLastWriteTimeUtc(path+"-wal").Ticks);
        }
        public static void Read(string path,string query,Action<IntPtr> visit) {
            IntPtr db=IntPtr.Zero,statement=IntPtr.Zero;
            try {
                const int readOnly=1;
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"),out db,readOnly,IntPtr.Zero)!=0 ||
                    sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(query+"\0"),-1,out statement,IntPtr.Zero)!=0)
                    throw new InvalidDataException();
                int code;
                while ((code=sqlite3_step(statement))==100) visit(statement);
                if (code!=101) throw new InvalidDataException();
            } finally {
                if (statement!=IntPtr.Zero) sqlite3_finalize(statement);
                if (db!=IntPtr.Zero) sqlite3_close(db);
            }
        }
    }
}
