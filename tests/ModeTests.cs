using System;
using System.Collections.Generic;
using System.IO;

namespace Orae
{
    internal sealed class Fake : IDevice
    {
        public Battery State = new Battery { Known = true, Present = true, OnBattery = true, Percent = 80, Draining = true, FullWh = 50, LeftWh=40 };
        public Guid Plan { get; set; }
        public Guid Mode { get; set; }
        public Dictionary<string,uint> Values = new Dictionary<string,uint> {
            {"lid",1}, {"idle",300}, {"hibernate",2147483647}, {"display",300}, {"movie",1},
            {"cpu0",72},{"cpu1",72},{"level",87}
        };
        public int Brightness { get; set; }
        public Dictionary<string,int> Colors = new Dictionary<string,int> {{"AppsUseLightTheme",1},{"SystemUsesLightTheme",1}};
        public string FailWrite;
        public int Writes;
        public bool HighContrast { get; set; }
        public Fake() { Plan = Guid.NewGuid(); Mode = Policy.Efficiency; Brightness = 87; }
        public Battery Status() { return State; }
        public uint Read(Guid plan, Setting setting) { return Values[setting.Id]; }
        public void Write(Guid plan, Setting setting, uint value)
        {
            if (setting.Id == FailWrite) throw new UnauthorizedAccessException();
            Values[setting.Id]=value;
            Writes++;
        }
        public void Refresh(Guid plan) {}
        public int Theme(string id) { return Colors[id]; }
        public void ChangeTheme(string id,int value) { Colors[id]=value; }
        public void NotifyTheme() {}
    }

