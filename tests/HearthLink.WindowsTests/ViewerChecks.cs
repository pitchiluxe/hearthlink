using HearthLink;
using HearthLink.Core;
using System.Drawing.Imaging;

// The real Viewer against a hand-driven host end, on the fixture's UI thread.
static class ViewerChecks
{
    static byte[] Jpeg(int seed)
    {
        using var bitmap=new Bitmap(64,48); using(var g=Graphics.FromImage(bitmap)) g.Clear(Color.FromArgb(seed*40%255,90,160));
        using var stream=new MemoryStream(); bitmap.Save(stream,ImageFormat.Jpeg); return stream.ToArray();
    }
    public static async Task Run(MainWindow window,IdentityStore host,IdentityStore controller,Action<bool,string> check)
    {
        var (viewerEnd,hostEnd)=await FileChecks.Linked(host,controller);
        // A minimized (or fully covered) window gets no paint messages; the session must still flow.
        var viewer=await window.OnUi(()=> { var v=new Viewer(viewerEnd,"minimized",false,["1: test"],initialQuality:3) {ShowInTaskbar=false,WindowState=FormWindowState.Minimized}; v.Show(); return v; });
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var acked=new List<long>();
        try
        {
            var initial=await hostEnd.Read(limit.Token);
            check(initial.Kind=="profile" && initial.Value==3,"saved quality is sent to the host when a new viewer starts");
            for(long sequence=1;sequence<=3;sequence++)
            {
                await hostEnd.Send(new("frame",Frame:new(Jpeg((int)sequence),64,48,0,sequence,100,100,10)),limit.Token);
                while(true) { var p=await hostEnd.Read(limit.Token); if(p.Kind=="presented") { acked.Add(p.Sequence); break; } }
            }
        }
        catch(OperationCanceledException) { }
        await window.OnUi(()=> { viewer.Close(); return true; });
        hostEnd.Dispose();
        check(acked.SequenceEqual([1L,2L,3L]),"a minimized viewer still acknowledges every frame");

        var (defaultEnd,defaultHost)=await FileChecks.Linked(host,controller);
        var defaultViewer=await window.OnUi(()=> {var v=new Viewer(defaultEnd,"default quality",false,["1: test"]) {ShowInTaskbar=false,WindowState=FormWindowState.Minimized}; v.Show(); return v;});
        try
        {
            check(await window.OnUi(()=>
            {
                var button=defaultViewer.Controls.OfType<FlowLayoutPanel>().SelectMany(p=>p.Controls.OfType<Button>()).Single(b=>b.Name=="SessionCommands");
                button.PerformClick();
                return button.Enabled && defaultViewer.Controls.OfType<Label>().Any(l=>l.Visible && l.Text.Contains("view-only"));
            }),"view-only Commands click explains how to reconnect with control");
            var defaultProfile=await defaultHost.Read(limit.Token);
            check(defaultProfile.Kind=="profile" && defaultProfile.Value==2,"a default viewer requests Full detail from the remote host");
        }
        finally {await window.OnUi(()=> {defaultViewer.Close(); return true;}); defaultHost.Dispose();}

        var (oldEnd,oldHost)=await FileChecks.Linked(host,controller);
        var oldViewer=await window.OnUi(()=> {var v=new Viewer(oldEnd,"older host",true,["test"],initialQuality:0); v.Show(); return v;});
        try
        {
            check(await window.OnUi(()=>
            {
                var button=oldViewer.Controls.OfType<FlowLayoutPanel>().SelectMany(p=>p.Controls.OfType<Button>()).Single(b=>b.Name=="SessionCommands");
                button.PerformClick();
                return button.Enabled && oldViewer.Controls.OfType<Label>().Any(l=>l.Visible && l.Text.Contains("remote PC") && l.Text.Contains("reconnect"));
            }),"older host Commands click shows remote update and reconnect instructions");
            using var silence=new CancellationTokenSource(TimeSpan.FromMilliseconds(250)); bool sent=false;
            try {while(true) {if((await oldHost.Read(silence.Token)).Kind=="session-command") {sent=true; break;}}} catch(OperationCanceledException) { }
            check(!sent,"older hosts receive no unsupported remote command");
        }
        finally {await window.OnUi(()=> {oldViewer.Close(); return true;}); oldHost.Dispose();}

        var (commandEnd,commandHost)=await FileChecks.Linked(host,controller);
        var commandViewer=await window.OnUi(()=> {var v=new Viewer(commandEnd,"commands",true,["test"],initialQuality:0,supportsCommands:true); v.Show(); return v;});
        try
        {
            var state=await window.OnUi(()=>
            {
                var button=commandViewer.Controls.OfType<FlowLayoutPanel>().SelectMany(p=>p.Controls.OfType<Button>()).Single(b=>b.Name=="SessionCommands");
                var menu=(ContextMenuStrip)button.Tag!;
                return (button.Enabled,Menu:menu,Thread:NativeDialogs.CurrentThread());
            });
            check(state.Enabled && state.Menu.Items.Count==4 && !state.Menu.Items[0].Enabled,"control menu exposes power actions and explains unavailable Ctrl+Alt+Delete");
            foreach(var (index,command) in new[] {(1,"restart"),(2,"signout"),(3,"shutdown")})
            {
                var answer=NativeDialogs.Answer(state.Thread,NativeDialogs.Yes,TimeSpan.FromSeconds(5));
                await window.OnUi(()=> {state.Menu.Items[index].PerformClick(); return true;});
                check((await answer).Contains("connected PC"),"remote "+command+" requires explicit confirmation");
                Packet packet;
                do {packet=await commandHost.Read(limit.Token);} while(packet.Kind!="session-command");
                check(packet.Text==command,"confirmed "+command+" is sent only to the connected peer");
            }
            await commandHost.Send(new("command-result",Text:"Windows could not complete the command."),limit.Token);
            await commandHost.Send(new("frame",Frame:new(Jpeg(1),64,48,0,1,100,100,10)),limit.Token);
            Packet feedback;
            do {feedback=await commandHost.Read(limit.Token);} while(feedback.Kind!="presented");
            check(feedback.Sequence==1 && await window.OnUi(()=>commandViewer.Controls.OfType<Label>().Any(l=>l.Visible && l.Text.Contains("could not complete"))),"command failure stays visible while video acknowledgements continue");
            var reject=NativeDialogs.Answer(state.Thread,NativeDialogs.No,TimeSpan.FromSeconds(5));
            await window.OnUi(()=> {state.Menu.Items[3].PerformClick(); return true;}); await reject;
            using var silence=new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
            bool sent=false;
            try {while(true) {if((await commandHost.Read(silence.Token)).Kind=="session-command") {sent=true; break;}}} catch(OperationCanceledException) { }
            check(!sent,"declining the shutdown confirmation sends no power command");
        }
        finally {await window.OnUi(()=> {commandViewer.Close(); return true;}); commandHost.Dispose();}

        await Drag(window,host,controller,check);
        await Blocked(window,host,controller,check);

        bool ended=false;
        // Do not depend on or move the user's actual pointer: hovering intentionally keeps the notice open.
        var shown=await window.OnUi(()=> { var n=new SessionNotice("TECHNOBIZ-ASUS",true,()=>ended=true,TimeSpan.FromMilliseconds(300),()=>Point.Empty); n.Show(); return (Notice:n,Full:!n.Collapsed && n.Height>100); });
        var notice=shown.Notice; bool fullAtStart=shown.Full;
        var wait=System.Diagnostics.Stopwatch.StartNew();
        while(wait.Elapsed<TimeSpan.FromSeconds(5) && !await window.OnUi(()=>notice.Collapsed)) await Task.Delay(100);
        var collapsed=await window.OnUi(()=>(notice.Collapsed,notice.Visible,notice.TopMost,notice.Height,notice.Bounds));
        var area=Screen.PrimaryScreen!.WorkingArea;
        check(fullAtStart && collapsed.Collapsed && collapsed.Visible && collapsed.TopMost && collapsed.Height<=40 && area.Contains(collapsed.Bounds),"session notice collapses to a small tab that stays on screen and on top");
        bool expanded=await window.OnUi(()=> { notice.Expand(); return !notice.Collapsed && notice.Height>100; });
        await window.OnUi(()=> { notice.EndButton.PerformClick(); notice.CloseAfterSession(); return true; });
        check(expanded && ended,"the collapsed tab expands back to End session");
    }
    /// <summary>The host's blocked-input notice shows over the picture, ignores unknown reasons, and never stalls the video.</summary>
    static async Task Blocked(MainWindow window,IdentityStore host,IdentityStore controller,Action<bool,string> check)
    {
        var (end,hostEnd)=await FileChecks.Linked(host,controller);
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var viewer=await window.OnUi(()=> {var v=new Viewer(end,"blocked",true,["test"],initialQuality:0) {ShowInTaskbar=false,Opacity=0}; v.Show(); return v;});
        try
        {
            check(await window.OnUi(()=>viewer.InputNotice==null),"no blocked-input notice before the host sends one");
            await hostEnd.Send(new(InputBlocks.Kind,Text:"Administrator: Command Prompt",Value:(int)InputBlock.Administrator),limit.Token);
            await hostEnd.Send(new("frame",Frame:new(Jpeg(1),64,48,0,1,100,100,10)),limit.Token);
            while((await hostEnd.Read(limit.Token)).Kind!="presented") { }
            string? shown=await window.OnUi(()=>viewer.InputNotice);
            check(shown!=null && shown.Contains("Administrator: Command Prompt") && shown.Contains("Run HearthLink as administrator"),"an administrator window on the host shows a notice naming it, and video continues");
            var placed=await window.OnUi(()=>
            {
                var label=viewer.Controls.OfType<Label>().Single(l=>l.Visible && l.Text==shown);
                var screen=(Control)typeof(Viewer).GetField("screen",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(viewer)!;
                return (Inside:screen.Bounds.Contains(label.Bounds),Same:screen.Bounds,Label:label);
            });
            check(placed.Inside,"the notice floats over the picture instead of resizing it");
            await window.OnUi(()=> {typeof(Control).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(placed.Label,[EventArgs.Empty]); return true;});
            check(await window.OnUi(()=>viewer.InputNotice==null),"a click dismisses the notice");
            await hostEnd.Send(new(InputBlocks.Kind,Value:99),limit.Token);
            await hostEnd.Send(new(InputBlocks.Kind,Value:(int)InputBlock.Protected,Down:true),limit.Token);
            await hostEnd.Send(new("frame",Frame:new(Jpeg(1),64,48,0,2,100,100,10)),limit.Token);
            while((await hostEnd.Read(limit.Token)).Kind!="presented") { }
            string? secure=await window.OnUi(()=>viewer.InputNotice);
            check(secure!=null && secure.Contains("lock screen") && await window.OnUi(()=>viewer.SessionActive),"an unknown reason is ignored without ending the session, and the lock screen has its own notice");
        }
        finally {await window.OnUi(()=> {viewer.Close(); return true;}); hostEnd.Dispose();}
        check(InputGuard.Check(new("move",X:1,Y:1)).Block==InputBlock.None && InputGuard.Check(new("button",Value:1)).Block==InputBlock.None,"the host never checks moves or releases");
        check(!InputGuard.Elevated || InputGuard.CanElevate,"a copy already running as administrator counts as able to elevate");
    }
    /// <summary>Drives the viewer's own mouse handlers (not the user's real pointer) through a drag that leaves the picture.</summary>
    static async Task Drag(MainWindow window,IdentityStore host,IdentityStore controller,Action<bool,string> check)
    {
        var (end,hostEnd)=await FileChecks.Linked(host,controller);
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var viewer=await window.OnUi(()=> {var v=new Viewer(end,"drag",true,["test"],initialQuality:0) {ShowInTaskbar=false,Opacity=0}; v.Show(); return v;});
        try
        {
            await hostEnd.Send(new("frame",Frame:new(Jpeg(1),64,48,0,1,100,100,10)),limit.Token);
            while((await hostEnd.Read(limit.Token)).Kind!="presented") { }
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var screen=(Control)typeof(Viewer).GetField("screen",flags)!.GetValue(viewer)!;
            void Raise(string handler,MouseButtons button,Point at)=>typeof(Control).GetMethod(handler,flags)!.Invoke(screen,[new MouseEventArgs(button,1,at.X,at.Y,0)]);
            await window.OnUi(()=>
            {
                var middle=new Point(screen.Width/2,screen.Height/2);
                Raise("OnMouseDown",MouseButtons.Left,middle);
                // Far past the right and bottom edges of the window, as when a drag overshoots.
                Raise("OnMouseMove",MouseButtons.Left,new(screen.Width+400,screen.Height+400));
                Raise("OnMouseUp",MouseButtons.Left,new(screen.Width+400,screen.Height+400));
                // A release whose press never reached the other PC is not forwarded.
                Raise("OnMouseUp",MouseButtons.Right,middle);
                return true;
            });
            var seen=new List<Packet>();
            using var quiet=new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
            try {while(true) {var p=await hostEnd.Read(quiet.Token); if(p.Kind is "move" or "button") seen.Add(p);}} catch(OperationCanceledException) { }
            var press=seen.FindIndex(p=>p.Kind=="button" && p.Down);
            var release=seen.FindIndex(p=>p.Kind=="button" && !p.Down);
            var last=seen.Take(release<0?seen.Count:release).LastOrDefault(p=>p.Kind=="move");
            check(press>0 && seen[press-1].Kind=="move" && seen[press].Value==1,"a drag starts with the pointer placed, then the left button down");
            check(last!=null && last.X>=65000 && last.Y>=65000,"a drag past the picture's edge pins the remote pointer to that edge");
            check(release>press && seen.Count(p=>p.Kind=="button")==2,"the drag ends with exactly one release, and a release with no press is not sent");
        }
        finally {await window.OnUi(()=> {viewer.Close(); return true;}); hostEnd.Dispose();}
        check(Desktop.Normalize(0,0,1920)>=0 && Enumerable.Range(0,1920).All(x=>(int)((long)Desktop.Normalize(x,0,1920)*1920/65536)==x),"every host pixel maps to a pointer coordinate that lands on that pixel");
        check(Desktop.Normalize(-1920,-1920,3840)<=17 && Desktop.Normalize(1919,-1920,3840)==65535-8,"pointer mapping works on displays left of the primary one");
    }
}
