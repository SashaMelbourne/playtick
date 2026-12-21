using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace Playtick {
    // All staged files are siblings on the installation volume, never in the
    // profile directory. The old executable runs a short-lived second copy
    // so that the file lock has been released before the atomic replacement.
    static class UpdateInstaller {
        const string Prefix=".playtick-update-";
        const string Incoming="next.bin",Backup="previous.bin";
        static string Hash(string path) {
            using (var stream=File.OpenRead(path)) return Release.Hash(stream);
        }
        internal static bool ValidFolder(string dir) {
            Guid id;
            string name=Path.GetFileName(dir);
            return name.StartsWith(Prefix,StringComparison.Ordinal) &&
                Guid.TryParseExact(name.Substring(Prefix.Length),"N",out id) &&
                Directory.Exists(dir) && (File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0;
        }
        internal static void Cleanup(string directory,string exeName) {
            try {
                if (!ValidFolder(directory)) return;
                foreach (string file in new[]{Incoming,Backup,exeName})
                    File.Delete(Path.Combine(directory,file));
                Directory.Delete(directory,false);
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
        public static void CleanupAfterRestart(string[] args) {
            int i=Array.IndexOf(args,"--cleanup-update");
            Guid id;
            if (i<0 || i+1>=args.Length || !Guid.TryParseExact(args[i+1],"N",out id)) return;
            string target=Application.ExecutablePath;
            string dir=Path.Combine(Path.GetDirectoryName(target),Prefix+id.ToString("N"));
            ThreadPool.QueueUserWorkItem(_=>{
                Thread.Sleep(6500);
                Cleanup(dir,Path.GetFileName(target));
            });
        }
        static Process Start(string path,string args) {
            return Process.Start(new ProcessStartInfo(path,args) {
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(path)
            });
        }
        public static void Prepare(Release release,byte[] archive,bool hidden) {
            string target=Application.ExecutablePath, name=Path.GetFileName(target);
            string dir=Path.Combine(Path.GetDirectoryName(target),Prefix+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try {
                string incoming=Path.Combine(dir,Incoming),helper=Path.Combine(dir,name);
                release.Extract(archive,incoming);
                File.Copy(target,helper);
                string args="--apply-update "+Process.GetCurrentProcess().Id+" "+Hash(incoming)+" "+(hidden?"tray":"open");
                using (var child=Start(helper,args)) {
                    if (child==null) throw new IOException();
                }
            } catch {
                Cleanup(dir,name);
                throw;
            }
        }
        // A terminated process (or an on-access scanner) may still briefly
        // hold the image open after WaitForExit. Retry only sharing errors.
        static void Swap(string right,string target,string backup) {
            for (int attempt=0;;attempt++) {
                try {File.Replace(right,target,backup);return;}
                catch (IOException ex) {
                    int win32=ex.HResult & 0xffff;
                    if ((win32!=32 && win32!=33 && win32!=1224) || attempt>=24 || !File.Exists(right)) throw;
                }
                Thread.Sleep(Math.Min(300,50+attempt*50));
            }
        }
        internal static void Replace(string incoming,string target,string backup,Func<bool> launch) {
            Swap(incoming,target,backup);
            try {
                if (!launch()) throw new IOException();
            } catch {
                Swap(backup,target,null);
                throw;
            }
        }
        public static void Apply(string[] args) {
            string helper=Application.ExecutablePath,dir=Path.GetDirectoryName(helper);
            int pid;
            if (args.Length!=4 || !Int32.TryParse(args[1],out pid) || !ValidFolder(dir)) return;
            string target=Path.Combine(Path.GetDirectoryName(dir),Path.GetFileName(helper));
            string incoming=Path.Combine(dir,Incoming),backup=Path.Combine(dir,Backup);
            string restart=(args[3]=="tray"?"--tray ":"")+"--cleanup-update "+Path.GetFileName(dir).Substring(Prefix.Length);
            try {
                using (var parent=Process.GetProcessById(pid)) {
                    if (!String.Equals(parent.MainModule.FileName,target,StringComparison.OrdinalIgnoreCase) ||
                        !parent.WaitForExit(30000)) return;
                }
            } catch (ArgumentException) { /* Already closed normally. */ }
              catch (InvalidOperationException) { /* Exited during lookup. */ }
            try {
                if (Hash(helper)!=Hash(target) || Hash(incoming)!=args[2]) throw new InvalidDataException();
                var identity=AssemblyName.GetAssemblyName(incoming);
                if (identity.Name!="Playtick" || identity.Version<=Release.Current) throw new InvalidDataException();
                Replace(incoming,target,backup,delegate {
                    using (var child=Start(target,restart))
                        return child!=null && (!child.WaitForExit(5000) || child.ExitCode==0);
                });
            } catch {
                // Never start content that changed underneath the running app.
                if (File.Exists(target) && Hash(target)==Hash(helper)) {
                    using (Start(target,restart+" --update-failed")) {}
                } else throw;
            }
        }
    }
}
