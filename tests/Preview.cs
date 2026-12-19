using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Orae
{
    static class Preview
    {
        static void Render(Dashboard view,string tag)
        {
            var tree=(FrameworkElement)view.Window.Content;
            var size=new Size(view.Window.Width,view.Window.Height);
            tree.Measure(size); tree.Arrange(new Rect(size)); tree.UpdateLayout();
            int width=(int)Math.Ceiling(size.Width*1.5), height=(int)Math.Ceiling(size.Height*1.5);
            var bmp=new RenderTargetBitmap(width,height,144,144,PixelFormats.Pbgra32);
            bmp.Render(tree);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using(var f=File.Create(Path.Combine("obj",tag+".png"))) encoder.Save(f);
            Console.WriteLine("Rendered "+tag);
        }
        [STAThread]
        public static void Main()
        {
            try {
                var host=new Application();
                var d=new Fake();
                var mode=new Mode(d,new Recovery(Path.Combine(Path.GetTempPath(), "Orae"+Guid.NewGuid().ToString("N")+".test")));
                var screen=new Dashboard(mode);
                var meter=new Meter();
                d.State.OnBattery=false;
                screen.Draw(d.State,meter,true,"");
                Render(screen,"off");
                screen.DrawCharge(ChargeState.Limited,false,false);
                if (screen.Limit.IsChecked!=true || !screen.Limit.IsEnabled || screen.Switch.IsChecked!=false)
                    throw new Exception("Charge on, mode off expected");
                Render(screen,"limited");
                mode.Toggle(true);
                screen.DrawCharge(ChargeState.Full,false,false);
                screen.Draw(d.State,meter,false,"");
                if (screen.Limit.IsChecked!=false || !screen.Limit.IsEnabled || screen.Switch.IsChecked!=true)
                    throw new Exception("Charge off, mode armed expected");
                Render(screen,"waiting");
                d.State.OnBattery=true;
                mode.Update(d.State);
                DateTime time=DateTime.UtcNow;
                for(int i=0;i<=40;i++) {
                    d.State.LeftWh=40-4.86*i*15/3600;
                    meter.Sample(time.AddSeconds(i*15),d.State);
                }
                screen.Draw(d.State,meter,false,"");
                screen.DrawCharge(ChargeState.Limited,false,false);
                Render(screen,"on");
                d.State.Percent=25;
                meter.Reset();
                for(int j=0;j<=40;j++) {
                    d.State.LeftWh=12.5+4.86*(40-j)*15/3600;
                    meter.Sample(time.AddSeconds(j*15),d.State);
                }
                mode.Update(d.State);
                screen.Draw(d.State,meter,true,"");
                screen.DrawCharge(ChargeState.Unconfirmed,false,false);
                if (screen.Limit.IsEnabled || screen.Button("Connect").Visibility!=Visibility.Visible)
                    throw new Exception("Unconfirmed limit must require a fresh read");
                Render(screen,"dark");
                screen.ShowDetails(true);
                Render(screen,"details");
                mode.Toggle(false);
                host.Shutdown();
            } catch (Exception e) {Console.WriteLine(e.ToString());Environment.ExitCode=1;}
        }
    }
}
