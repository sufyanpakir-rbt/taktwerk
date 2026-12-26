using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Taktwerk
{
    /// <summary>A Windows command, visible in its own window or invisible in the background.</summary>
    public class CommandAction : OneShot
    {
        readonly string _exe, _args, _label, _done;
        readonly bool _visible;

        public CommandAction(string label, string exe, string args, bool visible, string done)
        {
            _label = label; _exe = exe; _args = args; _visible = visible; _done = done;
        }

        public override List<Change> Preview(ISystem s)
        {
            return new List<Change> { new Change { Target = _label, Before = "", After = _exe + " " + _args, Differs = true } };
        }

        public override string Run(ISystem s)
        {
            if (_visible) { s.Commands.ExecuteVisible(_exe, _args); return _done; }
            int code = s.Commands.Execute(_exe, _args);
            if (code != 0) throw new InvalidOperationException("Windows reports error " + code + ".");
            return _done;
        }
    }

    /// <summary>Deletes old temporary files. Does not follow shortcuts and leaves new and locked files in place.</summary>
    public class TempCleaner : OneShot
    {
        static readonly TimeSpan MinAge = TimeSpan.FromDays(2);

        public class Found { public List<FileInfo> Files = new List<FileInfo>(); public long Bytes; }

        public static Found Scan(string root, DateTime cutoff)
        {
            var found = new Found();
            var open = new Stack<DirectoryInfo>();
            var top = new DirectoryInfo(root);
            if (!top.Exists || (top.Attributes & FileAttributes.ReparsePoint) != 0) return found;
            open.Push(top);
            while (open.Count > 0)
            {
                var dir = open.Pop();
                FileSystemInfo[] items;
                try { items = dir.GetFileSystemInfos(); }
                catch (UnauthorizedAccessException) { continue; }
                catch (IOException) { continue; }
                foreach (var item in items)
                {
                    if ((item.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    var sub = item as DirectoryInfo;
                    if (sub != null) { open.Push(sub); continue; }
                    var file = (FileInfo)item;
                    if (file.LastWriteTime >= cutoff || file.CreationTime >= cutoff) continue;
                    found.Files.Add(file);
                    found.Bytes += file.Length;
                }
            }
            return found;
        }

        public static string Size(long bytes)
        {
            if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.0") + " GB";
            if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0") + " MB";
            return (bytes / 1024.0).ToString("0") + " KB";
        }

        public override List<Change> Preview(ISystem s)
        {
            var cutoff = DateTime.Now - MinAge;
            return s.TempFolders().Select(f =>
            {
                var r = Scan(f, cutoff);
                return new Change { Target = f, Before = r.Files.Count + " files, " + Size(r.Bytes), After = "deleted", Differs = r.Files.Count > 0 };
            }).ToList();
        }

        public override string Run(ISystem s)
        {
            if (s.ReadOnly) throw new WriteBlockedException("Delete files");
            var cutoff = DateTime.Now - MinAge;
            int gone = 0, kept = 0;
            long bytes = 0;
            foreach (string folder in s.TempFolders())
                foreach (var file in Scan(folder, cutoff).Files)
                {
                    long size = file.Length;
                    try { file.Delete(); gone++; bytes += size; }
                    catch (UnauthorizedAccessException) { kept++; }
                    catch (IOException) { kept++; }
                }
            return gone + " files deleted, " + Size(bytes) + " freed."
                 + (kept > 0 ? " " + kept + " were in use and were left in place." : "");
        }
    }

    /// <summary>Removes a preinstalled app for the current user.</summary>
    public class RemoveAppAction : OneShot
    {
        readonly string _package, _label;
        public RemoveAppAction(string package, string label) { _package = package; _label = label; }

        const string Repo = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

        public static HashSet<string> Installed(ISystem s)
        {
            return new HashSet<string>(s.Registry.SubKeys("HKCU", Repo)
                .Where(k => k.IndexOf('_') > 0).Select(k => k.Substring(0, k.IndexOf('_'))));
        }

        public override List<Change> Preview(ISystem s)
        {
            return new List<Change> { new Change { Target = "App " + _label + " (" + _package + ")", Before = "installed", After = "removed", Differs = true } };
        }

        public override string Run(ISystem s)
        {
            int code = s.Commands.Execute("powershell.exe",
                "-NoProfile -NonInteractive -Command \"$ErrorActionPreference='Stop'; Get-AppxPackage -Name '" + _package + "' | Remove-AppxPackage\"");
            if (code != 0) throw new InvalidOperationException("Windows could not remove the app.");
            return _label + " was removed. You can reinstall the app from the Microsoft Store.";
        }
    }
}
