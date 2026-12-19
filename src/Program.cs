using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly:System.Reflection.AssemblyProduct("Orae")]
[assembly:System.Reflection.AssemblyTitle("Orae · 오래 쓰기")]
[assembly:System.Reflection.AssemblyDescription("Portable battery mode for Windows 11")]
[assembly:System.Reflection.AssemblyVersion("1.2.1.0")]
[assembly:System.Reflection.AssemblyFileVersion("1.2.1.0")]

namespace Orae
{
    internal sealed class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (ChargeLink.IsSession(args)) return ChargeLink.Serve(args);
            bool startup=args.Length==1 && args[0]=="--startup";
            const string key=@"Local\Orae-Swift-03ecaa8b-b5fe-461a-84dd-72e94c63c068";
            bool first;
            using (var single=new Mutex(true,key,out first))
            using (var activate=new EventWaitHandle(false,EventResetMode.AutoReset,key+"-Show")) {
                if (!first) { if (!startup) activate.Set(); return 0; }
                Shell shell=null;
                try {
                    var app = new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                    shell=new Shell();
                    app.MainWindow=shell.View.Window;
                    var h=ThreadPool.RegisterWaitForSingleObject(activate,delegate {
                        if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(shell.Show));
                    },null,Timeout.Infinite,false);
                    app.SessionEnding += delegate { shell.Shutdown(); };
                    app.DispatcherUnhandledException += delegate { shell.Shutdown(); };
                    try { return shell.Run(app,startup); }
                    finally { h.Unregister(null); }
                } catch (Exception ex) {
                    MessageBox.Show("앱을 시작하거나 실행할 수 없습니다.\n"+ex.GetBaseException().Message,
                        "Orae",MessageBoxButton.OK,MessageBoxImage.Warning);
                    return 1;
                } finally {
                    if (shell!=null) shell.Dispose();
                    single.ReleaseMutex();
                }
            }
        }
    }

    internal sealed class Shell : IDisposable
    {
        [DllImport("user32.dll")] static extern IntPtr RegisterPowerSettingNotification(IntPtr window,ref Guid type,int flags);
        [DllImport("user32.dll")] static extern bool UnregisterPowerSettingNotification(IntPtr token);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int code, ref int data, int size);
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
        static readonly Guid LidSwitch=new Guid("ba3e0f4d-b817-4094-a2d1-d56379e6a0f3");
        readonly IDevice pc;
        readonly Mode mode;
        public readonly Dashboard View;
        readonly Meter meter=new Meter();
        readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(15) };
        readonly DispatcherTimer pending=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(700) };
        readonly DispatcherTimer usbTimer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(1200) };
        readonly DispatcherTimer chargeTimer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(8) };
        readonly ChargeLink chargeLink=new ChargeLink();
        ChargeState charge=ChargeState.Disconnected;
        ChargeRequest? afterRefresh;
        bool chargeBusy, writingCharge;
        readonly IntPtr[] powerTokens = new IntPtr[3];
        readonly Forms.NotifyIcon tray;
        readonly System.Drawing.Icon icon;
        readonly Forms.ToolStripMenuItem menuToggle;
        bool? drive;
        bool scanning, rescan, exiting, exitRequested, working, awake;
        bool lidOpen=true;
        string error="";
        public Shell() : this(new WindowsDevice(),new Recovery(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Orae","restore-v1.txt"))) {}
        internal Shell(IDevice device, Recovery journal)
        {
            pc=device;
            mode=new Mode(pc,journal);
            View=new Dashboard(mode);
            var w=View.Window;
            // Keep the panel usable on monitors with high scaling and a short work area.
            if (SystemParameters.WorkArea.Height<w.Height+10) {
                double scale=Math.Max(0.55,(SystemParameters.WorkArea.Height-10)/w.Height);
                w.Width*=scale; w.Height*=scale;
                ((FrameworkElement)w.Content).LayoutTransform=new System.Windows.Media.ScaleTransform(scale,scale);
            }
            icon=System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
            w.Icon=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            tray=new Forms.NotifyIcon { Icon=icon, Text="Orae · 오래 쓰기" };
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e) { if (e.Button==Forms.MouseButtons.Left) Show(); };
            var menu=new Forms.ContextMenuStrip { ShowImageMargin=false };
            menu.Items.Add("Orae 열기",null,delegate { Show(); });
            menuToggle=new Forms.ToolStripMenuItem("오래 쓰기 켜기");
            menuToggle.Click+=delegate { Toggle(!mode.Armed); };
            menu.Items.Add(menuToggle);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("종료",null,delegate {
                exitRequested=true;
                try { w.Close(); }
                finally { exitRequested=false; }
            }).ToolTipText="오래 쓰기 설정을 복원하고 Orae를 종료합니다.";
            tray.ContextMenuStrip=menu;
            View.Find<System.Windows.Controls.Border>("Drag").MouseLeftButtonDown+=delegate { w.DragMove(); };
            View.Button("Min").Click+=delegate { Hide(); };
            View.Button("HideToTray").Click+=delegate { Hide(); };
            View.Switch.Click+=delegate { Toggle(View.Switch.IsChecked==true); };
            View.Button("Connect").Click+=delegate { RequestCharge(ChargeRequest.Read,true); };
            View.Limit.Click+=delegate {
                if (exiting || writingCharge || (charge!=ChargeState.Full && charge!=ChargeState.Limited)) return;
                var target=View.Limit.IsChecked==true ? ChargeRequest.EnableLimit : ChargeRequest.RemoveLimit;
                // Activating the window can start a refresh just before a click is released.
                // Keep the explicit target, never invert a newly received value.
                if (chargeBusy) {
                    afterRefresh=target;
                    View.DrawCharge(charge,true,true);
                } else RequestCharge(target,false);
            };
            w.Activated+=delegate { RefreshCharge(); };
            w.IsVisibleChanged+=delegate { if (!w.IsVisible) chargeTimer.Stop(); else RefreshCharge(); };
            chargeTimer.Tick+=delegate { RefreshCharge(); };
            w.SourceInitialized+=delegate { Register(); };
            w.Loaded+=delegate { Poll(); StartMonitoring(); };
            w.StateChanged+=delegate { if (w.WindowState==WindowState.Minimized) Hide(); };
            w.Closing+=Closing;
            timer.Tick+=delegate { Poll(); };
            pending.Tick+=delegate { pending.Stop(); Poll(); };
            usbTimer.Tick+=delegate { usbTimer.Stop(); ScanUsb(); };
            mode.Recover();
            Poll();
        }

        void StartMonitoring()
        {
            if (timer.IsEnabled) return;
            ScanUsb();
            timer.Start();
        }
        public int Run(Application app,bool startup)
        {
            if (!startup) return app.Run(View.Window);
            // Receive power and lid notifications before the dashboard is ever shown.
            new WindowInteropHelper(View.Window).EnsureHandle();
            tray.Visible=true;
            if (!mode.Blocked) Toggle(true);
            StartMonitoring();
            return app.Run();
        }

        void RefreshCharge()
        {
            if (exiting || !View.Window.IsVisible || chargeBusy) return;
            if (charge==ChargeState.Limited || charge==ChargeState.Full || charge==ChargeState.Calibrating)
                RequestCharge(ChargeRequest.Read,false);
        }
        async void RequestCharge(ChargeRequest request,bool connect)
        {
            if (exiting || chargeBusy) return;
            chargeTimer.Stop();
            chargeBusy=true;
            writingCharge=request!=ChargeRequest.Read;
            if (connect || writingCharge) View.DrawCharge(charge,true,writingCharge);
            charge=await Task.Run(delegate { return chargeLink.Send(request,connect); });
            chargeBusy=writingCharge=false;
            if (exiting) return;
            if (afterRefresh.HasValue) {
                var target=afterRefresh.Value;
                afterRefresh=null;
                if ((target==ChargeRequest.EnableLimit && charge==ChargeState.Full) ||
                    (target==ChargeRequest.RemoveLimit && charge==ChargeState.Limited)) {
                    RequestCharge(target,false);
                    return;
                }
            }
            View.DrawCharge(charge,false,false);
            if (View.Window.IsVisible && (charge==ChargeState.Limited || charge==ChargeState.Full ||
                charge==ChargeState.Calibrating)) chargeTimer.Start();
        }

        void Register()
        {
            IntPtr handle=new WindowInteropHelper(View.Window).Handle;
            HwndSource.FromHwnd(handle).AddHook(HandleMessage);
            int round=2, dark=1;
            DwmSetWindowAttribute(handle,33,ref round,4);
            DwmSetWindowAttribute(handle,20,ref dark,4);
            string[] ids={"5d3e9a59-e9d5-4b00-a6bd-ff34ff516548","a7ad8041-b45a-4cae-87a3-eecbb468a9e1",LidSwitch.ToString()};
            for(int i=0;i<ids.Length;i++) {
                Guid type=new Guid(ids[i]);
                powerTokens[i]=RegisterPowerSettingNotification(handle,ref type,0);
            }
        }

        // The DC policy is primary. Also request the system (not the screen)
        // stay awake on the UI thread. Never block explicit lid or sleep actions.
        void KeepAwake(bool enable)
        {
            if (enable==awake) return;
            if (SetThreadExecutionState(enable ? 0x80000001u : 0x80000000u)!=0) awake=enable;
            else error="자동 절전 방지를 위한 추가 요청을 Windows에서 거부했습니다.";
        }
        IntPtr HandleMessage(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled)
        {
            if (exiting) return IntPtr.Zero;
            if (msg==0x218) { // WM_POWERBROADCAST
                if (wp.ToInt64()==0x8013 && lp!=IntPtr.Zero &&
                    (Guid)Marshal.PtrToStructure(lp,typeof(Guid))==LidSwitch && Marshal.ReadInt32(lp,16)>=4) {
                    lidOpen=Marshal.ReadInt32(lp,20)!=0;
                    if (!lidOpen) KeepAwake(false);
                }
                if (wp.ToInt64()==4 || wp.ToInt64()==18 || wp.ToInt64()==7) {
                    KeepAwake(false);
                    meter.Reset();
                    usbTimer.Start();
                    if (wp.ToInt64()!=4) RefreshCharge();
                }
                pending.Start();
            }
            if (msg==0x219 && (wp.ToInt64()==7 || wp.ToInt64()==0x8000 || wp.ToInt64()==0x8004)) {
                usbTimer.Stop(); usbTimer.Start();
            }
            return IntPtr.Zero;
        }
        void ScanUsb()
        {
            if (scanning) { rescan=true; return; }
            scanning=true;
            var ui=View.Window.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate {
                var result=WindowsDevice.UsbAttached();
                if (!ui.HasShutdownStarted) ui.BeginInvoke(new Action(delegate {
                    scanning=false;
                    if (exiting) return;
                    drive=result;
                    if (!result.HasValue) error="외장 드라이브 연결 상태를 확인하지 못했습니다.";
                    else if (error=="외장 드라이브 연결 상태를 확인하지 못했습니다.") error="";
                    Poll();
                    if (rescan) { rescan=false; usbTimer.Start(); }
                }));
            });
        }
        public void Show()
        {
            if (exiting) return;
            var w=View.Window;
            w.Show(); w.WindowState=WindowState.Normal;
            tray.Visible=false;
            w.Activate();
            Poll();
        }
        void Hide()
        {
            if (exiting) return;
            tray.Visible=true;
            View.Window.Hide();
        }
        void Toggle(bool enabled)
        {
            if (working || exiting) return;
            working=true;
            try {
                error="";
                mode.Toggle(enabled);
                meter.Reset();
            } catch { error="상태 변경 중 오류가 발생했습니다."; mode.Recover(); }
            finally { working=false; }
            Poll();
            if (mode.Blocked || !String.IsNullOrEmpty(error)) { Show(); View.ShowDetails(true); }
        }
        void Poll()
        {
            if (working || exiting) return;
            working=true;
            try {
                Battery state=pc.Status();
                bool active=mode.Active;
                mode.Update(state);
                KeepAwake(mode.Active && state.OnBattery && state.Known && lidOpen);
                if (active!=mode.Active) meter.Reset();
                meter.Sample(DateTime.UtcNow,state);
                menuToggle.Text=mode.Blocked?"복원 재시도":mode.Armed?"오래 쓰기 끄기":"오래 쓰기 켜기";
                string status=mode.Blocked?"복원 필요":mode.Active?"켜짐":mode.Armed?"대기 중":"꺼짐";
                string tip="Orae · "+status+(state.Percent<0?"":"  "+state.Percent+"%")+
                    (meter.Watts>0?"  "+meter.Watts.ToString("0.00")+" W":"");
                if (tray.Text!=tip) tray.Text=tip;
                if (View.Window.IsVisible || !View.Window.IsLoaded)
                    View.Draw(state,meter,drive,error);
            } finally { working=false; }
        }
        void Closing(object sender,CancelEventArgs e)
        {
            if (exiting) return;
            if (!exitRequested) {
                // Alt+F4 and the taskbar close command. Hide after WPF cancels closing.
                e.Cancel=true;
                View.Window.Dispatcher.BeginInvoke(new Action(Hide));
                return;
            }
            if (working || writingCharge) { e.Cancel=true; return; }
            KeepAwake(false);
            mode.Recover();
            if (mode.Blocked) {
                Show();
                if (MessageBox.Show(View.Window,
                    "설정을 모두 복원하지 못했습니다.\n"+mode.Notice+"\n\n다시 실행하면 복원을 재시도합니다. 지금 종료할까요?",
                    "Orae",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) {
                    e.Cancel=true; return;
                }
            }
            exiting=true;
        }
        public void Shutdown()
        {
            if (exiting) return;
            exiting=true;
            KeepAwake(false);
            try { mode.Recover(); } catch { /* The durable journal is used on next launch. */ }
        }
        public void Dispose()
        {
            Shutdown();
            timer.Stop(); pending.Stop(); usbTimer.Stop(); chargeTimer.Stop();
            chargeLink.Dispose();
            foreach (var token in powerTokens) if (token!=IntPtr.Zero) UnregisterPowerSettingNotification(token);
            tray.Visible=false;
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
            icon.Dispose();
        }
    }
}

