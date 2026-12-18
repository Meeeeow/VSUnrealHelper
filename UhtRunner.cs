using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.VisualStudio.Shell;
using Microsoft.Win32;

namespace VSUnrealHelper
{
    // Debounces header saves and runs "Build.bat <Target>Editor Win64 Development -Project=... -SkipBuild" (UHT only).
    sealed class UhtRunner
    {
        const int DebounceMs = 1500;

        readonly VSUnrealHelperPackage Package;
        readonly object Gate = new object();
        readonly Timer DebounceTimer;
        string PendingHeader;
        bool bRunning;
        bool bRerun;

        public UhtRunner(VSUnrealHelperPackage package)
        {
            Package = package;
            DebounceTimer = new Timer(_ => OnDebounceElapsed(), null, Timeout.Infinite, Timeout.Infinite);
        }

        public void Request(string headerPath)
        {
            lock(Gate)
            {
                PendingHeader = headerPath;
                if(bRunning)
                {
                    bRerun = true;
                    return;
                }
                DebounceTimer.Change(DebounceMs, Timeout.Infinite);
            }
        }

        void OnDebounceElapsed()
        {
            string header;
            lock(Gate)
            {
                if(bRunning || PendingHeader == null)
                    return;
                header = PendingHeader;
                PendingHeader = null;
                bRunning = true;
            }

            try
            {
                Run(header);
            }
            catch(Exception ex)
            {
                Package.Log("[VSUnrealHelper] " + ex);
                Package.SetStatus("UHT failed: " + ex.Message);
            }
            finally
            {
                lock(Gate)
                {
                    bRunning = false;
                    if(bRerun)
                    {
                        bRerun = false;
                        DebounceTimer.Change(DebounceMs, Timeout.Infinite);
                    }
                }
            }
        }

        void Run(string header)
        {
            bool bBuilding = ThreadHelper.JoinableTaskFactory.Run(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                return Package.IsSolutionBuilding();
            });
            if(bBuilding)
            {
                Package.Log("[VSUnrealHelper] Solution build in progress, UHT skipped.");
                return;
            }

            string uproject = FindUProject(header);
            if(uproject == null)
            {
                Package.Log("[VSUnrealHelper] No .uproject above " + header);
                return;
            }

            string projectDir = Path.GetDirectoryName(uproject);
            string engineDir = FindEngineDir(uproject);
            if(engineDir == null)
            {
                Package.Log("[VSUnrealHelper] Engine not found for " + uproject);
                return;
            }

            string target = FindEditorTarget(projectDir);
            if(target == null)
            {
                Package.Log("[VSUnrealHelper] No *Editor.Target.cs in " + Path.Combine(projectDir, "Source"));
                return;
            }

            string buildBat = Path.Combine(engineDir, "Build", "BatchFiles", "Build.bat");
            string args = $"{target} Win64 Development -Project=\"{uproject}\" -SkipBuild";

            Package.Log($"[VSUnrealHelper] {Path.GetFileName(header)} saved -> {target} UHT");
            Package.SetStatus($"UHT running ({target})...");
            var watch = Stopwatch.StartNew();

            var info = new ProcessStartInfo("cmd.exe", $"/c \"\"{buildBat}\" {args}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = projectDir,
            };
            using(var process = new Process { StartInfo = info })
            {
                process.OutputDataReceived += (s, e) => { if(e.Data != null) Package.Log(e.Data); };
                process.ErrorDataReceived += (s, e) => { if(e.Data != null) Package.Log(e.Data); };
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.WaitForExit();

                double seconds = Math.Round(watch.Elapsed.TotalSeconds, 1);
                if(process.ExitCode == 0)
                {
                    Package.SetStatus($"UHT done ({seconds}s)");
                }
                else
                {
                    Package.SetStatus($"UHT failed (exit {process.ExitCode}), see Output > VSUnrealHelper");
                }
                Package.Log($"[VSUnrealHelper] exit {process.ExitCode}, {seconds}s");
            }
        }

        static string FindUProject(string path)
        {
            var dir = new DirectoryInfo(Path.GetDirectoryName(path));
            while(dir != null)
            {
                FileInfo uproject = dir.GetFiles("*.uproject").FirstOrDefault();
                if(uproject != null)
                    return uproject.FullName;
                dir = dir.Parent;
            }
            return null;
        }

        static string FindEditorTarget(string projectDir)
        {
            string sourceDir = Path.Combine(projectDir, "Source");
            if(!Directory.Exists(sourceDir))
                return null;
            string file = Directory.GetFiles(sourceDir, "*Editor.Target.cs").FirstOrDefault();
            if(file == null)
                return null;
            return Path.GetFileName(file).Replace(".Target.cs", "");
        }

        // EngineAssociation: GUID -> HKCU source builds, "5.x" -> HKLM launcher installs, empty -> engine folder above the project.
        static string FindEngineDir(string uproject)
        {
            string association = "";
            Match match = Regex.Match(File.ReadAllText(uproject), "\"EngineAssociation\"\\s*:\\s*\"([^\"]*)\"");
            if(match.Success)
                association = match.Groups[1].Value;

            string root = null;
            if(association.Length > 0)
            {
                using(RegistryKey builds = Registry.CurrentUser.OpenSubKey(@"Software\Epic Games\Unreal Engine\Builds"))
                {
                    root = builds?.GetValue(association) as string;
                }
                if(root == null)
                {
                    using(RegistryKey installed = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EpicGames\Unreal Engine\" + association))
                    {
                        root = installed?.GetValue("InstalledDirectory") as string;
                    }
                }
            }
            else
            {
                var dir = new DirectoryInfo(Path.GetDirectoryName(uproject));
                while(dir != null && root == null)
                {
                    if(Directory.Exists(Path.Combine(dir.FullName, "Engine", "Build", "BatchFiles")))
                        root = dir.FullName;
                    dir = dir.Parent;
                }
            }

            if(root == null)
                return null;
            string engineDir = Path.Combine(root, "Engine");
            if(!Directory.Exists(engineDir))
                return null;
            return engineDir;
        }
    }
}
