using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Markup;

namespace Orae
{
    internal sealed class Dashboard
    {
        public readonly Window Window;
        public readonly ToggleButton Switch, Limit;
        readonly Mode mode;
        public T Find<T>(string name) where T : class { return (T)Window.FindName(name); }
        public Button Button(string name) { return Find<Button>(name); }
        TextBlock Text(string name) { return Find<TextBlock>(name); }
        static SolidColorBrush ColorOf(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze(); return b;
        }
        static readonly Brush Mint = ColorOf("#B4F6BB"), Muted = ColorOf("#A1B1AF"),
            White = ColorOf("#F3F7F4"), Amber = ColorOf("#F4CB8D"), Warning = ColorOf("#FFAB98");

        public Dashboard(Mode controller)
        {
            mode=controller;
            using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Orae.Main.xaml"))
                Window=(Window)XamlReader.Load(stream);
            Switch=Find<ToggleButton>("Switch");
            Limit=Find<ToggleButton>("Limit");
            Limit.Template=Switch.Template;
            DrawCharge(ChargeState.Disconnected,false,false);
            Button("Info").Click += delegate { ShowDetails(true); };
            Button("Back").Click += delegate { ShowDetails(false); };
            Window.PreviewKeyDown += delegate(object sender,System.Windows.Input.KeyEventArgs e) {
                if (e.Key==System.Windows.Input.Key.Escape && Find<Border>("Sheet").IsVisible) {
                    ShowDetails(false); e.Handled=true;
                }
            };
            Text("Details").Text =
                "80% 충전 제한은 AcerSense와 같은 기기 설정을 사용합니다. 연결을 누르고 관리자 권한을 승인하면 현재 값을 읽습니다. 스위치를 켜면 최대 80%, 끄면 최대 100%까지 충전합니다. 앱을 종료해도 선택은 유지됩니다.\n\n" +
                "연결한 동안 창을 열면 충전 한도를 다시 확인합니다. AcerSense에서 바꾼 값도 반영합니다. 두 앱의 표시가 다르면 AcerSense의 배터리 설정 화면을 다시 열어 보세요.\n\n" +
                "로그인할 때 자동으로 시작하면 트레이에서 오래 쓰기를 켭니다. 전원 어댑터가 연결되어 있으면 대기하고, 분리하면 적용합니다. 앱을 완전히 종료한 뒤 직접 실행할 때는 오래 쓰기가 꺼져 있습니다.\n\n" +
                "화면은 켤 때 한 번만 최대 50%로 맞춥니다. 이후 직접 바꾼 밝기는 유지합니다. 잔량이 30% 이하가 되면 Windows와 시스템 테마를 따르는 앱에 다크 모드를 요청합니다.\n\n" +
                "CPU는 순간적인 부스트를 유지하면서 효율을 우선합니다. Windows 동영상 재생도 절전 우선으로 바꿉니다. 영상 해상도와 브라우저 설정은 그대로 둡니다.\n\n" +
                "배터리에서 3분 동안 사용하지 않으면 화면만 꺼집니다. 덮개를 열어 두면 유휴 절전이 중지됩니다. 닫으면 작업과 연결이 멈출 수 있습니다. 절전 30분 뒤 최대 절전을 요청하며, 실제 시점은 Windows와 기기 상태에 따라 달라집니다.\n\n" +
                "최근 최대 10분 동안 사용한 배터리 에너지로 평균 전력을 계산합니다. 10%가 남을 때까지 같은 전력을 쓴다고 가정합니다. 작업 내용이 달라지면 예상 시간도 바뀝니다.\n\n" +
                "외장 드라이브는 연결 상태만 표시합니다. 필요 없다면 파일 작업을 마치고 안전하게 제거한 뒤 케이블을 뽑아 주세요.\n\n" +
                "× 또는 Alt+F4로 창을 닫아도 트레이에서 계속 실행합니다. 트레이의 Orae 아이콘을 우클릭하고 종료를 선택하면 오래 쓰기 설정을 복원하고 앱을 종료합니다. 비정상 종료 시에는 앱을 다시 열면 복원을 시도합니다. 복원 기록은 이 PC의 %LOCALAPPDATA%\\Orae 폴더에 잠시 저장됩니다.";
        }
        public void ShowDetails(bool open)
        {
            Find<Border>("Sheet").Visibility=open?Visibility.Visible:Visibility.Collapsed;
            Switch.IsTabStop=!open;
            Limit.IsTabStop=!open;
            Button("Connect").IsTabStop=!open;
            Button("Info").IsTabStop=!open;
            if (open) Button("Back").Focus(); else Switch.Focus();
        }

