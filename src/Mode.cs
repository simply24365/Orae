using System;
using System.Collections.Generic;
using System.IO;

namespace Orae
{
    internal sealed class Mode
    {
        readonly IDevice pc;
        readonly Recovery recovery;
        readonly List<string> notes = new List<string>();
        Snapshot session;
        bool darkPeriod, blocked;
        public bool Armed { get; private set; }
        public bool Active { get { return session != null && !blocked && Armed; } }
        public bool Blocked { get { return blocked; } }
        public string Notice { get { return String.Join(" · ", notes.ToArray()); } }
        public Mode(IDevice device, Recovery store) { pc = device; recovery = store; }
        public bool DarkPeriod { get { return darkPeriod; } }
        public bool HasChanges { get { return session != null || recovery.Exists; } }

        static long Number(Guid mode)
        {
            if (mode == Guid.Empty) return 0;
            if (mode == Policy.Efficiency) return 1;
            if (mode == Policy.Performance) return 2;
            throw new InvalidDataException();
        }
        static Guid ModeGuid(long value)
        {
            return value == 1 ? Policy.Efficiency : value == 2 ? Policy.Performance : Guid.Empty;
        }
        void Warn(string message) { if (!notes.Contains(message)) notes.Add(message); }

        public void Recover()
        {
            Armed = false;
            notes.Clear();
            if (session == null) {
                try { session = recovery.Load(); }
                catch { blocked = true; Warn("복원 기록을 읽을 수 없습니다. " + recovery.FileName); return; }
            }
            if (session == null) { blocked = false; return; }
            Restore(false);
        }

        public void Toggle(bool on)
        {
            if (blocked || !on) { Recover(); return; }
            if (Armed) return;
            if (recovery.Exists) { Recover(); if (blocked) return; }
            Armed = true;
            notes.Clear();
            Update(pc.Status());
        }

        public void Update(Battery state)
        {
            if (!Armed || blocked || !state.Known) return;
            try {
                if (!state.OnBattery || !state.Present) {
                    if (session != null) Restore(false);
                    return;
                }
                if (session == null) Start(state);
                else if (session.Plan != pc.Plan) {
                    Armed = false;
                    Restore(false);
                    Warn("전원 관리 옵션이 바뀌어 모드를 껐습니다.");
                    return;
                }
                if (!Active || state.Percent < 0) return;
                bool wantDark = state.Percent <= 30 && !pc.HighContrast;
                if (wantDark && !darkPeriod) {
                    int index = session.Changes.Count;
                    PrepareTheme(session);
                    recovery.Save(session);
                    ApplyFrom(index);
                    darkPeriod = true;
                } else if (!wantDark && darkPeriod) Restore(true);
            } catch {
                Armed = false;
                Warn("적용을 중단하고 원래 설정으로 되돌렸습니다.");
                if (session != null) Restore(false);
            }
        }

        void PrepareTheme(Snapshot s)
        {
            foreach (string name in new[] { "AppsUseLightTheme", "SystemUsesLightTheme" }) {
                try { s.Add(name, pc.Theme(name), 0); }
                catch { Warn("다크 모드 설정을 읽을 수 없습니다."); }
            }
        }

        void Start(Battery state)
        {
            notes.Clear();
            var initial = new Snapshot { Plan = pc.Plan };
            bool cpu = true;
            try { initial.Add("mode", Number(pc.Mode), 1); }
            catch { cpu = false; Warn("전원 모드 변경이 지원되지 않습니다."); }
            int brightness = -1;
            try { brightness = pc.Brightness; }
            catch { Warn("밝기는 직접 조절해 주세요."); }
            foreach (var item in Policy.Settings) {
                if (item.Overlay && !cpu) continue;
                try {
                    uint before = pc.Read(initial.Plan,item);
                    long target = before;
                    switch (item.Id) {
                        case "lid": target = 1; break; // sleep by user action
                        case "idle": target = 0; break; // no idle sleep while open
                        case "hibernate": target = 1800; break;
                        case "display": target = before == 0 ? 180 : Math.Min(before,180u); break;
                        case "movie": target = 2; break;
                        case "cpu0": case "cpu1": target = Math.Max(82u,before); break;
                        case "level": if (brightness > 50) target = Math.Min(50u,before); break;
                    }
                    initial.Add(item.Id, before, target);
                } catch {
                    if (item.Id == "lid" || item.Id == "idle" || item.Id == "hibernate") {
                        Warn(item.Label + " 확인 실패"); throw;
                    }
                    Warn(item.Label + " 미지원");
                }
            }
            if (brightness > 50) initial.Add("panel",brightness,50);
            bool dark = state.Percent >= 0 && state.Percent <= 30 && !pc.HighContrast;
            if (dark) PrepareTheme(initial);
            // A power cable can be connected during WMI discovery.
            var now = pc.Status();
            if (!now.Known || !now.OnBattery || !now.Present || pc.Plan != initial.Plan) return;
            recovery.Save(initial);
            session = initial;
            ApplyFrom(0);
            darkPeriod = dark;
        }

