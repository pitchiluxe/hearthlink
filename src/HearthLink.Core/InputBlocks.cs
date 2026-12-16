namespace HearthLink.Core;

/// <summary>Why Windows on the host dropped the controller's input.</summary>
public enum InputBlock { None=0, Administrator=1, Protected=2 }

/// <summary>
/// The host tells the controller when Windows silently refuses its clicks and typing. SendInput reports no error when User
/// Interface Privilege Isolation drops input aimed at an administrator window, so without this the session just looks broken.
/// </summary>
public static class InputBlocks
{
    /// <summary>Sent by the controller in its session request, so the host only sends notices a viewer can read.</summary>
    public const string Capability="input-blocked";
    public const string Kind="input-blocked";
    public const int MaxTitle=60;

    /// <summary>Presses, key downs and wheel turns are the input a person notices being ignored; moves never are.</summary>
    public static bool Checks(Packet p)=>p.Kind switch {"button" or "key"=>p.Down,"wheel" or "hwheel"=>true,_=>false};

    /// <summary>A window title from the other PC, safe to show: no control or format characters, at most <see cref="MaxTitle"/> characters.</summary>
    public static string? Title(string? title)
    {
        string kept=PeerName.Clean(title);
        if(kept.Length>MaxTitle) kept=kept[..(char.IsHighSurrogate(kept[MaxTitle-1])?MaxTitle-1:MaxTitle)].TrimEnd()+"…";
        return kept.Length==0?null:kept;
    }

    /// <summary>What the controller shows. <paramref name="hostElevated"/>: the host already runs as administrator, so that setting would not help.</summary>
    public static string Message(InputBlock block,string? window,bool hostElevated)=>block switch
    {
        InputBlock.Administrator=>(Title(window) is {} name?$"“{name}” on the other PC":"A window on the other PC")+" runs as administrator, so Windows blocks HearthLink's clicks and typing in it. "+
            (hostElevated?"Someone at that PC needs to use it.":"On that PC, turn on Access & security → Run HearthLink as administrator, or use a different window."),
        InputBlock.Protected=>"The other PC is showing the lock screen or a Windows security prompt (UAC). Windows only lets someone at that PC answer it.",
        _=>""
    };
}

/// <summary>Spaces notices out: a new reason is reported at once, the same one again only after <see cref="QuietMilliseconds"/>.</summary>
public sealed class BlockNotices
{
    public const long QuietMilliseconds=4000;
    InputBlock last;
    long lastAt;
    public bool ShouldSend(InputBlock block,long nowMilliseconds)
    {
        if(block==InputBlock.None) return false;
        if(block==last && nowMilliseconds-lastAt<QuietMilliseconds) return false;
        last=block; lastAt=nowMilliseconds; return true;
    }
}
