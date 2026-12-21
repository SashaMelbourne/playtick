using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Playtick {
    // Galaxy can cache totals from linked stores. Keep the platform on each
    // release: steam_730 is a second report of Steam time, not extra GOG play.
    static class Galaxy {
        public static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            @"GOG.com\Galaxy\storage\galaxy-2.0.db");
        const string Library="winsqlite3.dll";
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] file,out IntPtr db,int flags,IntPtr vfs);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int length,out IntPtr stmt,IntPtr tail);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int col);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern long sqlite3_column_int64(IntPtr stmt,int col);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
        static string Text(IntPtr stmt,int col) {
            return Marshal.PtrToStringUni(sqlite3_column_text16(stmt,col))??"";
        }
        static string Platform(string value) {
            switch (value) {
                case "xboxone":case "xboxog":case "winstore":return "xbox";
                case "battlenet":return "bnet";
                case "origin":return "ea";
                case "ubisoft":case "uplay":return "ubi";
                default:return Played.Platforms.Contains(value)?value:null;
            }
        }
        static string Title(string value,string field) {
            value=value.Trim();
            try {
                if (value.StartsWith("{")) {
                    var fields=Store.Json.Deserialize<Dictionary<string,object>>(value);
                    object title;
                    if (fields.TryGetValue(field,out title) || fields.TryGetValue("title",out title)) return title as string;
                    return null;
                }
                return value.StartsWith("\"")?Store.Json.Deserialize<string>(value):value;
            } catch (Exception) {return null;}
        }
        public static List<Played> Read(string path) {
            if (!File.Exists(path)) return null;
            const string query=@"SELECT g.releaseKey,g.minutesInGame,p.value,t.type
                FROM GameTimes g JOIN GamePieces p ON p.releaseKey=g.releaseKey
                JOIN GamePieceTypes t ON t.id=p.gamePieceTypeId
                WHERE g.minutesInGame>0 AND t.type IN ('originalTitle','title')
                ORDER BY CASE t.type WHEN 'originalTitle' THEN 0 ELSE 1 END";
            IntPtr db=IntPtr.Zero,statement=IntPtr.Zero;
            try {
                const int readOnly=1;
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"),out db,readOnly,IntPtr.Zero)!=0 ||
                    sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(query+"\0"),-1,out statement,IntPtr.Zero)!=0)
                    throw new InvalidDataException();
                var releases=new Dictionary<string,Played>();
                int code;
                while ((code=sqlite3_step(statement))==100) {
                    string key=Text(statement,0);
                    int sep=key.IndexOf('_');
                    if (sep<=0 || sep==key.Length-1) continue;
                    string platform=Platform(key.Substring(0,sep).ToLowerInvariant());
                    long minutes=sqlite3_column_int64(statement,1);
                    if (platform==null || minutes<=0 || minutes>UInt32.MaxValue) continue;
                    Played old;
                    if (releases.TryGetValue(key,out old)) {
                        old.seconds=Math.Max(old.seconds,minutes*60);
                        continue;
                    }
                    string title=Title(Text(statement,2),Text(statement,3));
                    if (String.IsNullOrWhiteSpace(title)) continue;
                    string app=key.Substring(sep+1);
                    if (platform=="steam" && Steam.IsSoftware(app)) continue;
                    releases[key]=new Played {name=title,source="galaxy:"+platform,seconds=minutes*60,
                        steamId=platform=="steam" && Regex.IsMatch(app,@"^\d+$") ? "s"+app : null};
                }
                if (code!=101) throw new InvalidDataException();
                return releases.Values.OrderByDescending(g=>g.steamId!=null).ToList();
            } finally {
                if (statement!=IntPtr.Zero) sqlite3_finalize(statement);
                if (db!=IntPtr.Zero) sqlite3_close(db);
            }
        }
    }
}
