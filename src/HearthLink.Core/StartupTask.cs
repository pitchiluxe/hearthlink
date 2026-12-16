using System.Security;

namespace HearthLink.Core;

/// <summary>
/// The Task Scheduler entry that starts HearthLink with administrator rights after sign-in. Windows skips programs that need
/// elevation in the Run key, and a task set to the highest run level starts them without a UAC prompt.
/// </summary>
public static class StartupTask
{
    public const string Name="HearthLink (administrator)";

    /// <summary>Task XML for the user <paramref name="userSid"/> only: their own sign-in starts it, in their own session, never on another account.</summary>
    public static string Xml(string executable,string userSid)
    {
        string exe=SecurityElement.Escape(executable),user=SecurityElement.Escape(userSid);
        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>Starts HearthLink with administrator rights after you sign in, so it can control administrator windows during remote sessions.</Description></RegistrationInfo>
  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId></LogonTrigger></Triggers>
  <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context="Author"><Exec><Command>{exe}</Command><Arguments>--startup</Arguments></Exec></Actions>
</Task>
""";
    }
}
