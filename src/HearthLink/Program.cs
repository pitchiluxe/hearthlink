using System.Security.AccessControl;
using System.Security.Principal;

namespace HearthLink;
internal static class Program
{
    [STAThread] static void Main(string[] args)
    {
        var user=WindowsIdentity.GetCurrent().User!;
        string instance="Local\\HearthLink-"+user.Value;
        // Opened by this user at either rights level: an administrator copy's default security would lock a normal copy out,
        // and a second launch could then neither find nor wake the first.
        var eventRules=new EventWaitHandleSecurity(); eventRules.AddAccessRule(new(user,EventWaitHandleRights.FullControl,AccessControlType.Allow));
        var mutexRules=new MutexSecurity(); mutexRules.AddAccessRule(new(user,MutexRights.FullControl,AccessControlType.Allow));
        using var activate=EventWaitHandleAcl.Create(false,EventResetMode.AutoReset,instance+"-activate",out _,eventRules);
        using var single=MutexAcl.Create(true,instance,out bool first,mutexRules);
        // A restart as administrator waits for the copy that launched it to close.
        if(!first && args.Contains(AdminMode.WaitForInstance))
        {
            try {first=single.WaitOne(TimeSpan.FromSeconds(30));}
            catch(AbandonedMutexException) {first=true;}
        }
        if(!first) {if(!args.Contains("--startup")) activate.Set(); return;}
        ApplicationConfiguration.Initialize();
        bool owned=true;
        try
        {
            var profile=new IdentityStore();
            bool startWithWindows,elevated;
            try
            {
                if(args.Contains(AdminMode.TurnOn) && InputGuard.Elevated && !profile.Config.RunElevated)
                {
                    profile.Config.RunElevated=true; profile.Save(); profile.Audit(profile.Fingerprint,"run-as-administrator-on");
                }
                startWithWindows=profile.Config.StartWithWindows; elevated=profile.Config.RunElevated;
            }
            finally {profile.Certificate.Dispose();}
            // Administrator mode, started without administrator rights (a shortcut, an update): ask Windows once, or carry on without.
            if(elevated && !InputGuard.Elevated && !args.Contains(AdminMode.NoElevate) && InputGuard.CanElevate)
            {
                single.ReleaseMutex(); owned=false;
                if(AdminMode.Restart(args.Where(a=>a!=AdminMode.TurnOn).Append(AdminMode.WaitForInstance).Distinct())) return;
                try {owned=single.WaitOne(TimeSpan.FromSeconds(5));} catch(AbandonedMutexException) {owned=true;}
                if(!owned) return;
                AdminMode.Declined=true;
            }
            try {WindowsStartup.RunKey(startWithWindows && !elevated);}
            catch(Exception e) when(e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {MessageBox.Show("Could not update Windows startup. Check Settings → General and your Windows startup permissions.","HearthLink");}
            // As administrator, Task Scheduler holds the startup entry; updating it is slow, so it happens off the start path.
            if(InputGuard.Elevated) _=Task.Run(()=> {try {WindowsStartup.ElevatedTask(startWithWindows && elevated);} catch(Exception e) when(e is UnauthorizedAccessException or IOException or System.Security.SecurityException or System.ComponentModel.Win32Exception) { }});
            var window=new MainWindow();
            if(args.Contains("--startup")) window.WindowState=FormWindowState.Minimized;
            using var activationTimer=new System.Windows.Forms.Timer {Interval=400};
            activationTimer.Tick+=(_,_)=>
            {
                if(activate.WaitOne(0)) {window.Show(); window.WindowState=FormWindowState.Normal; window.Activate();}
            };
            activationTimer.Start();
            Application.Run(window);
        }
        catch(Exception e) { MessageBox.Show("HearthLink could not start: "+e.Message,"HearthLink"); }
        // Let go at once, so a restart as administrator does not have to wait for this process to end.
        finally {if(owned) {try {single.ReleaseMutex();} catch(ApplicationException) { }}}
    }
}
