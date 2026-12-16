using System.Runtime.InteropServices;
using HearthLink.Core;

namespace HearthLink;

/// <summary>
/// Finds input Windows will drop without saying so: input aimed at a window of a higher integrity level than HearthLink
/// (an app run as administrator), or while the lock screen or a UAC prompt holds the secure desktop.
/// </summary>
public static class InputGuard
{
    const int MediumIntegrity=0x2000, HighIntegrity=0x3000;
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X,Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowTextW(IntPtr window,char[] text,int count);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetUserObjectInformationW(IntPtr handle,int index,char[] info,int length,out int needed);
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,uint id);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool GetTokenInformation(IntPtr token,int kind,IntPtr info,int length,out int needed);
    [DllImport("advapi32.dll")] static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    [DllImport("advapi32.dll")] static extern IntPtr GetSidSubAuthority(IntPtr sid,uint index);

    static readonly Lazy<int> own=new(()=>Integrity(GetCurrentProcess()));
    /// <summary>HearthLink itself runs with administrator rights.</summary>
    public static bool Elevated=>own.Value>=HighIntegrity;
    /// <summary>This account is an administrator held back by UAC, so it can restart HearthLink as administrator without another account's password.</summary>
    public static bool CanElevate
    {
        get
        {
            if(Elevated) return true;
            if(!OpenProcessToken(GetCurrentProcess(),0x0008,out var token)) return false;
            try {return TokenInt(token,18)==3;} finally {CloseHandle(token);} // TokenElevationType: 3 = limited (split) token.
        }
    }

    /// <summary>Why Windows would drop <paramref name="p"/>, and the title of the window it would have gone to.</summary>
    public static (InputBlock Block,string? Window) Check(Packet p)
    {
        if(!InputBlocks.Checks(p)) return (InputBlock.None,null);
        try
        {
            if(!OnUserDesktop()) return (InputBlock.Protected,null);
            // Keys go to the foreground window; presses and wheel turns to the window under the pointer.
            IntPtr window=IntPtr.Zero;
            if(p.Kind=="key") window=GetForegroundWindow();
            else if(GetCursorPos(out var point)) window=WindowFromPoint(point);
            if(window==IntPtr.Zero) return (InputBlock.None,null);
            window=GetAncestor(window,2); // GA_ROOT: the top-level window, whose title the person recognises.
            GetWindowThreadProcessId(window,out uint id);
            if(id==0) return (InputBlock.None,null);
            var process=OpenProcess(0x1000,false,id); // PROCESS_QUERY_LIMITED_INFORMATION works across integrity levels.
            if(process==IntPtr.Zero) return (InputBlock.None,null);
            int level;
            try {level=Integrity(process);} finally {CloseHandle(process);}
            if(level<=Math.Max(own.Value,MediumIntegrity)) return (InputBlock.None,null);
            var text=new char[256]; int length=GetWindowTextW(window,text,text.Length);
            return (InputBlock.Administrator,length>0?new string(text,0,length):null);
        }
        catch(Exception e) when(e is EntryPointNotFoundException or DllNotFoundException) {return (InputBlock.None,null);}
    }
    /// <summary>False while the lock screen or a UAC prompt holds input: HearthLink cannot open that desktop, or it is not "Default".</summary>
    static bool OnUserDesktop()
    {
        var desktop=OpenInputDesktop(0,false,0x0001); // DESKTOP_READOBJECTS
        if(desktop==IntPtr.Zero) return false;
        try
        {
            var name=new char[64];
            if(!GetUserObjectInformationW(desktop,2,name,name.Length*2,out _)) return true; // UOI_NAME; unknown means do not warn.
            return new string(name).TrimEnd('\0').Equals("Default",StringComparison.OrdinalIgnoreCase);
        }
        finally {CloseDesktop(desktop);}
    }
    static int Integrity(IntPtr process)
    {
        if(!OpenProcessToken(process,0x0008,out var token)) return -1; // TOKEN_QUERY
        try
        {
            GetTokenInformation(token,25,IntPtr.Zero,0,out int needed); // TokenIntegrityLevel
            if(needed<=0) return -1;
            var buffer=Marshal.AllocHGlobal(needed);
            try
            {
                if(!GetTokenInformation(token,25,buffer,needed,out _)) return -1;
                var sid=Marshal.ReadIntPtr(buffer);
                int count=Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                return count==0?-1:Marshal.ReadInt32(GetSidSubAuthority(sid,(uint)(count-1)));
            }
            finally {Marshal.FreeHGlobal(buffer);}
        }
        finally {CloseHandle(token);}
    }
    static int TokenInt(IntPtr token,int kind)
    {
        var buffer=Marshal.AllocHGlobal(4);
        try {return GetTokenInformation(token,kind,buffer,4,out _)?Marshal.ReadInt32(buffer):-1;}
        finally {Marshal.FreeHGlobal(buffer);}
    }
}
