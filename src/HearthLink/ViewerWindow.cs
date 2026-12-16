using HearthLink.Core;
using System.Diagnostics;

namespace HearthLink;
public sealed class Viewer : Form
{
    readonly Connection connection;
    /// <summary>
    /// Paints the newest frame scaled to fit. A plain control rather than a PictureBox: setting PictureBox.Image probes
    /// every frame for animation, and its double buffer copies each full frame twice; both cost UI-thread time that
    /// otherwise delays the mouse events of a drag.
    /// </summary>
    sealed class RemoteScreen : Control
    {
        public event Action<long>? Presented;
        public event Action<int>? HorizontalWheel;
        public Bitmap? Frame { get; private set; }
        public RemoteScreen()
        {
            SetStyle(ControlStyles.Selectable|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.Opaque,true);
            SetStyle(ControlStyles.OptimizedDoubleBuffer,false);
            TabStop=true;
        }
        protected override bool IsInputKey(Keys keyData)=>true;
        /// <summary>
        /// Shows a decoded frame and reports it presented at once. Waiting for a paint would stall the session whenever the
        /// viewer is minimized or covered (Windows sends no paint then), and the host stops after <see cref="FrameWindow.StallLimit"/> without acknowledgements.
        /// </summary>
        public void ShowFrame(Bitmap image,long sequence) { var old=Frame; Frame=image; old?.Dispose(); Invalidate(); Presented?.Invoke(sequence); }
        public void ClearFrame() { Frame?.Dispose(); Frame=null; Invalidate(); }
        /// <summary>Where the frame is drawn: as large as fits, centred, aspect kept.</summary>
        public RectangleF ImageArea
        {
            get
            {
                if(Frame is not {} image || Width<1 || Height<1) return RectangleF.Empty;
                float ratio=Math.Min((float)Width/image.Width,(float)Height/image.Height);
                float width=image.Width*ratio,height=image.Height*ratio;
                return new((Width-width)/2,(Height-height)/2,width,height);
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            if(Frame is not {} image) {g.Clear(BackColor); return;}
            var area=Rectangle.Round(ImageArea);
            // Only the letterbox bars get the background, so the frame never flickers without a double buffer.
            using(var bars=new Region(ClientRectangle)) {bars.Exclude(area); using var brush=new SolidBrush(BackColor); g.FillRegion(brush,bars);}
            g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.CompositingQuality=System.Drawing.Drawing2D.CompositingQuality.HighSpeed;
            g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.InterpolationMode=area.Size==image.Size?System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor:System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.DrawImage(image,area);
        }
        protected override void WndProc(ref Message m)
        {
            const int MouseHorizontalWheel=0x020E;
            if(m.Msg==MouseHorizontalWheel) {HorizontalWheel?.Invoke((short)(((long)m.WParam>>16)&0xFFFF)); m.Result=1; return;}
            base.WndProc(ref m);
        }
    }
    readonly RemoteScreen screen=new() {Dock=DockStyle.Fill,BackColor=Color.Black};
    // Remote buttons held down by this viewer, one bit per button number, so every press gets exactly one release.
    int held;
    int lastX=-1,lastY=-1;
    readonly Label commandNotice=new() {Dock=DockStyle.Bottom,Height=48,BackColor=Brand.Navy,ForeColor=Color.White,TextAlign=ContentAlignment.MiddleCenter,Visible=false};
    // Floats over the picture without resizing it (a docked bar would shift the picture under the pointer); a click or a few seconds hide it.
    readonly Label inputNotice=new() {Visible=false,AutoSize=false,Size=new(640,64),Padding=new(14,6,14,6),BackColor=Color.FromArgb(255,214,102),ForeColor=Brand.Ink,TextAlign=ContentAlignment.MiddleCenter,UseMnemonic=false,Cursor=Cursors.Hand,Font=new("Segoe UI",10)};
    readonly System.Windows.Forms.Timer inputNoticeTimer=new() {Interval=9000};
    readonly Label status=new() {ForeColor=Color.White,AutoEllipsis=true,Width=310,Height=38,Padding=new(8)};
    readonly CancellationTokenSource stop=new();
    readonly InputMailbox outbound=new();
    readonly bool control,commandsSupported;
    readonly Stopwatch counter=Stopwatch.StartNew();
    int desiredMonitor,shownFrames;
    VideoFrame? current;
    bool full;
    Rectangle previous;
    // The toolbar floats over the remote screen and stays hidden, so only the connected PC is visible.
    readonly FlowLayoutPanel bar=new() {AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new(12,10,12,8),BackColor=Brand.Navy,WrapContents=false,Visible=false};
    readonly System.Windows.Forms.Timer barTimer=new() {Interval=150};
    readonly Stopwatch barIdle=new();
    TimeSpan barHold;
    // Open while a file dialog or browser is up, so the toolbar does not slide away under it.
    bool holdBar, menuOpen, closing,sessionLost;
    TransferStrip? transfers;
    FileManagerWindow? fileManager;
    // Covers the last frame once the session ends, so a dead session never looks like a frozen but live one.
    readonly Panel lost=new() {Visible=false,BackColor=Brand.Navy,Size=new(480,150),Padding=new(16)};
    readonly Label lostText=new() {Dock=DockStyle.Fill,ForeColor=Color.White,TextAlign=ContentAlignment.MiddleCenter};
    readonly Func<CancellationToken,Task<Connection>>? filesFactory;
    readonly TransferOptions? transferRules;
    readonly Action<TransferStrip>? observeTransfer;
    readonly AiRuntime? ai;
    readonly PerformanceAgent? performance;
    int currentQuality;
    bool manualQuality,agentBusy;
    string agentStatus="Local AI agent not configured";
    DateTimeOffset lastFrameAt;
    [System.ComponentModel.Browsable(false)]
    public string AgentStatus=>agentStatus;
    public event Action? SessionStateChanged;
    /// <summary>The blocked-input notice on show, or null when none is.</summary>
    [System.ComponentModel.Browsable(false)]
    public string? InputNotice=>inputNotice.Visible?inputNotice.Text:null;
    [System.ComponentModel.Browsable(false)]
    public bool SessionActive=>!stop.IsCancellationRequested && !closing && !sessionLost;
    [System.ComponentModel.Browsable(false)]
    public bool CanTransfer=>SessionActive && control && filesFactory!=null;
    public Viewer(Connection c,string name,bool allowControl,string[] monitors,string route="relay",Func<CancellationToken,Task<Connection>>? openFiles=null,Func<Task>? reconnect=null,Action<TransferStrip>? observeTransfers=null,int initialQuality=2,AiRuntime? aiRuntime=null,bool supportsCommands=false,TransferOptions? transferOptions=null)
    {
        connection=c; control=allowControl; commandsSupported=supportsCommands; transferRules=transferOptions;
        filesFactory=openFiles; observeTransfer=observeTransfers;
        ai=aiRuntime;
        if(ai!=null)
        {
            performance=new(()=>ai.Options,(sample,config,token)=>ai.Background(sample,config,token,message=>
            {if(!manualQuality && SessionActive && ReferenceEquals(config,ai.Options)) SetAgentStatus(message);}));
            agentStatus=ai.Options.PerformanceAgent?"Local AI monitoring (no cloud)":"Local AI agent off";
        }
        Text="HearthLink • "+name; Width=1280; Height=800; MinimumSize=new(640,400); KeyPreview=true; Icon=Brand.AppIcon; Font=new("Segoe UI",10);
        // Menu buttons, as in TeamViewer's toolbar: a menu pops up above everything, where combo box lists failed to open on some PCs.
        var displays=Choice(monitors,0,index=> {Volatile.Write(ref desiredMonitor,index); Post(new("monitor",Value:index));});
        initialQuality=Math.Clamp(initialQuality,0,DesktopCapture.Profiles.Length-1);
        currentQuality=initialQuality;
        var profile=Choice(DesktopCapture.Profiles,initialQuality,index=>
        {
            currentQuality=index; manualQuality=true; performance?.ManualOverride();
            SetAgentStatus("Local AI paused: manual quality"); Post(new("profile",Value:index));
        });
        if(initialQuality!=0) Post(new("profile",Value:initialQuality));
        var fullscreen=Brand.Style(new Button {Text="Full screen",AutoSize=true}); fullscreen.Click+=(_,_)=>ToggleFull();
        var disconnect=Brand.Style(new Button {Text="Disconnect",AutoSize=true},true); disconnect.Click+=(_,_)=>Close();
        status.Text=(control?"Connected • Control":"Connected • View only")+" • "+route;
        bar.Controls.AddRange([displays,profile,CommandMenu()]);
        if(control && openFiles!=null)
        {
            var strip=transfers=new TransferStrip(openFiles,transferOptions);
            observeTransfers?.Invoke(strip);
            var send=Brand.Style(new Button {Text="Send files",AutoSize=true});
            send.Click+=async(_,_)=>
            {
                using var pick=new OpenFileDialog {Multiselect=true,Title="Send files to "+name};
                holdBar=true; bool chosen=pick.ShowDialog(this)==DialogResult.OK; holdBar=false;
                if(chosen) await strip.Send(pick.FileNames);
            };
            var get=Brand.Style(new Button {Text="File transfer",AutoSize=true});
            get.Click+=(_,_)=>
            {
                OpenFileManager();
            };
            bar.Controls.AddRange([send,get]);
            // Files dragged from Explorer onto the remote screen are sent like Send files.
            screen.AllowDrop=true;
            screen.DragEnter+=(_,e)=>e.Effect=e.Data?.GetDataPresent(DataFormats.FileDrop)==true?DragDropEffects.Copy:DragDropEffects.None;
            screen.DragDrop+=async(_,e)=>
            {
                if(e.Data?.GetData(DataFormats.FileDrop) is not string[] paths) return;
                var items=TransferStrip.Expand(paths);
                if(items.Count==0) { strip.Notice("Nothing to send: those names cannot be copied."); return; }
                if(items.Count>=TransferStrip.MaxItems) { strip.Notice($"Too many items: drop fewer than {TransferStrip.MaxItems:N0} files and folders at a time."); return; }
                await strip.Send(items);
            };
        }
        bar.Controls.AddRange([fullscreen,disconnect,status]); Controls.Add(bar); Controls.Add(screen); bar.BringToFront();
        // Added after the screen so it docks first and the screen fills what is left.
        if(transfers!=null) Controls.Add(transfers);
        Controls.Add(commandNotice);
        var lostButtons=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
        var close=Brand.Style(new Button {Text="Close",AutoSize=true}); close.Click+=(_,_)=>Close();
        lostButtons.Controls.Add(close);
        if(reconnect!=null)
        {
            var again=Brand.Style(new Button {Text="Reconnect",AutoSize=true},true);
            again.Click+=(_,_)=> { Close(); _=reconnect(); };
            lostButtons.Controls.Add(again);
        }
        lost.Controls.AddRange([lostText,lostButtons]); Controls.Add(lost);
        Controls.Add(inputNotice); inputNotice.BringToFront();
        inputNotice.Click+=(_,_)=>HideInputNotice(); inputNoticeTimer.Tick+=(_,_)=>HideInputNotice();
        Resize+=(_,_)=> { PlaceBar(); PlaceLost(); PlaceInputNotice(); }; bar.SizeChanged+=(_,_)=>PlaceBar();
        barTimer.Tick+=(_,_)=>
        {
            bool over=bar.Visible && bar.Bounds.Contains(PointToClient(Cursor.Position));
            if(over || holdBar || menuOpen) { barIdle.Restart(); return; }
            if(bar.Visible && barIdle.Elapsed>barHold) { bar.Visible=false; barTimer.Stop(); screen.Focus(); }
        };
        Shown+=(_,_)=>ShowBar(TimeSpan.FromSeconds(3));
        screen.MouseMove+=(_,e)=>
        {
            // Not while dragging: pulling a remote window to the top edge (to snap or maximize it) must not open the toolbar.
            if(held==0 && e.Y<=2) ShowBar(TimeSpan.FromSeconds(1));
            // While a button is held the pointer may leave the picture (letterbox bars, or outside the window); the remote
            // pointer then stays pinned to the nearest edge instead of freezing where the drag left the picture.
            if(Position(e.Location,out int x,out int y,held!=0)) SendMove(x,y);
        };
        screen.MouseDown+=(_,e)=>
        {
            screen.Focus(); int button=Button(e.Button);
            if(button==0 || !Position(e.Location,out int x,out int y)) return;
            SendMove(x,y,true); held|=1<<button; Post(new("button",Value:button,Down:true));
        };
        screen.MouseUp+=(_,e)=>
        {
            int button=Button(e.Button);
            // A press that began outside the picture never reached the other PC, so neither does its release.
            if(button==0 || (held&(1<<button))==0) return;
            if(Position(e.Location,out int x,out int y,true)) SendMove(x,y);
            held&=~(1<<button); Post(new("button",Value:button));
        };
        // Losing mouse capture mid-drag (a dialog, another window) delivers no MouseUp: release what is still held.
        screen.MouseCaptureChanged+=(_,_)=> {if(!screen.Capture && held!=0) BeginInvoke(()=> {if(!screen.Capture) ReleaseButtons();});};
        screen.MouseWheel+=(_,e)=>Post(new("wheel",Value:e.Delta));
        screen.HorizontalWheel+=delta=>Post(new("hwheel",Value:delta));
        KeyDown+=(_,e)=> {if(e.KeyCode==Keys.F12) {ReleaseAll(); ActiveControl=disconnect; return;} if(ActiveControl!=screen) return; e.SuppressKeyPress=true; Post(new("key",Value:e.KeyValue,Down:true));};
        KeyUp+=(_,e)=> {if(e.KeyCode==Keys.F12 || ActiveControl!=screen) return; e.SuppressKeyPress=true; Post(new("key",Value:e.KeyValue));};
        screen.LostFocus+=(_,_)=>ReleaseAll(); Deactivate+=(_,_)=>ReleaseAll();
        screen.Presented+=sequence=>
        {
            lastFrameAt=DateTimeOffset.UtcNow;
            Post(new("presented",Sequence:sequence)); shownFrames++;
            if(counter.Elapsed.TotalSeconds>=1 && current!=null)
            {
                double fps=shownFrames/counter.Elapsed.TotalSeconds;
                double stages=(current.CaptureMicroseconds+(long)current.EncodeMicroseconds)/1000d;
                status.Text=$"{fps:F0} fps • host {stages:F0} ms • round trip {current.RoundTripMilliseconds} ms • {route} • {agentStatus}";
                if(performance!=null && !agentBusy && !manualQuality && WindowState!=FormWindowState.Minimized && Visible)
                    _=ConsiderQuality(new(fps,current.RoundTripMilliseconds,stages,currentQuality,shownFrames),profile);
                shownFrames=0; counter.Restart();
            }
        };
        FormClosed+=(_,_)=> {closing=true; barTimer.Dispose(); inputNoticeTimer.Dispose(); transfers?.Cancel(); fileManager?.Close(); stop.Cancel(); Drop(); screen.ClearFrame(); SessionStateChanged?.Invoke();};
        Shown+=async(_,_)=>
        {
            var writing=Task.Run(WriteInput); await Task.Run(ReadFrames); stop.Cancel(); Drop();
            try {await writing;} catch(OperationCanceledException) { }
        };
    }
    Button CommandMenu()
    {
        var button=Brand.Style(new Button {Name="SessionCommands",Text="Commands  ▾",AutoSize=true});
        var menu=new ContextMenuStrip {Font=Font,ShowImageMargin=false}; button.Tag=menu;
        menu.Items.Add(new ToolStripMenuItem("Ctrl+Alt+Delete (requires Windows service)") {Enabled=false});
        foreach(var (label,command) in new[] {("Restart / Reboot","restart"),("Sign out","signout"),("Shut down","shutdown")})
        {
            var item=new ToolStripMenuItem(label) {Enabled=control && commandsSupported};
            item.Click+=(_,_)=>
            {
                if(!SessionActive || !control || !commandsSupported) return;
                holdBar=true;
                try
                {
                    if(MessageBox.Show(this,label+" the connected PC? This ends the remote session. Save work there first. HearthLink starts again after Windows sign-in.","Remote PC: "+label,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes && SessionActive)
                    {Post(new("release")); Post(new("session-command",Text:command));}
                }
                finally {holdBar=false;}
            };
            menu.Items.Add(item);
        }
        menu.Opened+=(_,_)=>menuOpen=true; menu.Closed+=(_,_)=>menuOpen=false;
        button.Click+=(_,_)=>
        {
            if(!SessionActive) return;
            if(!control)
            {
                commandNotice.Text="This is a view-only session. Disconnect, select Keyboard & mouse, then reconnect to use remote commands.";
                commandNotice.Visible=true; return;
            }
            if(!commandsSupported)
            {
                commandNotice.Text="Update HearthLink on the remote PC: Help & updates → Check now. Reopen HearthLink there, then disconnect and reconnect this session.";
                commandNotice.Visible=true; return;
            }
            menu.Show(button,new Point(0,button.Height));
        };
        button.Disposed+=(_,_)=>menu.Dispose();
        SessionStateChanged+=()=>button.Enabled=SessionActive;
        return button;
    }
    public void OpenFileManager()
    {
        if(!CanTransfer) return;
        if(fileManager is {IsDisposed:false}) {fileManager.Activate(); return;}
        fileManager=new FileManagerWindow(Text["HearthLink • ".Length..],filesFactory!,observeTransfer,ai,transferRules);
        fileManager.FormClosed+=(_,_)=>fileManager=null;
        fileManager.Show(this);
    }
    void SetAgentStatus(string text)
    {
        if(agentStatus==text) return; agentStatus=text; SessionStateChanged?.Invoke();
    }
    async Task ConsiderQuality(PerformanceSample sample,Button profile)
    {
        if(performance==null || ai==null || agentBusy || stop.IsCancellationRequested) return;
        agentBusy=true;
        try
        {
            if(!ai.Options.PerformanceAgent) {SetAgentStatus("Local AI agent off"); return;}
            if(currentQuality<=ai.Options.MinimumQuality) {SetAgentStatus("Local AI: already at minimum quality"); return;}
            if(currentQuality>ai.Options.MaximumQuality) {SetAgentStatus("Local AI: current quality is outside its allowed range"); return;}
            int? suggested=await performance.Evaluate(sample,DateTimeOffset.UtcNow,()=>currentQuality,
                ()=>SessionActive && !manualQuality && WindowState!=FormWindowState.Minimized && Visible &&
                    DateTimeOffset.UtcNow-lastFrameAt<TimeSpan.FromSeconds(3),stop.Token);
            if(suggested is {} next && next!=currentQuality)
            {
                if(current==null || (current.RoundTripMilliseconds<180 && (current.CaptureMicroseconds+(long)current.EncodeMicroseconds)/1000d<100))
                {SetAgentStatus("Local AI: connection recovered; quality unchanged"); return;}
                currentQuality=next; Post(new("profile",Value:next)); profile.Text=DesktopCapture.Profiles[next]+"  ▾";
                if(profile.Tag is ContextMenuStrip menu)
                    for(int i=0;i<menu.Items.Count;i++) if(menu.Items[i] is ToolStripMenuItem item) item.Checked=i==next;
                SetAgentStatus("Local AI selected "+DesktopCapture.Profiles[next]+" for congestion");
            }
        }
        catch(Exception e) when(e is HttpRequestException or IOException or InvalidOperationException or System.Text.Json.JsonException or OperationCanceledException)
        {if(!stop.IsCancellationRequested) SetAgentStatus("Local AI unavailable; quality unchanged");}
        finally {agentBusy=false;}
    }
    /// <summary>
    /// Closes the session connection on a pool thread. Closing a relay tunnel waits up to 3 s for the close handshake,
    /// which would freeze the window if done on the UI thread.
    /// </summary>
    void Drop()=>_=Task.Run(connection.Dispose);
    void PlaceInputNotice()
    {
        inputNotice.Width=Math.Max(200,Math.Min(640,screen.Width-40));
        // Tall enough for every line of the message at this width.
        var text=TextRenderer.MeasureText(inputNotice.Text,inputNotice.Font,new(inputNotice.Width-inputNotice.Padding.Horizontal,int.MaxValue),TextFormatFlags.WordBreak);
        inputNotice.Height=text.Height+inputNotice.Padding.Vertical+12;
        inputNotice.Location=new(screen.Left+Math.Max(0,(screen.Width-inputNotice.Width)/2),Math.Max(0,screen.Bottom-inputNotice.Height-24));
    }
    /// <summary>Says why the other PC ignored a click or key; the same reason again restarts the timer.</summary>
    public void ShowInputBlocked(InputBlock block,string? window,bool hostElevated)
    {
        string text=InputBlocks.Message(block,window,hostElevated);
        if(text.Length==0 || IsDisposed) return;
        inputNotice.Text=text; PlaceInputNotice(); inputNotice.Visible=true; inputNotice.BringToFront();
        inputNoticeTimer.Stop(); inputNoticeTimer.Start();
    }
    void HideInputNotice() {inputNoticeTimer.Stop(); inputNotice.Visible=false;}
    void PlaceLost()=>lost.Location=new(Math.Max(0,(ClientSize.Width-lost.Width)/2),Math.Max(0,(ClientSize.Height-lost.Height)/2));
    /// <summary>Shows why the session ended over the remote screen, with Reconnect and Close.</summary>
    void Lose(string message)
    {
        if(IsDisposed || lost.Visible) return;
        status.Text="Disconnected"; lostText.Text=message;
        sessionLost=true;
        HideInputNotice(); PlaceLost(); lost.Visible=true; lost.BringToFront();
        transfers?.Cancel();
        SessionStateChanged?.Invoke();
    }
    /// <summary>A toolbar button showing the current option ("Balanced ▾") that opens a menu of the options.</summary>
    Button Choice(string[] options,int selected,Action<int> chosen)
    {
        var button=Brand.Style(new Button {Text=options[selected]+"  ▾",AutoSize=true,Margin=new(0,0,8,0)});
        var menu=new ContextMenuStrip {Font=Font,ShowCheckMargin=true,ShowImageMargin=false};
        button.Tag=menu;
        for(int i=0;i<options.Length;i++)
        {
            int index=i; var item=new ToolStripMenuItem(options[i]) {Checked=i==selected};
            item.Click+=(_,_)=>
            {
                foreach(ToolStripMenuItem other in menu.Items) other.Checked=other==item;
                button.Text=options[index]+"  ▾"; chosen(index);
            };
            menu.Items.Add(item);
        }
        menu.Opened+=(_,_)=>menuOpen=true; menu.Closed+=(_,_)=>menuOpen=false;
        button.Click+=(_,_)=>menu.Show(button,new Point(0,button.Height));
        button.Disposed+=(_,_)=>menu.Dispose();
        return button;
    }
    /// <summary>Reveals the toolbar; it hides again once the pointer has been away from it for <paramref name="hold"/>.</summary>
    void ShowBar(TimeSpan hold)
    {
        barHold=hold; barIdle.Restart();
        if(!bar.Visible) { bar.Visible=true; PlaceBar(); bar.BringToFront(); }
        barTimer.Start();
    }
    void PlaceBar()=>bar.Location=new(Math.Max(0,(ClientSize.Width-bar.Width)/2),0);
    static int Button(MouseButtons button)=>button switch {MouseButtons.Left=>1,MouseButtons.Right=>2,MouseButtons.Middle=>3,MouseButtons.XButton1=>4,MouseButtons.XButton2=>5,_=>0};
    /// <summary>Maps a point on the screen control to 0–65535 across the remote display; with <paramref name="clamp"/>, points outside the picture go to its nearest edge.</summary>
    bool Position(Point point,out int x,out int y,bool clamp=false)
    {
        x=y=0; var area=screen.ImageArea;
        if(area.Width<1 || area.Height<1) return false;
        double px=point.X-area.X,py=point.Y-area.Y;
        if(clamp) {px=Math.Clamp(px,0,area.Width-1); py=Math.Clamp(py,0,area.Height-1);}
        else if(px<0 || py<0 || px>=area.Width || py>=area.Height) return false;
        x=(int)(px*65535/area.Width); y=(int)(py*65535/area.Height); return true;
    }
    /// <summary>Sends pointer motion; a repeat of the last position is skipped, so an idle hover sends nothing.</summary>
    void SendMove(int x,int y,bool always=false)
    {
        if(!always && x==lastX && y==lastY) return;
        lastX=x; lastY=y; Post(new("move",X:x,Y:y));
    }
    void ReleaseButtons()
    {
        for(int button=1;button<=5;button++) if((held&(1<<button))!=0) Post(new("button",Value:button));
        held=0;
    }
    /// <summary>Lets go of every key and button at the other PC, so nothing stays stuck down when this window loses focus.</summary>
    void ReleaseAll() {held=0; Post(new("release"));}
    void Post(Packet packet)
    {
        if(stop.IsCancellationRequested || (!control && packet.Kind is "key" or "move" or "button" or "wheel" or "hwheel" or "release" or "session-command")) return;
        if(!outbound.Post(packet)) {stop.Cancel(); Drop(); Lose("The connection to the other PC stopped responding.");}
    }
    async Task WriteInput()
    {
        try {while(!stop.IsCancellationRequested) {var packet=await outbound.ReadAsync(stop.Token); await connection.Send(packet,stop.Token);}}
        catch(Exception e) when(e is IOException or ObjectDisposedException or OperationCanceledException) {stop.Cancel(); Drop();}
    }
    async Task ReadFrames()
    {
        long lastSequence=0;
        try
        {
            while(!stop.IsCancellationRequested)
            {
                var packet=await connection.Read(stop.Token).ConfigureAwait(false);
                if(packet.Kind=="command-result")
                {
                    await this.InvokeAsync(()=> {if(!IsDisposed) {commandNotice.Text=packet.Text; commandNotice.Visible=true;}},stop.Token);
                    continue;
                }
                if(packet.Kind==InputBlocks.Kind)
                {
                    var block=Enum.IsDefined((InputBlock)packet.Value)?(InputBlock)packet.Value:InputBlock.None;
                    await this.InvokeAsync(()=>ShowInputBlocked(block,packet.Text,packet.Down),stop.Token);
                    continue;
                }
                var frame=packet.Frame??throw new InvalidDataException("Unsupported stream. Update both PCs to HearthLink 0.2.0.");
                if(frame.Sequence<=lastSequence) throw new InvalidDataException("Out-of-order video frame.");
                lastSequence=frame.Sequence;
                if(frame.Monitor!=Volatile.Read(ref desiredMonitor)) {outbound.Post(new("presented",Sequence:frame.Sequence)); continue;}
                var bitmap=FrameDecoder.Decode(frame); bool transferred=false;
                try
                {
                    await this.InvokeAsync(()=>
                    {
                        if(IsDisposed || stop.IsCancellationRequested) return;
                        current=frame; transferred=true; screen.ShowFrame(bitmap,frame.Sequence);
                    },stop.Token).ConfigureAwait(false);
                }
                finally {if(!transferred) bitmap.Dispose();}
            }
        }
        catch(Exception e) when(e is IOException or ObjectDisposedException or OperationCanceledException or InvalidDataException or ArgumentException or FormatException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            // Closing the window ends the read too; anything else means the session ended under the viewer.
            if(!IsDisposed && !closing) {try {await this.InvokeAsync(()=>Lose("The session with the other PC ended. It may have lost its connection or been ended there."));} catch(InvalidOperationException) { }}
        }
        finally {connection.Dispose();}
    }
    void ToggleFull()
    {
        if(!full) {previous=Bounds; FormBorderStyle=FormBorderStyle.None; WindowState=FormWindowState.Normal; Bounds=Screen.FromControl(this).Bounds;}
        else {FormBorderStyle=FormBorderStyle.Sizable; Bounds=previous;}
        full=!full;
    }
}
