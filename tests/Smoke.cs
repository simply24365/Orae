using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

// Run the shipping entry point from a folder containing only Orae.exe.
// Keep the window invisible. Exercise its lifecycle without toggling any settings.
static class Smoke
{
    static Window w;
    static int phase, ticks;
    static string error;
    static string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Orae","restore-v1.txt");

    static void Click(string name)
    {
        ((Button)w.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void Check(object sender,EventArgs e)
    {
        try {
            if (++ticks>50) throw new Exception("UI timed out: "+phase);
            if (w==null || !w.IsLoaded) return;
            if (((ToggleButton)w.FindName("Switch")).IsChecked!=false || File.Exists(file)) throw new Exception("Not off");
            if (phase==0 && w.IsVisible) {
                if (!((Button)w.FindName("Connect")).IsVisible || ((ToggleButton)w.FindName("Limit")).IsVisible)
                    throw new Exception("Charge controls must start disconnected");
                Console.WriteLine("Cold start: "+((TextBlock)w.FindName("Percent")).Text+" / "+((TextBlock)w.FindName("ModeLine")).Text);
                Click("Info");
                if (!((Border)w.FindName("Sheet")).IsVisible) throw new Exception("Detail view missing");
                Click("Back"); Click("Min");
                phase=1;
            }
            else if (phase==1 && !w.IsVisible) {
                Console.WriteLine("Tray minimize successful");
                using(var signal=EventWaitHandle.OpenExisting(@"Local\Orae-Swift-03ecaa8b-b5fe-461a-84dd-72e94c63c068-Show")) signal.Set();
                phase=2;
            }
            else if (phase==2 && w.IsVisible) {
                Console.WriteLine("Restore from tray and close: "+((TextBlock)w.FindName("Drive")).Text);
                Click("HideToTray");
                if (w.IsVisible || Application.Current.Dispatcher.HasShutdownStarted) throw new Exception("Close did not hide");
                phase=3;
                Application.Current.Shutdown(0);
            }
        }
        catch(Exception ex) { error=ex.ToString(); Application.Current.Shutdown(1); }
    }
    [STAThread] static int Main(string[] args)
    {
        if (File.Exists(file)) { Console.WriteLine("Existing rollback record; skipping smoke test."); return 1; }
        var path=Path.GetFullPath(args[0]);
        if (Directory.GetFiles(Path.GetDirectoryName(path)).Length!=1) return 1;
        var app=Assembly.LoadFile(path);
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Send,new Action(delegate {
            w=Application.Current.MainWindow;
            w.ShowInTaskbar=false; w.ShowActivated=false;
            w.Opacity=0; w.WindowStartupLocation=WindowStartupLocation.Manual;
            w.Top=-8000; w.Left=-8000;
            var t=new DispatcherTimer();
            t.Tick+=Check; t.Interval=TimeSpan.FromMilliseconds(120);
            t.Start();
        }));
        int result=(int)app.EntryPoint.Invoke(null,new object[] {new string[0]});
        Console.WriteLine("Status {0} / stage {1} / journal exists {2} / {3}",result,phase,File.Exists(file),error);
        return result==0 && phase==3 && !File.Exists(file) && error==null ? 0 : 1;
    }
}

