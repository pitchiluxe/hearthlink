namespace HearthLink.Core;
/// <summary>
/// What a copy does when the destination already has a file of the same name. The numbers travel in a "put" request's
/// Value: 0 is what every HearthLink before 0.6.7 did (replace), so an older controller keeps its old behaviour.
/// </summary>
public enum FileConflict { Replace=0, Skip=1, KeepBoth=2, Ask=3 }
/// <summary>One same-named file found during a copy, for the user to decide on.</summary>
/// <param name="OnOtherPc">True when the existing file is on the other PC (sending), false when it is on this PC (getting).</param>
/// <param name="IncomingSize">Size of the file being copied, or -1 when not known.</param>
public sealed record ConflictQuestion(string Name,long ExistingSize,long IncomingSize,bool OnOtherPc);
/// <summary>The user's decision; <paramref name="All"/> applies it to every later conflict in the same transfer.</summary>
public readonly record struct ConflictAnswer(FileConflict Choice,bool All);
public static class FileConflicts
{
    /// <summary>Advertised by a host (in its "ready" Commands) that honours the choice for files it receives.</summary>
    public const string Capability="file-conflicts";
    /// <summary>Settings choices, in the order shown.</summary>
    public static readonly FileConflict[] Choices=[FileConflict.Ask,FileConflict.KeepBoth,FileConflict.Skip,FileConflict.Replace];
    public static string Label(FileConflict choice)=>choice switch
    {
        FileConflict.Ask=>"Ask me each time",
        FileConflict.KeepBoth=>"Keep both (save the new copy with a number)",
        FileConflict.Skip=>"Skip it (keep the existing file)",
        _=>"Replace the existing file",
    };
    /// <summary>A choice that settles a conflict by itself; <see cref="FileConflict.Ask"/> does not.</summary>
    public static bool Decided(int value)=>value is (int)FileConflict.Replace or (int)FileConflict.Skip or (int)FileConflict.KeepBoth;
    /// <summary>
    /// <paramref name="path"/> if nothing is there, otherwise the first free "name (2).ext", "name (3).ext"… in the same folder,
    /// as Windows names copies.
    /// </summary>
    public static string FreeName(string path,Func<string,bool>? taken=null)
    {
        taken??=p=>File.Exists(p) || Directory.Exists(p);
        if(!taken(path)) return path;
        string folder=Path.GetDirectoryName(path)??"", stem=Path.GetFileNameWithoutExtension(path), extension=Path.GetExtension(path);
        for(int n=2;n<10000;n++)
        {
            string candidate=Path.Combine(folder,$"{stem} ({n}){extension}");
            if(!taken(candidate)) return candidate;
        }
        throw new IOException("Too many copies of "+Path.GetFileName(path)+" already exist there.");
    }
}