        long Read(Change row)
        {
            if (row.Id == "mode") return Number(pc.Mode);
            if (row.Id == "panel") return pc.Brightness;
            if (row.IsTheme) return pc.Theme(row.Id);
            return pc.Read(session.Plan,Policy.Find(row.Id));
        }

        void Write(Change row, long value)
        {
            if (row.Id == "mode") pc.Mode = ModeGuid(value);
            else if (row.Id == "panel") pc.Brightness = (int)value;
            else if (row.IsTheme) pc.ChangeTheme(row.Id,(int)value);
            else pc.Write(session.Plan,Policy.Find(row.Id),(uint)value);
        }

        void ApplyFrom(int index)
        {
            bool refresh = false, theme = false;
            for (int i = index; i < session.Changes.Count; ++i) {
                var row = session.Changes[i];
                try {
                    if (row.Id == "panel" || row.IsTheme) continue;
                    if (Read(row) != row.Before) continue;
                    Write(row,row.Applied);
                    refresh = true;
                    if (Read(row) != row.Applied) throw new InvalidOperationException();
                } catch {
                    Warn(row.Label + " 적용 실패");
                    if (row.Id == "idle" || row.Id == "lid" || row.Id == "hibernate" || row.Id == "mode") throw;
                }
            }
            if (refresh) pc.Refresh(session.Plan);
            var supply = pc.Status();
            if (!supply.OnBattery || !supply.Known || pc.Plan != session.Plan) {
                Restore(false);
                return;
            }
            for (int i = index; i < session.Changes.Count; ++i) {
                var row = session.Changes[i];
                try {
                    if (row.Id == "panel") {
                        if (pc.Brightness > 50) Write(row,50);
                    } else if (row.IsTheme && Read(row) == row.Before) {
                        Write(row,0);
                        theme = true;
                    }
                } catch { Warn(row.Label + " 적용 실패"); }
            }
            if (theme) pc.NotifyTheme();
        }

        // Restore only settings still equal to our own value. A deliberate
        // brightness adjustment or later user policy always wins.
        void Restore(bool themesOnly)
        {
            if (session == null) return;
            var remaining = new List<Change>();
            var done = new List<Change>();
            bool theme = false, failed = false;
            Change panel = null;
            foreach (var change in session.Changes) {
                if (themesOnly && !change.IsTheme) { remaining.Add(change); continue; }
                if (change.Id == "panel") { panel = change; continue; }
                try {
                    long live = Read(change);
                    if (live == change.Applied) {
                        Write(change,change.Before);
                        if (Read(change) != change.Before) throw new InvalidOperationException();
                        if (change.IsTheme) theme = true;
                    }
                    if (!change.IsTheme) done.Add(change);
                } catch {
                    failed = true;
                    remaining.Add(change);
                    Warn(change.Label + " 복원 실패");
                }
            }
            if (done.Count != 0) {
                try { pc.Refresh(session.Plan); }
                catch { failed = true; remaining.AddRange(done); Warn("전원 설정 갱신 실패"); }
            }
            if (panel != null) {
                try {
                    var now = pc.Status();
                    if (!now.Known) throw new InvalidOperationException();
                    if (now.OnBattery && pc.Plan == session.Plan && pc.Brightness == panel.Applied)
                        Write(panel,panel.Before);
                } catch {
                    failed = true; remaining.Add(panel); Warn("밝기 복원 실패");
                }
            }
            if (theme) pc.NotifyTheme();
            try { recovery.Save(new Snapshot { Plan=session.Plan, Changes=remaining }); }
            catch { failed = true; Warn("복원 기록 갱신 실패"); }
            session.Changes = remaining;
            darkPeriod = false;
            if (!themesOnly && !failed) session = null;
            blocked = failed;
            if (failed) { Armed = false; Warn("복원을 다시 시도해 주세요."); }
            else if (!themesOnly && Armed) notes.Clear();
        }
    }
}

