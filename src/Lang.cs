using System;
using System.IO;

namespace Playtick {
    // Language belongs to the Windows user, even when Steam changes profiles.
    static class Lang {
        static string FileName {get{return Path.Combine(Program.Home,"language.txt");}}
        public static bool English {get; private set;}
        public static string Code {get{return English?"en":"ru";}}
        public static string T(string ru,string en) {return English?en:ru;}

        public static void Load() {
            English=false;
            try {English=File.Exists(FileName) && File.ReadAllText(FileName).Trim()=="en";}
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
        }
        public static void Set(string code) {
            if ((code!="en" && code!="ru") || Code==code) return;
            Directory.CreateDirectory(Program.Home);
            string path=FileName,temp=path+".tmp";
            File.WriteAllText(temp,code);
            if (File.Exists(path)) File.Replace(temp,path,null);
            else File.Move(temp,path);
            English=code=="en";
        }
    }
}
