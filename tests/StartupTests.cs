using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Orae
{
    // Exercise sign-in on a fake battery and an isolated recovery journal.
    static class StartupTests
    {
        static T Field<T>(Shell shell,string name)
        {
            return (T)typeof(Shell).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(shell);
        }
        static void Check(bool ok,string message)
        {
            if (!ok) throw new Exception(message);
        }
        [STAThread] static int Main(string[] args)
        {
            bool dc=args[0]=="dc";
            var pc=new Fake();
            pc.State.OnBattery=dc;
            var file=Path.Combine(Path.GetTempPath(),"Orae-"+Guid.NewGuid().ToString("N")+".test");
            var store=new Recovery(file);
            var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
            int stage=0, ticks=0;
            using (var shell=new Shell(pc,store)) {
                var w=app.MainWindow=shell.View.Window;
                w.Opacity=0; w.ShowActivated=false; w.ShowInTaskbar=false;
                var tray=Field<Forms.NotifyIcon>(shell,"tray");
                var quit=tray.ContextMenuStrip.Items[tray.ContextMenuStrip.Items.Count-1];
                Check(quit.Text=="종료","Tray exit menu missing");
                var poll=Field<DispatcherTimer>(shell,"timer");
                var mode=Field<Mode>(shell,"mode");
                var check=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(90) };
                check.Tick+=delegate {
                    try {
                        Check(++ticks<40,"Startup timed out");
                        if (stage==0) {
                            Check(!w.IsVisible && tray.Visible,"Startup must stay in the tray");
                            Check(new WindowInteropHelper(w).Handle!=IntPtr.Zero && poll.IsEnabled,"Missing power monitoring");
                            Check(mode.Armed && mode.Active==dc && dc==store.Exists,"Wrong startup state");
                            Check(!Field<DispatcherTimer>(shell,"chargeTimer").IsEnabled,"Unexpected charge polling");
                            if (dc) {
                                Check(pc.Brightness==50,"Battery settings not applied");
                                stage=3;
                                quit.PerformClick(); // exit without opening the window
                                return;
                            }
                            Check(pc.Writes==0 && pc.Brightness==87,"AC must leave settings alone");
                            pc.State.OnBattery=true;
                            poll.Interval=TimeSpan.FromMilliseconds(35);
                            stage=1;
                        } else if (stage==1 && mode.Active) {
                            Check(store.Exists && !w.IsVisible && pc.Brightness==50,"AC to battery in tray failed");
                            shell.Show();
                            Check(w.IsVisible && !tray.Visible && shell.View.Switch.IsChecked==true,"Open active tray window");
                            Check(((TextBlock)w.FindName("SwitchLabel")).Text=="켜짐","Wrong dashboard status");
                            shell.View.Button("HideToTray").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Check(!w.IsVisible && tray.Visible && mode.Active && store.Exists && pc.Brightness==50,
                                "Closing the dashboard must preserve the active mode");
                            shell.Show();
                            w.Close(); // Alt+F4 / taskbar close
                            stage=2;
                        } else if (stage==2 && !w.IsVisible) {
                            Check(tray.Visible && mode.Active && store.Exists && poll.IsEnabled,"System close lost tray state");
                            pc.State.OnBattery=false;
                            stage=4;
                        } else if (stage==4 && !mode.Active) {
                            Check(mode.Armed && !store.Exists,"AC reconnect must restore and wait");
                            stage=3;
                            quit.PerformClick();
                        }
                    } catch (Exception e) {
                        Console.WriteLine(e);
                        app.Shutdown(1);
                    }
                };
                check.Start();
                int result=shell.Run(app,true);
                check.Stop();
                Check(result==0 && stage==3 && !store.Exists,"Failed sign-in life cycle");
                Check(pc.Values["idle"]==300 && pc.Values["display"]==300,"Exit did not restore settings");
                Console.WriteLine("Startup {0}: hidden, armed, monitoring, restore OK",args[0]);
            }
            return 0;
        }
    }
}