    static class ModeTests
    {
        static int count;
        static void Test(bool result,string name)
        {
            if (!result) throw new Exception("FAILED: "+name);
            count++; Console.WriteLine("ok  "+name);
        }
        public static void Main()
        {
            string folder = Path.Combine(Path.GetTempPath(), "Orae-test-" + Guid.NewGuid().ToString("N"));
            var store = new Recovery(Path.Combine(folder,"rollback.txt"));
            try {
                var d=new Fake(); d.State.OnBattery=false;
                var app=new Mode(d,store); app.Recover();
                Test(!app.Armed && !store.Exists && d.Writes==0,"cold start, no writes");
                app.Toggle(true);
                Test(app.Armed && !app.Active && !store.Exists && d.Writes==0,"AC waits, no writes");
                d.State.OnBattery=true; app.Update(d.State);
                Test(app.Active && store.Exists && store.Load().Plan==d.Plan,"DC start and durable journal");
                Test(d.Brightness==50 && d.Values["level"]==50 && d.Values["display"]==180,"first brightness cap");
                Test(d.Values["idle"]==0 && d.Values["hibernate"]==1800 && d.Values["lid"]==1,"lid sleep, no idle sleep, 30 min");
                Test(d.Values["cpu1"]==82 && d.Values["cpu0"]==82 && d.Values["movie"]==2,"CPU and video");
                d.Brightness=65; d.Values["level"]=65;
                d.State.Percent=31; app.Update(d.State);
                Test(d.Brightness==65 && d.Theme("AppsUseLightTheme")==1,"manual brightness respected, still light at 31");
                d.State.Percent=30; app.Update(d.State);
                Test(d.Theme("AppsUseLightTheme")==0 && d.Theme("SystemUsesLightTheme")==0,"both themes at 30");
                d.State.Percent=32; app.Update(d.State);
                Test(d.Theme("AppsUseLightTheme")==1 && d.Values["idle"]==0,"restore only themes above 30");
                d.State.Percent=20; app.Update(d.State);
                d.State.OnBattery=false; app.Update(d.State);
                Test(app.Armed && !app.Active && !store.Exists && d.Values["hibernate"]==2147483647 && d.Theme("AppsUseLightTheme")==1,"reconnect restores DC policy and theme");
                Test(d.Values["level"]==65 && d.Brightness==65,"no AC panel writes");
                app.Toggle(false);
                Test(!app.Armed && !app.Active && !app.Blocked,"off");
                d=new Fake(); d.State.Percent=20; d.Colors["AppsUseLightTheme"]=-1; d.Mode=Policy.Performance;
                d.Brightness=33; d.Values["level"]=33; d.Values["cpu1"]=90;
                app=new Mode(d,store); app.Toggle(true);
                Test(d.Mode==Policy.Efficiency && d.Values["cpu1"]==90 && d.Brightness==33,"dimmer setting and higher efficiency kept");
                d.Values["display"]=75; d.Colors["SystemUsesLightTheme"]=1;
                var reboot=new Mode(d,store); reboot.Recover();
                Test(!reboot.Armed && !store.Exists && d.Values["idle"]==300 && d.Theme("AppsUseLightTheme")==-1 && d.Mode==Policy.Performance,"recover after killed process");
                Test(d.Values["display"]==75 && d.Theme("SystemUsesLightTheme")==1,"independent changes retained");
                d=new Fake(); d.FailWrite="hibernate"; app=new Mode(d,store); app.Toggle(true);
                Test(!app.Active && !app.Armed && !store.Exists && d.Values["idle"]==300,"roll back failed core write");
                d=new Fake(); d.FailWrite="cpu0"; app=new Mode(d,store); app.Toggle(true);
                Test(app.Active && app.Notice.Length>0 && d.Values["cpu0"]==72,"report optional feature failure");
                d.FailWrite="idle"; app.Toggle(false);
                Test(!app.Active && app.Blocked && store.Exists && store.Load().Changes.Count==1,"keep failed restore in journal");
                d.FailWrite=null; app.Recover();
                Test(!app.Blocked && !store.Exists && d.Values["idle"]==300 && d.Brightness==87,"retry restore");
                d=new Fake(); d.HighContrast=true; d.State.Percent=25; app=new Mode(d,store); app.Toggle(true);
                Test(d.Theme("SystemUsesLightTheme")==1 && d.Theme("AppsUseLightTheme")==1,"preserve high contrast");
                d.Plan=Guid.NewGuid(); app.Update(d.State);
                Test(!app.Armed && !store.Exists,"stop on power plan change");
                d=new Fake(); d.State.Percent=30; d.Values["lid"]=0; d.Values["display"]=90;
                app=new Mode(d,store); app.Toggle(true);
                Test(d.Values["lid"]==1 && d.Values["display"]==90 && d.Theme("AppsUseLightTheme")==0,
                    "activate below threshold, lid action and shorter display timeout");
                int writes=d.Writes;
                for (int i=0;i<200;i++) app.Update(d.State);
                Test(d.Writes==writes,"no repeated policy writes");
                d.State.Known=false; app.Update(d.State);
                Test(app.Active && d.Writes==writes,"ignore transient unknown supply");
                d.State.Known=true; app.Toggle(false);
                Test(d.Values["lid"]==0 && d.Values["idle"]==300 && d.Brightness==87 && d.Theme("AppsUseLightTheme")==1,"normal off restores exact original state");
                d=new Fake(); app=new Mode(d,store);
                for (int i=0;i<3;i++) {
                    d.State.OnBattery=false; app.Toggle(true);
                    d.State.OnBattery=true; app.Update(d.State);
                    d.State.Percent=29; app.Update(d.State);
                    d.State.OnBattery=false; app.Update(d.State);
                    d.State.Percent=80; d.State.OnBattery=true; app.Update(d.State);
                    app.Toggle(false);
                }
                Test(!app.Armed && d.Values["idle"]==300 && d.Theme("SystemUsesLightTheme")==1 && !store.Exists, "repeat AC and DC cycles");
                int w=d.Writes; File.WriteAllText(store.FileName,"ORAE-1\n"+d.Plan+"\ninvalid 7 8\n");
                app=new Mode(d,store); app.Recover();
                Test(app.Blocked && store.Exists && d.Writes==w,"reject invalid journal");
                File.Delete(store.FileName);
                var meter=new Meter(); var start=DateTime.UtcNow;
                for(int i=0;i<=12;i++){
                    d.State.LeftWh=40-5.0*i*15/3600;
                    meter.Sample(start.AddSeconds(15*i),d.State);
                    if(i==7) Test(meter.Watts==0,"insufficient data");
                }
                Test(Math.Abs(meter.Watts-5)<0.00001 && Math.Abs(meter.RemainingHours(d.State)-6.95)<0.001,"meter in W and reserve 10 percent");
                meter.Sample(start.AddHours(2),d.State);
                Test(meter.Watts==0,"reset on sleep gap");
                d.State.OnBattery=false; meter.Sample(start.AddHours(2.01),d.State);
                Test(meter.RemainingHours(d.State)<0,"no estimate on AC");
                Console.WriteLine(count+" checks passed.");
            } finally {
                if (store.Exists) File.Delete(store.FileName);
                if (Directory.Exists(folder)) Directory.Delete(folder,false);
            }
        }
    }
}
