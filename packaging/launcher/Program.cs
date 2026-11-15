using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("DJ Recording Studio")]
[assembly: AssemblyDescription("DJ Recording Studio für Pioneer DDJ-FLX4 & rekordbox")]
[assembly: AssemblyCompany("DJ Recording Studio")]
[assembly: AssemblyProduct("DJ Recording Studio")]
[assembly: AssemblyCopyright("Copyright © 2026")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace DjStudio.Launcher
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;

                // 1. Locate the GUI PowerShell script
                string scriptPath = null;
                string[] candidateScripts = new string[]
                {
                    Path.Combine(baseDir, "src", "Start-DjStudioGui.ps1"),
                    Path.Combine(baseDir, "app", "Start-DjStudioGui.ps1"),
                    Path.Combine(baseDir, "Start-DjStudioGui.ps1")
                };

                foreach (string candidate in candidateScripts)
                {
                    if (File.Exists(candidate))
                    {
                        scriptPath = candidate;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(scriptPath))
                {
                    MessageBox.Show(
                        "Start-DjStudioGui.ps1 konnte nicht gefunden werden.\n\n" +
                        "Gesuchte Pfade:\n- " + string.Join("\n- ", candidateScripts),
                        "DJ Recording Studio - Startfehler",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return;
                }

                // 2. Locate PowerShell 7 (pwsh.exe) or Windows PowerShell (powershell.exe)
                string pwshPath = FindPowerShell();
                if (string.IsNullOrEmpty(pwshPath))
                {
                    MessageBox.Show(
                        "PowerShell 7 (pwsh.exe) konnte nicht gefunden werden.\n\n" +
                        "Bitte installieren Sie PowerShell 7 über den Microsoft Store oder führen Sie aus:\n" +
                        "winget install Microsoft.PowerShell",
                        "DJ Recording Studio - PowerShell fehlt",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return;
                }

                // 3. Launch the GUI process cleanly without a black console window
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = pwshPath;
                psi.Arguments = string.Format("-NoProfile -ExecutionPolicy Bypass -File \"{0}\"", scriptPath);
                psi.WorkingDirectory = baseDir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardError = true;

                Process p = Process.Start(psi);
                if (p == null)
                {
                    MessageBox.Show(
                        "Prozess konnte nicht gestartet werden: " + pwshPath,
                        "DJ Recording Studio - Startfehler",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return;
                }

                // Wait up to 2 seconds to check for immediate crash during script startup
                if (p.WaitForExit(2000))
                {
                    if (p.ExitCode != 0)
                    {
                        string err = p.StandardError.ReadToEnd();
                        MessageBox.Show(
                            "Fehler beim Starten der Benutzeroberfläche (Exit Code " + p.ExitCode + "):\n\n" + err,
                            "DJ Recording Studio - Fehler",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unerwarteter Fehler beim Starten von DJ Recording Studio:\n\n" + ex.Message,
                    "DJ Recording Studio - Ausnahmefehler",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        static string FindPowerShell()
        {
            // 1. Try standard PATH lookup via where.exe
            try
            {
                ProcessStartInfo wherePsi = new ProcessStartInfo();
                wherePsi.FileName = "where.exe";
                wherePsi.Arguments = "pwsh.exe";
                wherePsi.UseShellExecute = false;
                wherePsi.RedirectStandardOutput = true;
                wherePsi.CreateNoWindow = true;

                using (Process p = Process.Start(wherePsi))
                {
                    string output = p.StandardOutput.ReadLine();
                    p.WaitForExit();
                    if (p.ExitCode == 0 && !string.IsNullOrEmpty(output) && File.Exists(output.Trim()))
                    {
                        return output.Trim();
                    }
                }
            }
            catch { }

            // 2. Program Files standard installation
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pwsh7 = Path.Combine(progFiles, "PowerShell", "7", "pwsh.exe");
            if (File.Exists(pwsh7)) return pwsh7;

            string pwsh7_prev = Path.Combine(progFiles, "PowerShell", "7-preview", "pwsh.exe");
            if (File.Exists(pwsh7_prev)) return pwsh7_prev;

            // 3. LocalAppData / User installation
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userPwsh = Path.Combine(localAppData, "Microsoft", "PowerShell", "7", "pwsh.exe");
            if (File.Exists(userPwsh)) return userPwsh;

            string winAppsPwsh = Path.Combine(localAppData, "Microsoft", "WindowsApps", "pwsh.exe");
            if (File.Exists(winAppsPwsh)) return winAppsPwsh;

            // 4. WinGet package folder
            try
            {
                string wingetDir = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
                if (Directory.Exists(wingetDir))
                {
                    string[] found = Directory.GetFiles(wingetDir, "pwsh.exe", SearchOption.AllDirectories);
                    if (found.Length > 0 && File.Exists(found[0]))
                    {
                        return found[0];
                    }
                }
            }
            catch { }

            // 5. Fallback to Windows PowerShell v5.1
            string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string winPs = Path.Combine(sysDir, "WindowsPowerShell", "v1.0", "powershell.exe");
            if (File.Exists(winPs)) return winPs;

            return null;
        }
    }
}
