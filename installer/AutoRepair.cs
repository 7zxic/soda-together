// 汽水大版本更新（例如 3.x → 4.0）会装到新的目录并重写桌面 / 开始菜单快捷方式，
// 插件和「经过 --launch 启动」的入口会一起丢失。这里在每次登录时运行一次 --repair：
// 插件缺失时补上、被汽水改回去的快捷方式重新接管，然后立即退出（不常驻后台）。
// 只使用 C# 5 语法，可以直接用 Windows 自带的 .NET Framework csc.exe 编译。
using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace SodaTogether
{
    public static class AutoRepair
    {
        const string TaskName = "SodaTogether";
        public const string RepairArg = "--repair";

        /// <summary>--repair：补插件、重新接管快捷方式。汽水正在运行时不动它的文件。</summary>
        public static int Run()
        {
            var soda = Patcher.Find();
            if (soda == null) return 1;
            try
            {
                if (!Patcher.IsRunning())
                {
                    var v = Patcher.InstalledVersion(soda.Asar);
                    if (v == null || v != Patcher.PluginVersion()) Patcher.Install(soda.Asar, Patcher.PluginBytes());
                }
            }
            catch { }
            try { if (Shortcuts.TakeoverEnabled()) Shortcuts.TakeOver(soda); } catch { }
            return 0;
        }

        /// <summary>注册「登录时运行一次 --repair」的计划任务（当前用户、无需管理员）</summary>
        public static bool Register()
        {
            var user = WindowsIdentity.GetCurrent().Name;
            var xml =
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <RegistrationInfo><Description>汽水音乐 · 一起听：汽水更新后自动补上插件</Description></RegistrationInfo>\r\n" +
                "  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + SecurityElement.Escape(user) + "</UserId><Delay>PT5S</Delay></LogonTrigger></Triggers>\r\n" +
                "  <Principals><Principal id=\"Author\"><UserId>" + SecurityElement.Escape(user) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\r\n" +
                "  <Settings>\r\n" +
                "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                "    <ExecutionTimeLimit>PT5M</ExecutionTimeLimit>\r\n" +
                "  </Settings>\r\n" +
                "  <Actions Context=\"Author\"><Exec>\r\n" +
                "    <Command>\"" + SecurityElement.Escape(Patcher.InstalledExe) + "\"</Command>\r\n" +
                "    <Arguments>" + RepairArg + "</Arguments>\r\n" +
                "    <WorkingDirectory>" + SecurityElement.Escape(Patcher.AppDir) + "</WorkingDirectory>\r\n" +
                "  </Exec></Actions>\r\n" +
                "</Task>\r\n";

            var tmp = Path.Combine(Path.GetTempPath(), "SodaTogether-task-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                File.WriteAllText(tmp, xml, Encoding.Unicode);
                return Schtasks("/Create /TN \"" + TaskName + "\" /XML \"" + tmp + "\" /F") == 0;
            }
            catch { return false; }
            finally { try { File.Delete(tmp); } catch { } }
        }

        public static void Unregister()
        {
            if (!File.Exists(Path.Combine(Environment.SystemDirectory, @"Tasks\" + TaskName))) return;
            Schtasks("/Delete /TN \"" + TaskName + "\" /F");
        }

        static int Schtasks(string args)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args)
                { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true }))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    p.WaitForExit(15000);
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }
    }
}
