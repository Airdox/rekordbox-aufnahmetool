using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

[assembly: AssemblyTitle("DJ Recording Studio - Pre-flight Check")]
[assembly: AssemblyDescription("Diagnose- und Systempruefung fuer DJ Recording Studio")]
[assembly: AssemblyCompany("DJ Recording Studio")]
[assembly: AssemblyProduct("DJ Recording Studio")]
[assembly: AssemblyCopyright("Copyright © 2026")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace DjStudio.Launcher
{
    class CheckProgram
    {
        static void Main(string[] args)
        {
            try
            {
                Console.Title = "DJ Recording Studio · Systemdiagnose";
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;

                string scriptPath = null;
                string[] candidateScripts = new string[]
                {
                    Path.Combine(baseDir, "src", "Check-Prerequisites.ps1"),
                    Path.Combine(baseDir, "app", "Check-Prerequisites.ps1"),
                    Path.Combine(baseDir, "Check-Prerequisites.ps1")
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
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("[FEHLER] Check-Prerequisites.ps1 konnte nicht gefunden werden!");
                    Console.ResetColor();
                    WaitForKeyOrExit();
                    return;
                }

                string pwsh = FindPowerShell();
                if (string.IsNullOrEmpty(pwsh))
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("[FEHLER] PowerShell 7 (pwsh.exe) nicht gefunden!");
                    Console.ResetColor();
                    Console.WriteLine("Bitte installieren Sie PowerShell 7: winget install Microsoft.PowerShell");
                    WaitForKeyOrExit();
                    return;
                }

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = pwsh;
                psi.Arguments = string.Format("-NoProfile -ExecutionPolicy Bypass -File \"{0}\"", scriptPath);
                psi.WorkingDirectory = baseDir;
                psi.UseShellExecute = false;

                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit();
                }

                WaitForKeyOrExit();
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("\nUnerwarteter Fehler: " + ex.Message);
                Console.ResetColor();
                WaitForKeyOrExit();
            }
        }

        static void WaitForKeyOrExit()
        {
            Console.WriteLine("\nDruecken Sie eine beliebige Taste zum Beenden...");
            try
            {
                if (Environment.UserInteractive && !Console.IsInputRedirected)
                {
                    Console.ReadKey(true);
                }
            }
            catch
            {
                // Ignored in non-interactive/redirected environments
            }
        }

        static string FindPowerShell()
        {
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

            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pwsh7 = Path.Combine(progFiles, "PowerShell", "7", "pwsh.exe");
            if (File.Exists(pwsh7)) return pwsh7;

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userPwsh = Path.Combine(localAppData, "Microsoft", "PowerShell", "7", "pwsh.exe");
            if (File.Exists(userPwsh)) return userPwsh;

            string winAppsPwsh = Path.Combine(localAppData, "Microsoft", "WindowsApps", "pwsh.exe");
            if (File.Exists(winAppsPwsh)) return winAppsPwsh;

            string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string winPs = Path.Combine(sysDir, "WindowsPowerShell", "v1.0", "powershell.exe");
            if (File.Exists(winPs)) return winPs;

            return null;
        }
    }
}
