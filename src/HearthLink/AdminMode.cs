using System.ComponentModel;
using System.Diagnostics;

namespace HearthLink;

/// <summary>Restarting HearthLink with administrator rights, so a host can control administrator windows.</summary>
public static class AdminMode
{
    public const string TurnOn="--admin-on", WaitForInstance="--wait-for-instance", NoElevate="--no-elevate";
    /// <summary>Administrator mode is on, but Windows' permission was not given at this start, so HearthLink runs without it.</summary>
    public static bool Declined {get;set;}
    /// <summary>Starts HearthLink as administrator. False when the person said No to the UAC prompt.</summary>
    public static bool Restart(IEnumerable<string> arguments)
    {
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"HearthLink.exe")) {UseShellExecute=true,Verb="runas"};
        foreach(string argument in arguments) start.ArgumentList.Add(argument);
        try {using var process=Process.Start(start); return process!=null;}
        catch(Win32Exception e) when(e.NativeErrorCode==1223) {return false;} // ERROR_CANCELLED: No on the UAC prompt.
    }
}

public sealed partial class MainWindow
{
    readonly CheckBox runElevated=new() {Name="RunElevated",Text="Run HearthLink as administrator, so remote control works in administrator windows",AutoSize=false,AutoCheck=false};
    readonly Label runElevatedNote=Note("");

    void RefreshAdminMode()
    {
        bool on=identity.Config.RunElevated;
        runElevated.Checked=on;
        runElevatedNote.Text=on && InputGuard.Elevated?"Running as administrator. After sign-in it starts through Task Scheduler. Lock screens and UAC prompts still need someone at this PC."
            :on?"On, but running without administrator rights: Windows' permission was not given when HearthLink started. Restart HearthLink to try again."
            :"Windows asks for permission once. Lock screens and UAC prompts still need someone at this PC.";
    }
    /// <summary>
    /// Turns administrator mode on or off. Turning it on restarts HearthLink behind a UAC prompt, which the other PC cannot answer
    /// (it appears on the secure desktop), so only the person at this PC can grant it.
    /// </summary>
    public async Task ChangeAdminMode(bool on)
    {
        if(on==identity.Config.RunElevated) {RefreshAdminMode(); return;}
        if(on && !InputGuard.Elevated)
        {
            if(!InputGuard.CanElevate)
            {
                MessageBox.Show(this,"This Windows account is not an administrator. Running HearthLink as administrator would need another account's password, and HearthLink would then run as that account instead of yours.","HearthLink • run as administrator",MessageBoxButtons.OK,MessageBoxIcon.Information);
                RefreshAdminMode(); return;
            }
            string sessions=incoming!=null || OwnedForms.OfType<Viewer>().Any()?"\n\nRemote sessions end now. The other PC can reconnect once HearthLink is back.":"";
            if(MessageBox.Show(this,"HearthLink restarts with administrator rights. Windows asks for permission next."+sessions,"HearthLink • run as administrator",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK) {RefreshAdminMode(); return;}
            if(!AdminMode.Restart([AdminMode.TurnOn,AdminMode.WaitForInstance]))
            {
                MessageBox.Show(this,"Windows did not give permission, so nothing changed.","HearthLink • run as administrator",MessageBoxButtons.OK,MessageBoxIcon.Information);
                RefreshAdminMode(); return;
            }
            // The new copy waits for this one to let go of the single-instance lock, then takes over hosting.
            Application.Exit(); return;
        }
        runElevated.Enabled=false;
        bool start=identity.Config.StartWithWindows;
        try
        {
            await Task.Run(()=>WindowsStartup.Apply(start,on));
            identity.Config.RunElevated=on; identity.Save();
            identity.Audit(identity.Fingerprint,on?"run-as-administrator-on":"run-as-administrator-off");
            if(!on && InputGuard.Elevated) MessageBox.Show(this,"Turned off. HearthLink keeps administrator rights until it next starts.","HearthLink • run as administrator",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException or Win32Exception)
        {
            try {await Task.Run(()=>WindowsStartup.Apply(start,identity.Config.RunElevated));} catch { }
            MessageBox.Show(this,"Could not change Windows startup for administrator mode. Nothing changed.\n\n"+e.Message,"HearthLink • run as administrator",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        finally {if(!runElevated.IsDisposed) {runElevated.Enabled=true; RefreshAdminMode();}}
    }
}
