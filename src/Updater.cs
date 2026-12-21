using System;
using System.Threading.Tasks;

namespace Playtick {
    sealed class Updater {
        readonly Tray app;
        Release release;
        byte[] pending;
        string status="idle";
        long nextCheck=Tracker.Now+20, nextAttempt;
        public Updater(Tray app) {this.app=app;}
        public object Snapshot {
            get {
                return new {version=Release.Current.ToString(3),latest=release==null?null:release.Version.ToString(3),status};
            }
        }
        void Show(string value) {
            status=value;
            if (app.window!=null) app.window.UpdateStatus();
        }
        public void FailedRestart() {Show("failed");}
        public void Tick(long now) {
            if (status=="waiting" && now>=nextAttempt) {
                nextAttempt=now+3;
                if (app.CanUpdate()) Install();
            }
#if !TEST
            else if (now>=nextCheck && (status=="idle" || status=="current" || status=="unreachable" || status=="available")) {
                Command("check");
            }
#endif
        }
        public async void Command(string key) {
            if (status=="checking" || status=="downloading" || status=="installing") return;
            if (status=="waiting") {
                if (key=="cancel") {
                    pending=null;
                    Show("available");
                }
                return;
            }
            if (key=="check") {
                nextCheck=Tracker.Now+86400;
                Show("checking");
                try {
                    var found=await Task.Run(()=>Release.Latest());
                    if (app.Quitting) return;
                    release=found;
                    Show(found==null?"current":"available");
                } catch {
                    if (app.Quitting) return;
                    nextCheck=Tracker.Now+3600;
                    Show(release==null?"unreachable":"available");
                }
            } else if (key=="install" && release!=null) {
                Show("downloading");
                try {
                    var bytes=await Task.Run(()=>release.Download());
                    if (app.Quitting) return;
                    pending=bytes;
                    if (app.CanUpdate()) Install();
                    else Show("waiting");
                } catch {
                    pending=null;
                    if (!app.Quitting) Show("retry");
                }
            }
        }
        void Install() {
            Show("installing");
            try {
                app.SaveBeforeUpdate();
                UpdateInstaller.Prepare(release,pending,app.window==null);
            } catch {
                pending=null;
                Show("blocked");
                return;
            }
            app.Stop();
        }
    }
}