        public void DrawCharge(ChargeState state,bool busy,bool writing)
        {
            bool on=state==ChargeState.Limited, known=on || state==ChargeState.Full;
            bool first=state==ChargeState.Disconnected || state==ChargeState.Canceled;
            var action=Button("Connect");
            action.Visibility=known?Visibility.Collapsed:Visibility.Visible;
            action.IsEnabled=!busy && state!=ChargeState.Calibrating;
            action.ToolTip="Acer 충전 설정을 확인합니다. 새로 연결할 때 관리자 승인이 필요해요.";
            Find<StackPanel>("LimitPanel").Visibility=known?Visibility.Visible:Visibility.Collapsed;
            Limit.IsChecked=on;
            Limit.IsEnabled=known && !busy;
            Limit.ToolTip=on?"제한을 끄고 최대 100%까지 충전":"최대 80%까지만 충전";
            Text("LimitLabel").Text=writing?"변경 중":on?"켜짐":"꺼짐";
            Text("LimitLabel").Foreground=on?Mint:White;
            Find<System.Windows.Shapes.Path>("ChargeIcon").Stroke=on?Mint:Muted;
            Find<System.Windows.Shapes.Path>("Shield").Visibility=!busy && first?Visibility.Visible:Visibility.Collapsed;
            Text("ConnectLabel").Text=busy?"확인 중":first?"연결":state==ChargeState.Calibrating?"보정 중":
                state==ChargeState.Lost?"다시 연결":"다시 확인";
            string hint;
            switch (state) {
                case ChargeState.Disconnected: hint="관리자 승인 후 현재 한도를 확인해요."; break;
                case ChargeState.Canceled: hint="승인을 취소했어요. 설정은 그대로예요."; break;
                case ChargeState.Limited: hint="최대 80%까지 충전 · 종료 후에도 유지"; break;
                case ChargeState.Full: hint="최대 100%까지 충전 · 종료 후에도 유지"; break;
                case ChargeState.Calibrating: hint="배터리 보정이 끝나면 변경할 수 있어요."; break;
                case ChargeState.Unsupported: hint="호환되는 Acer 충전 기능을 찾지 못했어요."; break;
                case ChargeState.Unconfirmed: hint="변경 결과를 다시 확인해 주세요."; break;
                case ChargeState.Unreadable: hint="충전 한도를 읽을 수 없어요."; break;
                default: hint="기기와 연결하지 못했어요."; break;
            }
            Text("ChargeHint").Text=busy?(writing?"적용 후 충전 한도를 확인하고 있어요.":"기기에서 충전 한도를 읽고 있어요."):hint;
            Text("ChargeHint").Foreground=known || first || busy?Muted:Amber;
            Text("ChargeHint").ToolTip=Text("ChargeHint").Text;
        }
        static string FormatTime(double hours)
        {
            if (hours < 0) return "—";
            int minutes=(int)Math.Round(hours*60);
            if (minutes<60) return minutes+"분";
            return (minutes/60)+"시간 "+(minutes%60)+"분";
        }

