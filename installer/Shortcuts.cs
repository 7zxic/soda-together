// 接管汽水的快捷方式：桌面 / 开始菜单 / 任务栏上的汽水图标改为先经过 SodaTogether.exe --launch，
// 汽水自动更新导致插件丢失时会自动补上。所有改动都记录下来，卸载时原样恢复。
//
// 读写快捷方式用 IShellLinkW（Unicode），不用 WScript.Shell：
// - WScript.Shell 保存时会把路径转成系统 ANSI 代码页，在繁体中文 / 英文等系统上，
//   「汽水音乐」「一起听」里的简体字会变成 ?，保存失败；
// - 汽水 4.x 安装程序创建的快捷方式，WScript.Shell 读出来的目标是空的。
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace SodaTogether
{
    public static class Shortcuts
    {
        const string LaunchArg = "--launch";
        static string StateFile { get { return Path.Combine(Patcher.AppDir, "shortcuts.txt"); } }
        public static string OwnShortcut
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "汽水音乐 · 一起听.lnk"); }
        }

        static IEnumerable<string> Folders()
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
            yield return Path.Combine(appData, @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            yield return Path.Combine(appData, @"Microsoft\Internet Explorer\Quick Launch");
        }

        static IEnumerable<string> LinkFiles()
        {
            foreach (var f in Folders())
            {
                if (string.IsNullOrEmpty(f) || !Directory.Exists(f)) continue;
                string[] files;
                try { files = Directory.GetFiles(f, "*.lnk", SearchOption.AllDirectories); } catch { continue; }
                foreach (var x in files) yield return x;
            }
        }

        public class Result { public int Changed; public int Skipped; }

        /// <summary>把指向汽水启动器的快捷方式改为指向我们的 --launch</summary>
        public static Result TakeOver(SodaInfo soda)
        {
            var r = new Result();
            var records = new List<string>(ReadState());
            foreach (var lnk in LinkFiles())
            {
                try
                {
                    var sc = ShellLink.Load(lnk);
                    if (!string.Equals(sc.Target, soda.Launcher, StringComparison.OrdinalIgnoreCase)) continue;
                    records.Add(string.Join("\t", new[] { lnk, sc.Target, sc.Arguments, sc.WorkingDirectory, sc.IconLocation }));
                    sc.Target = Patcher.InstalledExe;
                    sc.Arguments = LaunchArg;
                    sc.WorkingDirectory = Patcher.AppDir;
                    if (string.IsNullOrEmpty(sc.IconLocation) || sc.IconLocation.StartsWith(",")) sc.IconLocation = soda.Launcher + ",0";
                    sc.Save(lnk);
                    r.Changed++;
                }
                catch (Exception) { r.Skipped++; }
            }
            WriteState(records);
            return r;
        }

        /// <summary>恢复所有被接管的快捷方式</summary>
        public static int Restore()
        {
            int n = 0;
            foreach (var line in ReadState())
            {
                var p = line.Split('\t');
                if (p.Length < 5 || !File.Exists(p[0])) continue;
                try
                {
                    var sc = ShellLink.Load(p[0]);
                    sc.Target = p[1]; sc.Arguments = p[2]; sc.WorkingDirectory = p[3]; sc.IconLocation = p[4];
                    sc.Save(p[0]);
                    n++;
                }
                catch { }
            }
            try { File.Delete(StateFile); } catch { }
            return n;
        }

        /// <summary>用户选择了「接管汽水快捷方式」（自动修复时据此决定是否重新接管）</summary>
        public static bool TakeoverEnabled() { return File.Exists(StateFile); }

        public static bool IsTakenOver()
        {
            foreach (var line in ReadState())
            {
                var p = line.Split('\t');
                if (p.Length >= 5 && File.Exists(p[0])) return true;
            }
            return false;
        }

        /// <summary>不接管时，单独在桌面放一个「汽水音乐 · 一起听」</summary>
        public static void CreateOwn(SodaInfo soda)
        {
            var sc = ShellLink.Create();
            sc.Target = Patcher.InstalledExe;
            sc.Arguments = LaunchArg;
            sc.WorkingDirectory = Patcher.AppDir;
            sc.IconLocation = soda.Launcher + ",0";
            sc.Description = "启动带「一起听」的汽水音乐";
            sc.Save(OwnShortcut);
        }

        public static void RemoveOwn() { try { File.Delete(OwnShortcut); } catch { } }

        static IEnumerable<string> ReadState()
        {
            if (!File.Exists(StateFile)) return new string[0];
            return File.ReadAllLines(StateFile, Encoding.UTF8);
        }

        static void WriteState(List<string> lines)
        {
            Directory.CreateDirectory(Patcher.AppDir);
            // 同一个快捷方式只保留第一次记录（那才是原始状态）
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var outLines = new List<string>();
            foreach (var l in lines)
            {
                var key = l.Split('\t')[0];
                if (seen.Add(key)) outLines.Add(l);
            }
            File.WriteAllLines(StateFile, outLines, Encoding.UTF8);
        }
    }

    /// <summary>
    /// 对 IShellLinkW 的最小封装。IconLocation 沿用 WScript.Shell 的 "路径,序号" 格式，
    /// 与旧版本写下的 shortcuts.txt 兼容。
    /// </summary>
    class ShellLink
    {
        readonly IShellLinkW link;

        ShellLink(IShellLinkW link) { this.link = link; }

        public static ShellLink Create() { return new ShellLink((IShellLinkW)new CShellLink()); }

        public static ShellLink Load(string path)
        {
            var l = Create();
            ((IPersistFile)l.link).Load(path, 0); // STGM_READ
            return l;
        }

        public void Save(string path) { ((IPersistFile)link).Save(path, true); }

        public string Target
        {
            get { var sb = new StringBuilder(1024); link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0); return sb.ToString(); }
            set { link.SetPath(value ?? ""); }
        }

        public string Arguments
        {
            get { var sb = new StringBuilder(4096); link.GetArguments(sb, sb.Capacity); return sb.ToString(); }
            set { link.SetArguments(value ?? ""); }
        }

        public string WorkingDirectory
        {
            get { var sb = new StringBuilder(1024); link.GetWorkingDirectory(sb, sb.Capacity); return sb.ToString(); }
            set { link.SetWorkingDirectory(value ?? ""); }
        }

        public string Description
        {
            set { link.SetDescription(value ?? ""); }
        }

        public string IconLocation
        {
            get { var sb = new StringBuilder(1024); int idx; link.GetIconLocation(sb, sb.Capacity, out idx); return sb + "," + idx; }
            set
            {
                var s = value ?? "";
                int comma = s.LastIndexOf(',');
                int idx;
                if (comma >= 0 && int.TryParse(s.Substring(comma + 1), out idx)) link.SetIconLocation(s.Substring(0, comma), idx);
                else link.SetIconLocation(s, 0);
            }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class CShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
            void Resolve(IntPtr hwnd, int fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }
    }
}
