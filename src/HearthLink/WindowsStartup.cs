using System.Diagnostics;
using HearthLink.Core;
using Microsoft.Win32;

namespace HearthLink;
public static class WindowsStartup
{
    public static void Apply(RegistryKey key,bool enabled,string executable)
    {
        if(enabled) key.SetValue("HearthLink","\""+executable+"\" --startup",RegistryValueKind.String);
        else key.DeleteValue("HearthLink",false);
    }
    static string Executable=>Path.Combine(AppContext.BaseDirectory,"HearthLink.exe");
    /// <summary>
    /// Starts HearthLink after sign-in. As administrator it goes through a scheduled task instead of the Run key, because Windows
    /// will not elevate programs from the Run key. Only an elevated HearthLink can add or remove that task; a normal one leaves it.
    /// </summary>
    public static void Apply(bool enabled,bool elevated=false)
    {
        RunKey(enabled && !elevated);
        if(InputGuard.Elevated) ElevatedTask(enabled && elevated);
    }
    /// <summary>The Run key entry alone: quick, and allowed without administrator rights.</summary>
    public static void RunKey(bool enabled)
    {
        using var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        Apply(key,enabled,Executable);
    }
    /// <summary>Adds or removes <see cref="StartupTask"/>. Needs administrator rights.</summary>
    public static void ElevatedTask(bool present)
    {
        if(!present) {Schtasks($"/Delete /TN \"{StartupTask.Name}\" /F",false); return;}
        string sid=System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
        string file=Path.Combine(Path.GetTempPath(),"HearthLink-task-"+Guid.NewGuid().ToString("N")+".xml");
        try
        {
            File.WriteAllText(file,StartupTask.Xml(Executable,sid),System.Text.Encoding.Unicode);
            Schtasks($"/Create /TN \"{StartupTask.Name}\" /XML \"{file}\" /F",true);
        }
        finally {try {File.Delete(file);} catch(IOException) { }}
    }
    static void Schtasks(string arguments,bool required)
    {
        using var process=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"schtasks.exe"),arguments)
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}) ?? throw new IOException("Task Scheduler did not start.");
        _=process.StandardOutput.ReadToEndAsync(); string error=process.StandardError.ReadToEnd();
        if(!process.WaitForExit(15000)) {try {process.Kill();} catch(InvalidOperationException) { } throw new IOException("Task Scheduler did not answer.");}
        if(required && process.ExitCode!=0) throw new IOException("Task Scheduler refused the startup task: "+error.Trim());
    }
}