        public void Draw(Battery b, Meter meter, bool? drive, string error)
        {
            bool on=mode.Armed, active=mode.Active;
            bool dc=b.Present && b.Known && b.OnBattery;
            var issue=String.IsNullOrEmpty(error) ? mode.Notice : error;
            Switch.IsChecked=on;
            Switch.IsEnabled=mode.Blocked || b.Present || on;
            Switch.ToolTip=mode.Blocked ? "저장된 설정 복원 재시도" : "배터리 모드 켜기 또는 끄기";
            Text("SwitchLabel").Text=mode.Blocked?"복원 재시도":active?"켜짐":on?"대기 중":"꺼짐";
            Text("SwitchLabel").Foreground=mode.Blocked ? Warning : on ? Mint : White;
            Text("Percent").Text=b.Percent<0 ? "—" : b.Percent+"%";
            var bar=Find<System.Windows.Shapes.Rectangle>("BatteryFill");
            bar.Width=16*Math.Max(0,Math.Min(100,b.Percent))/100.0;
            bar.Fill=b.Percent>=0 && b.Percent<=15 ? Amber : Mint;
            Find<System.Windows.Shapes.Ellipse>("Glow").Opacity=active?1.0:on?0.75:0.48;
            Text("ModeLine").Text=mode.Blocked?"원래 설정을 다시 불러와 주세요":
                !b.Present?"배터리를 찾지 못했어요":!b.Known?"전원 상태를 확인하는 중이에요":
                active?(mode.DarkPeriod?"전력 절약 중  ·  다크 모드":"배터리 전력 절약 중"):
                on? "전원을 분리하면 적용돼요":dc?"배터리 사용 중  ·  기본 설정":"전원 연결 중  ·  기본 설정";
            bool ready=dc && meter.Watts>0;
            Text("Runtime").Text=ready?FormatTime(meter.RemainingHours(b)):"—";
            Text("Power").Text=ready?meter.Watts.ToString("0.00")+" W":"—";
            Text("MeterLabel").Text=ready?"최근 "+Math.Max(2,(int)Math.Round(meter.Minutes))+"분 평균 전력":"평균 소비 전력";
            Text("Power").Foreground=ready && meter.Watts <= 4.97 ? Mint : White;
            string hint;
            if (!b.Present || !b.Known) hint="Windows에서 전원 정보를 확인할 수 없어요.";
            else if (!dc) hint="배터리로 2분 이상 사용하면 예상 시간이 표시돼요.";
            else if (!b.HasEnergy) hint="이 배터리는 남은 에너지 정보를 제공하지 않아요.";
            else if (!ready) hint="소비 전력 측정 중  ·  최소 2분이 필요해요.";
            else if (b.Percent<=10) hint="남겨 두기로 한 배터리 10%에 도달했어요.";
            else hint="7시간 목표  ·  80%에서 10%까지 평균 약 5 W";
            Text("Hint").Text=hint;
            Text("Drive").Text=drive==true?"연결됨 · 대기 중 전력 소모 가능":drive==false?"연결 안 됨":"확인 중";
            Text("Drive").Foreground=drive==true?Amber:Muted;
            Find<System.Windows.Shapes.Path>("DiskIcon").Stroke=drive==true?Amber:Muted;
            bool warn=!String.IsNullOrEmpty(issue);
            Text("Footer").Text=warn?(mode.Blocked?"복원할 항목이 남아 있어요.":"일부 설정을 확인해 주세요."):"창을 닫아도 트레이에서 계속 실행돼요.";
            Text("Footer").Foreground=warn?Amber:Muted;
            Text("DetailStatus").Foreground=warn?Amber:Mint;
            Text("DetailStatus").Text=warn?issue:(active?"현재 배터리 모드를 적용하고 있어요.":on?"어댑터를 분리하면 설정을 적용합니다.":"현재 오래 쓰기 모드는 꺼져 있습니다.");
            Button("Info").Content=warn?"확인하기  ›":"자세히  ›";
        }
    }
}

