using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using HearthLink.Core;

namespace HearthLink;
public static class Desktop
{
    public static byte[] Capture(int monitor)
    {
        var screens=Screen.AllScreens;
        if(monitor<0 || monitor>=screens.Length) throw new InvalidDataException("Display no longer available.");
        var bounds=screens[monitor].Bounds;
        if((long)bounds.Width*bounds.Height>34000000) throw new InvalidDataException("Display exceeds capture limit.");
        using var bitmap=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format24bppRgb);
        using(var g=Graphics.FromImage(bitmap)) g.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size);
        using var output=new MemoryStream();
        var codec=ImageCodecInfo.GetImageEncoders().First(c=>c.FormatID==ImageFormat.Jpeg.Guid);
        using var parameters=new EncoderParameters(1);
        parameters.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,55L);
        bitmap.Save(output,codec,parameters); return output.ToArray();
    }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION data; }
    [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSE mouse; [FieldOffset(0)] public KEY key; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSE { public int x,y; public uint data,flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEY { public ushort vk,scan; public uint flags,time; public UIntPtr extra; }
    [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,INPUT[] inputs,int size);
    static readonly int InputSize=Marshal.SizeOf<INPUT>();
    const uint Move=0x0001, LeftDown=0x0002, LeftUp=0x0004, RightDown=0x0008, RightUp=0x0010, MiddleDown=0x0020, MiddleUp=0x0040,
        ExtraDown=0x0080, ExtraUp=0x0100, Wheel=0x0800, HorizontalWheel=0x1000, VirtualDesk=0x4000, Absolute=0x8000;
    /// <summary>Display bounds, refreshed at most once a second. Asking Windows for every screen on each pointer move costs a drag far more than the move itself.</summary>
    sealed record Layout(Rectangle[] Screens,Rectangle Virtual,long At);
    static volatile Layout? layout;
    static Layout Displays()
    {
        var known=layout; long now=Environment.TickCount64;
        if(known!=null && now-known.At<1000) return known;
        return layout=new(Screen.AllScreens.Select(s=>s.Bounds).ToArray(),SystemInformation.VirtualScreen,now);
    }
    /// <summary>
    /// The normalized absolute coordinate (0–65535 across the virtual desktop) that lands on <paramref name="pixel"/>.
    /// Aims at the pixel's centre, so rounding in Windows cannot put the pointer one pixel off.
    /// </summary>
    public static int Normalize(int pixel,int origin,int size)
    {
        size=Math.Max(1,size);
        return (int)Math.Clamp(((2L*(pixel-origin)+1)*65536)/(2L*size),0,65535);
    }
    public static void Input(Packet p,int monitor)
    {
        var displays=Displays();
        if(monitor<0 || monitor>=displays.Screens.Length) return;
        INPUT input=new();
        if(p.Kind=="key")
        {
            if(p.Value<1 || p.Value>254) return;
            input.type=1; input.data.key.vk=(ushort)p.Value; input.data.key.flags=p.Down?0u:2u;
            if(p.Value is 33 or 34 or 35 or 36 or 37 or 38 or 39 or 40 or 45 or 46 or 91 or 92 or 163 or 165) input.data.key.flags|=1;
        }
        else if(p.Kind=="move")
        {
            var b=displays.Screens[monitor]; var v=displays.Virtual;
            int x=b.X+(int)((long)Math.Clamp(p.X,0,65535)*(b.Width-1)/65535);
            int y=b.Y+(int)((long)Math.Clamp(p.Y,0,65535)*(b.Height-1)/65535);
            input.data.mouse.x=Normalize(x,v.X,v.Width);
            input.data.mouse.y=Normalize(y,v.Y,v.Height);
            input.data.mouse.flags=Absolute|VirtualDesk|Move;
        }
        else if(p.Kind=="button")
        {
            input.data.mouse.flags=p.Value switch {1=>p.Down?LeftDown:LeftUp,2=>p.Down?RightDown:RightUp,3=>p.Down?MiddleDown:MiddleUp,4 or 5=>p.Down?ExtraDown:ExtraUp,_=>0};
            if(input.data.mouse.flags==0) return;
            // Back and Forward side buttons: XBUTTON1 and XBUTTON2.
            if(p.Value is 4 or 5) input.data.mouse.data=(uint)(p.Value-3);
        }
        else if(p.Kind is "wheel" or "hwheel") { input.data.mouse.flags=p.Kind=="wheel"?Wheel:HorizontalWheel; input.data.mouse.data=unchecked((uint)Math.Clamp(p.Value,-1200,1200)); }
        else return;
        if(SendInput(1,[input],InputSize)!=1) throw new InvalidOperationException("Windows blocked input; elevated and protected screens are unsupported.");
    }
}
