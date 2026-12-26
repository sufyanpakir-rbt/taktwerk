using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Taktwerk
{
    public enum Risk { Low, Medium, High }
    public enum Restart { None, SignOut, Reboot }
    public enum Area { Windows, Network, Debloat, Gpu, Extras }
    public enum State { Off, On, Mixed, Unavailable, Action }

    /// <summary>One-time action without undo, for example cleanup.</summary>
    public abstract class OneShot
    {
        public abstract List<Change> Preview(ISystem s);
        public abstract string Run(ISystem s);
    }

    public class Tweak
    {
        public string Id, Group, Name, Description, Note;
        /// <summary>Functions with the same choice exclude each other and share one backup.</summary>
        public string Choice;
        public string BackupId { get { return Choice ?? Id; } }
        public Area Area;
        public Risk Risk;
        public Restart Restart;
        public bool Admin;
        public int MinBuild;
        public Func<ISystem, string> Blocker;
        public Func<ISystem, List<Operation>> Operations;
        public Func<ISystem, List<Operation>> RevertOperations;
        public OneShot Action;

        public string BlockedReason(ISystem s)
        {
            if (s.Build < MinBuild) return MinBuild >= 22000 ? "Only available from Windows 11." : "Your Windows version is too old for this.";
            return Blocker == null ? null : Blocker(s);
        }
    }

    public class Change
    {
        public string Target { get; set; }
        public string Before { get; set; }
        public string After { get; set; }
        public bool Differs { get; set; }
    }

    public class Outcome
    {
        public bool Ok;
        public bool Test;
        public string Message;
        public List<Change> Changes = new List<Change>();

        public static Outcome Fail(bool test, string msg) { return new Outcome { Ok = false, Test = test, Message = msg }; }
    }

    public class TweakStatus
    {
        public State State;
        public bool HasBackup;
        public string Reason;
    }

    // ------------------------------------------------------------------ Journal

    public class Saved { public string Key { get; set; } public string State { get; set; } }

    public class Entry
    {
        public string TweakId { get; set; }
        public string Name { get; set; }
        public string AppliedAt { get; set; }
        public List<Saved> Values { get; set; }
    }

    /// <summary>Old values per function. Written before anything on the system changes.</summary>
    public class Journal
    {
        readonly string _file;
        readonly List<Entry> _entries = new List<Entry>();
        volatile Entry[] _published = new Entry[0];
        public string Warning { get; private set; }

        public Journal(string folder)
        {
            Directory.CreateDirectory(folder);
            _file = Path.Combine(folder, "journal.json");
            if (!File.Exists(_file)) return;
            try
            {
                var list = new JavaScriptSerializer().Deserialize<List<Entry>>(File.ReadAllText(_file, Encoding.UTF8));
                if (list == null || list.Any(e => e == null || e.TweakId == null || e.Values == null || e.Values.Any(v => v == null || v.Key == null || v.State == null)))
                    throw new FormatException();
                _entries.AddRange(list);
                _published = _entries.ToArray();
            }
            catch (Exception ex)
            {
                if (!(ex is ArgumentException || ex is InvalidOperationException || ex is FormatException)) throw;
                string broken = Path.Combine(folder, "journal.defekt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
                File.Move(_file, broken);
                Warning = "The journal was damaged and has been set aside: " + broken;
            }
        }

        /// <summary>Current state for the UI. It reads this while writing happens in the background.</summary>
        public IList<Entry> All { get { return _published.ToList(); } }
        public Entry Find(string id) { return _entries.FirstOrDefault(e => e.TweakId == id); }

        /// <summary>Remembers old values. Values that are already backed up stay, because they are the original.</summary>
        public List<string> Remember(Tweak t, IEnumerable<Saved> values)
        {
            var e = Find(t.BackupId);
            bool isNew = e == null;
            if (isNew)
            {
                e = new Entry { TweakId = t.BackupId, Values = new List<Saved>() };
                _entries.Add(e);
            }
            e.Name = t.Name;
            e.AppliedAt = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
            var added = new List<string>();
            foreach (var v in values)
            {
                if (e.Values.Any(x => x.Key == v.Key)) continue;
                e.Values.Add(v);
                added.Add(v.Key);
            }
            try { Save(); }
            catch (JournalException)
            {
                e.Values.RemoveAll(v => added.Contains(v.Key));
                if (isNew) _entries.Remove(e);
                throw;
            }
            return added;
        }

        public void Forget(string id, IEnumerable<string> keys)
        {
            var e = Find(id);
            if (e == null) return;
            var gone = new HashSet<string>(keys);
            e.Values.RemoveAll(v => gone.Contains(v.Key));
            if (e.Values.Count == 0) _entries.Remove(e);
            Save();
        }

        /// <summary>Antivirus software and the search index sometimes hold files briefly, so there are several attempts.</summary>
        void Save()
        {
            string tmp = _file + ".neu";
            string text = new JavaScriptSerializer().Serialize(_entries);
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.WriteAllText(tmp, text, new UTF8Encoding(false));
                    if (File.Exists(_file)) File.Replace(tmp, _file, null);
                    else File.Move(tmp, _file);
                    _published = _entries.ToArray();
                    return;
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    if (attempt == 12) throw new JournalException(ex);
                    Thread.Sleep(20 * attempt);
                }
            }
        }
    }

    public class JournalException : Exception
    {
        public JournalException(Exception inner) : base("The journal cannot be saved: " + inner.Message, inner) { }
    }

    // ------------------------------------------------------------------ Engine

    public class Engine
    {
        readonly ISystem _sys;
        readonly ISystem _view;
        readonly Journal _journal;
        readonly object _gate = new object();

        class Step { public Operation Op; public string Before; }

        public Engine(ISystem sys, Journal journal)
        {
            _sys = sys;
            _view = new ReadOnlySystem(sys);
            _journal = journal;
        }

        public ISystem View { get { return _view; } }
        public Journal Journal { get { return _journal; } }

        static List<Operation> Possible(List<Operation> ops, ISystem s, out string reason)
        {
            reason = null;
            var ok = new List<Operation>();
            foreach (var op in ops)
            {
                string why = op.Unavailable(s);
                if (why == null) ok.Add(op);
                else if (reason == null) reason = why;
            }
            return ok;
        }

        public TweakStatus Status(Tweak t)
        {
            lock (_gate)
            {
                var st = new TweakStatus { HasBackup = _journal.Find(t.BackupId) != null };
                st.Reason = t.BlockedReason(_view);
                if (t.Action != null) { st.State = st.Reason == null ? State.Action : State.Unavailable; return st; }
                if (st.Reason != null) { st.State = State.Unavailable; return st; }
                string why;
                var ops = Possible(t.Operations(_view), _view, out why);
                if (ops.Count == 0) { st.State = State.Unavailable; st.Reason = why ?? "Not present on this PC."; return st; }
                int on = ops.Count(o => o.IsApplied(o.Read(_view)));
                st.State = on == ops.Count ? State.On : on == 0 ? State.Off : State.Mixed;
                if (t.Choice != null && on == 0) st.HasBackup = false;   // belongs to a different choice
                return st;
            }
        }

        public Outcome Apply(Tweak t, bool test)
        {
            lock (_gate)
            {
                ISystem s = test ? _view : _sys;
                string blocked = t.BlockedReason(s);
                if (blocked != null) return Outcome.Fail(test, blocked);
                if (!test && t.Admin && !s.IsAdmin) return Outcome.Fail(test, "This needs administrator rights.");
                if (t.Action != null) return RunAction(t, s, test);

                string why;
                var plan = Possible(t.Operations(s), s, out why).Select(o => new Step { Op = o, Before = o.Read(s) }).ToList();
                if (plan.Count == 0) return Outcome.Fail(test, why ?? "Not present on this PC.");

                var result = new Outcome { Ok = true, Test = test };
                result.Changes = plan.Select(p => new Change
                {
                    Target = p.Op.Target, Before = p.Op.ShowState(p.Before), After = p.Op.ShowDesired(p.Before),
                    Differs = !p.Op.IsApplied(p.Before)
                }).ToList();

                var todo = plan.Where(p => !p.Op.IsApplied(p.Before)).ToList();
                if (todo.Count == 0) { result.Message = "Already set this way."; return result; }
                if (test) { result.Message = Count(todo.Count) + " planned. Nothing was changed."; return result; }

                if (todo.Any(p => !p.Op.CanRestore(p.Before)))
                    return Outcome.Fail(false, "An old value cannot be backed up. Nothing was changed.");

                List<string> added;
                var earlier = _journal.Find(t.BackupId);
                string earlierName = earlier == null ? null : earlier.Name;
                try { added = _journal.Remember(t, todo.Select(p => new Saved { Key = p.Op.Key, State = p.Before })); }
                catch (JournalException ex) { return Outcome.Fail(false, ex.Message + " Nothing was changed."); }
                var done = new List<Step>();
                try
                {
                    foreach (var p in todo) { done.Add(p); p.Op.Apply(s, p.Before); }
                    // Read back, because Windows sometimes discards changes without an error message.
                    var lost = todo.FirstOrDefault(p => !p.Op.IsApplied(p.Op.Read(s)));
                    if (lost != null) throw new InvalidOperationException("Windows did not apply the change (" + lost.Op.Target + ").");
                }
                catch (Exception ex)
                {
                    var stuck = Undo(done, s);
                    if (earlier != null) earlier.Name = earlierName;
                    TryForget(t.BackupId, added.Except(stuck));
                    return Outcome.Fail(false, stuck.Count == 0
                        ? "Failed and fully undone: " + ex.Message
                        : "Failed: " + ex.Message + " Part of it could not be undone and stays in the journal.");
                }
                result.Message = Count(todo.Count) + " applied." + RestartHint(t);
                return result;
            }
        }

        /// <summary>If an entry stays behind, that is harmless: reverting again writes the same values.</summary>
        void TryForget(string id, IEnumerable<string> keys)
        {
            try { _journal.Forget(id, keys.ToList()); }
            catch (JournalException) { }
        }

        static List<string> Undo(List<Step> done, ISystem s)
        {
            var stuck = new List<string>();
            foreach (var p in Enumerable.Reverse(done))
            {
                try { p.Op.Restore(s, p.Before); }
                catch (Exception) { if (!Same(p.Op.Read(s), p.Before)) stuck.Add(p.Op.Key); }
            }
            return stuck;
        }

        /// <summary>If the old value is already there, there is nothing to undo. An empty key counts as a missing one.</summary>
        static bool Same(string now, string before)
        {
            return now == before || Reg.IsMissing(now) && Reg.IsMissing(before);
        }

        static Outcome RunAction(Tweak t, ISystem s, bool test)
        {
            var r = new Outcome { Ok = true, Test = test };
            try
            {
                r.Changes = t.Action.Preview(s);
                r.Message = test ? "Preview only. Nothing was run." : t.Action.Run(s);
            }
            catch (Exception ex) { return Outcome.Fail(test, "Failed: " + ex.Message); }
            return r;
        }

        public Outcome Revert(Tweak t, bool test)
        {
            lock (_gate)
            {
                ISystem s = test ? _view : _sys;
                var entry = _journal.Find(t.BackupId);
                if (entry == null) return Outcome.Fail(test, "There are no backed-up values.");
                if (!test && t.Admin && !s.IsAdmin) return Outcome.Fail(test, "This needs administrator rights.");

                var ops = (t.RevertOperations ?? t.Operations)(s).ToDictionary(o => o.Key);
                var result = new Outcome { Ok = true, Test = test };
                var restored = new List<string>();
                var problems = new List<string>();
                foreach (var v in Enumerable.Reverse(entry.Values).ToList())
                {
                    Operation op;
                    if (!ops.TryGetValue(v.Key, out op)) { problems.Add("Target no longer present."); continue; }
                    string now = op.Read(s);
                    result.Changes.Add(new Change { Target = op.Target, Before = op.ShowState(now), After = op.ShowState(v.State), Differs = now != v.State });
                    if (test) continue;
                    try { op.Restore(s, v.State); restored.Add(v.Key); }
                    catch (Exception ex)
                    {
                        if (op.CanRestore(v.State) && Same(now, v.State)) restored.Add(v.Key);
                        else problems.Add(ex.Message);
                    }
                }
                if (test) { result.Message = Count(result.Changes.Count) + " would be undone. Nothing was changed."; return result; }
                TryForget(t.BackupId, restored);
                result.Ok = problems.Count == 0;
                result.Message = result.Ok ? "Old values restored." + RestartHint(t)
                                           : "Not everything could be undone: " + problems[0];
                return result;
            }
        }

        static string Count(int n) { return n == 1 ? "1 change" : n + " changes"; }

        static string RestartHint(Tweak t)
        {
            return t.Restart == Restart.Reboot ? " Takes effect after a restart."
                 : t.Restart == Restart.SignOut ? " Takes effect after the next sign-in." : "";
        }
    }
}
