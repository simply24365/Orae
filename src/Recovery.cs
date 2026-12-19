using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Orae
{
    internal sealed class Change
    {
        public string Id;
        public long Before, Applied;
        public bool IsTheme { get { return Policy.IsTheme(Id); } }
        public string Label
        {
            get {
                if (IsTheme) return "다크 모드";
                if (Id == "panel") return "화면 밝기";
                if (Id == "mode") return "전원 모드";
                return Policy.Find(Id).Label;
            }
        }
        public bool Valid()
        {
            if (Before == Applied) return false;
            if (Id == "mode") return (Before == 0 || Before == 2) && Applied == 1;
            if (IsTheme) return (Before == 1 || Before == -1) && Applied == 0;
            if (Id == "panel") return Before > 50 && Before <= 100 && Applied == 50;
            var setting = Policy.Find(Id);
            return setting != null && Before >= 0 && Before <= setting.Maximum && Applied >= 0 && Applied <= setting.Maximum;
        }
    }

    internal sealed class Snapshot
    {
        public Guid Plan;
        public List<Change> Changes = new List<Change>();
        public void Add(string id, long old, long target)
        {
            if (old == target) return;
            var item = new Change { Id = id, Before = old, Applied = target };
            if (!item.Valid() || Changes.Exists(delegate(Change c) { return c.Id == id; })) throw new InvalidDataException();
            Changes.Add(item);
        }
    }

    // Save the exact writes before touching Windows. No executable commands,
    // arbitrary registry paths, or user-supplied setting GUIDs are accepted.
    internal sealed class Recovery
    {
        public readonly string FileName;
        public Recovery(string fileName) { FileName = fileName; }
        public bool Exists { get { return File.Exists(FileName); } }

        public void Save(Snapshot snapshot)
        {
            if (snapshot == null || snapshot.Changes.Count == 0) {
                if (Exists) File.Delete(FileName);
                return;
            }
            string folder = Path.GetDirectoryName(FileName);
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, Path.GetRandomFileName());
            try {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) {
                    writer.WriteLine("ORAE-1");
                    writer.WriteLine(snapshot.Plan.ToString("D"));
                    foreach (var row in snapshot.Changes) {
                        if (!row.Valid()) throw new InvalidDataException();
                        writer.WriteLine(String.Format(CultureInfo.InvariantCulture,"{0} {1} {2}",row.Id,row.Before,row.Applied));
                    }
                    writer.Flush();
                    stream.Flush(true);
                }
                if (Exists) File.Replace(temp, FileName, null);
                else File.Move(temp, FileName);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        public Snapshot Load()
        {
            if (!Exists) return null;
            if (new FileInfo(FileName).Length > 4096) throw new InvalidDataException();
            var lines = File.ReadAllLines(FileName);
            var snap = new Snapshot();
            if (lines.Length < 3 || lines[0] != "ORAE-1" || !Guid.TryParseExact(lines[1], "D", out snap.Plan) || snap.Plan == Guid.Empty
                || snap.Plan == Policy.Efficiency || snap.Plan == Policy.Performance) throw new InvalidDataException();
            for (int i = 2; i < lines.Length; i++) {
                string[] fields = lines[i].Split(' ');
                long before, applied;
                if (fields.Length != 3 || !Int64.TryParse(fields[1],NumberStyles.Integer,CultureInfo.InvariantCulture,out before)
                    || !Int64.TryParse(fields[2],NumberStyles.Integer,CultureInfo.InvariantCulture,out applied) || before == applied)
                    throw new InvalidDataException();
                snap.Add(fields[0], before, applied);
            }
            return snap;
        }
    }

    internal sealed class Meter
    {
        class Point { public DateTime Time; public double Left; }
        readonly Queue<Point> samples = new Queue<Point>();
        DateTime last;
        double lastWh;
        public double Watts { get; private set; }
        public double Minutes { get; private set; }
        public void Reset()
        {
            samples.Clear();
            Minutes = Watts = 0;
        }
        public void Sample(DateTime utc, Battery state)
        {
            if (!state.Known || !state.OnBattery || !state.HasEnergy) { Reset(); return; }
            double secs = (utc-last).TotalSeconds;
            if (samples.Count != 0 && (secs < 0 || secs > 75 || state.LeftWh > lastWh + 0.15 ||
                lastWh - state.LeftWh > 0.1 + 120 * secs / 3600)) Reset();
            if (samples.Count != 0 && secs < 8) return;
            last = utc;
            lastWh = state.LeftWh;
            samples.Enqueue(new Point { Time = utc, Left = state.LeftWh });
            while ((utc - samples.Peek().Time).TotalMinutes > 10.01) samples.Dequeue();
            var first = samples.Peek();
            Minutes = (utc-first.Time).TotalMinutes;
            double average = Minutes < 2 ? 0 : (first.Left-state.LeftWh)*60 / Minutes;
            Watts = average > 0.3 && average < 150 ? average : 0;
        }
        public double RemainingHours(Battery b)
        {
            if (Watts <= 0 || !b.HasEnergy || !b.OnBattery) return -1;
            return Math.Max(0, b.LeftWh - 0.1*b.FullWh) / Watts;
        }
    }
}

