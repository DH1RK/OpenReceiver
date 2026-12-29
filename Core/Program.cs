using FlyleafLib;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Windows.Forms;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using opentuner.Utilities;

namespace opentuner
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        public static LoggingLevelSwitch levelSwitch;
        public static bool BreakOnStall;

        // The folder of libmpv-2.dll, also after Main Settings. libmpv is loaded from there by its full path: Windows keeps only
        // one extra DLL folder (SetDllDirectory), and the WB SDR source sets its own one for its libraries.
        private static string _libmpv_folder;
        internal static void UseLibmpvPath(string path)
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                _libmpv_folder = path;
        }

        // the libmpv of the configured folder, before the one next to OpenReceiver.exe. Called by the resolver of libiio
        // (there is one per assembly only), which .NET asks before its own search.
        internal static IntPtr ResolveLibmpv(string name)
        {
            if (name == "libmpv-2.dll" && _libmpv_folder != null && NativeLibrary.TryLoad(Path.Combine(_libmpv_folder, name), out IntPtr library))
                return library;
            return IntPtr.Zero;
        }

        // the tuner table was changed (#516): started again when the main window is closed
        internal static bool RestartRequested;

        // a restarted OpenReceiver waits until the one before has let go of the devices
        private static void WaitForPrevious(string[] args)
        {
            int at = Array.IndexOf(args, "--wait-pid");
            if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], out int pid))
                return;
            try
            {
                using (var previous = System.Diagnostics.Process.GetProcessById(pid))
                    previous.WaitForExit(60000);
            }
            catch (ArgumentException)
            {
                // it has ended already
            }
        }

        // the same options, plus the connect
        private static void Restart(string[] args)
        {
            var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory };
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--wait-pid")
                    i++;
                else if (args[i] != "--autoconnect")
                    start.ArgumentList.Add(args[i]);
            }
            start.ArgumentList.Add("--autoconnect");
            start.ArgumentList.Add("--wait-pid");
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            System.Diagnostics.Process.Start(start);
        }

        [STAThread]

        static void Main(string[] args)
        {
            WaitForPrevious(args);

            // Before any Form (including the first-run PlaybackPathsSetupForm below) is shown.
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // the font of everything that has none of its own (menu, tabs, dialogs): Segoe UI Semibold, 9 pt
            Application.SetDefaultFont(new System.Drawing.Font("Segoe UI Semibold", 9f));

            int i = 0;
            int debugLevel = 3; // Warning
            levelSwitch = new LoggingLevelSwitch();

            while (i < args.Length)
            {
                switch (args[i])
                {
                    case "--debuglevel":
                        int new_debug_level = -1;

                        if (int.TryParse(args[i + 1], out new_debug_level))
                        {
                            if (new_debug_level < 6 && new_debug_level >= 0)
                            {
                                debugLevel = new_debug_level;
                            }
                            i += 1;
                        }
                        break;

                    case "--wait-pid":
                        i += 1;     // WaitForPrevious
                        break;

                    case "--instance":
                        // which rows of the MiniTiouner Pro table (Hardware Info) this OpenReceiver uses, 1 = default
                        if (i + 1 < args.Length && int.TryParse(args[i + 1], out int instance) && instance >= 1)
                        {
                            opentuner.MediaSources.Minitiouner.BoardTable.Instance = instance;
                            opentuner.MediaSources.Minitiouner.BoardTable.InstanceGiven = true;
                            i += 1;
                        }
                        break;

                    case "--breakonstall":
                        // Visual Studio only: break into the debugger when the UI thread stops responding
                        BreakOnStall = true;
                        break;

                    case "--hideconsolewindow":
                        // there is no console window any more; still accepted so that existing shortcuts and scripts work
                        break;

                    default:
                        break;
                }
                // grab next param
                i += 1;
            }

            switch (debugLevel)
            {
                case 0: // Verbose
                    levelSwitch.MinimumLevel = LogEventLevel.Verbose;
                    break;

                case 1: // Debug
                    levelSwitch.MinimumLevel = LogEventLevel.Debug;
                    break;

                case 2: // Information
                    levelSwitch.MinimumLevel = LogEventLevel.Information;
                    break;

                case 3: // Warning
                    levelSwitch.MinimumLevel = LogEventLevel.Warning;
                    break;

                case 4: // Error
                    levelSwitch.MinimumLevel = LogEventLevel.Error;
                    break;

                case 5: // Fatal
                    levelSwitch.MinimumLevel = LogEventLevel.Fatal;
                    break;

                default:
                    levelSwitch.MinimumLevel = LogEventLevel.Warning;
                    break;
            }

            // Loaded once, this early: needed for the player paths below, before the first use of the libraries
            var settingsManager = new SettingsManager<MainSettings>(opentuner.MediaSources.Minitiouner.BoardTable.MainSettingsName());
            MainSettings early_settings = settingsManager.LoadSettings(new MainSettings());
            early_settings.Upgrade();

            // First-run guidance: ffmpeg is needed unconditionally (Engine.Start below always
            // loads it, regardless of which player any tuner is set to), libmpv only if MPV is
            // actually selected as a player. Shows one dialog instead of two separate silent
            // MessageBox warnings further down, with a download link and a folder picker that
            // writes straight into Settings - "Skip" leaves the existing fallback behavior alone.
            bool ffmpegOk = PlaybackPathsSetupForm.FfmpegPathValid(early_settings.ffmpeg_path);
            bool libmpvNeeded = early_settings.mediaplayer_preferences != null && Array.IndexOf(early_settings.mediaplayer_preferences, 2) >= 0;
            bool libmpvOk = !libmpvNeeded || PlaybackPathsSetupForm.LibmpvPathValid(early_settings.libmpv_path);

            if (!ffmpegOk || !libmpvOk)
            {
                using (var setupForm = new PlaybackPathsSetupForm(early_settings.ffmpeg_path, early_settings.libmpv_path, !ffmpegOk, !libmpvOk))
                {
                    if (setupForm.ShowDialog() == DialogResult.OK)
                    {
                        early_settings.ffmpeg_path = setupForm.FfmpegPath;
                        early_settings.libmpv_path = setupForm.LibmpvPath;
                        settingsManager.SaveSettings(early_settings);
                    }
                }
            }

            // before the first use of libmpv-2.dll (MPVMediaPlayer is only created on demand)
            UseLibmpvPath(early_settings.libmpv_path);

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.ControlledBy(levelSwitch)
                .WriteTo.File("logs\\ot_log_" + DateTime.Now.ToString("yyyy-dd-M--HH-mm-ss") + (opentuner.MediaSources.Minitiouner.BoardTable.Instance > 1 ? "_i" + opentuner.MediaSources.Minitiouner.BoardTable.Instance : "") + ".txt")
                .CreateLogger();

            opentuner.Utilities.DiagnosticsHelper.Install();

            // Always log the starting information
            // swith logging level to Information
            LogEventLevel lastMinimumLevel = levelSwitch.MinimumLevel;
            levelSwitch.MinimumLevel = LogEventLevel.Information;

            Log.Information("Starting OpenReceiver");

            // swith logging level back
            levelSwitch.MinimumLevel = lastMinimumLevel;

            string logDirectory = AppDomain.CurrentDomain.BaseDirectory + "logs\\";

            if (Directory.Exists(logDirectory))
            {
                var logFiles = Directory.GetFiles(logDirectory, "*.txt").Select(f => new FileInfo(f)).OrderByDescending(f => f.CreationTime);
                int fileCount = logFiles.Count();
                if (fileCount > 10)
                {
                    i = 0;
                    foreach (var file in logFiles)
                    {
                        if (i > 9)
                        {
                            try
                            {
                                File.Delete(file.FullName);
                                Log.Debug("Log file deleted: " + file.Name);
                            }
                            catch
                            {
                                Log.Warning("Log file for deletion not found: " + file.Name);
                            }
                        }
                        i++;
                    }
                }
            }

            try
            {
                // ffmpeg_path is user-configurable (Settings > Playback Paths > ffmpeg Path)
                // since the shared-library ffmpeg build has to match the FFmpeg.AutoGen NuGet
                // package version. The first-run setup dialog above already asked for this if it
                // was missing; falls back to the bundled "ffmpeg\" folder if still not set/found
                // (e.g. the dialog was skipped). (early_settings was already loaded above.)
                string ffmpeg_path = PlaybackPathsSetupForm.FfmpegFolder(early_settings.ffmpeg_path);

                Engine.Start(new EngineConfig()
                {
                    FFmpegPath = ffmpeg_path,
                    // FFmpegDevices removed in FlyleafLib 3.11.5's EngineConfig - avdevice/avfilter
                    // loading is no longer a manual opt-out here (we never used dshow/gdigrab).
                    //LogLevel = LogLevel.Debug,
                                              //LogOutput = ":console",
                                              //LogOutput = @"C:\temp2\ffmpeg.log",

                    /*
                    UIRefresh = true,    // Required for Activity, BufferedDuration, Stats in combination with Config.Player.Stats = true
                    UIRefreshInterval = 250,      // How often (in ms) to notify the UI
                    UICurTimePerSecond = false,     // Whether to notify UI for CurTime only when it's second changed or by UIRefreshInterval
                    */
                });

                Application.Run(new MainForm(args));

                if (RestartRequested)
                    Restart(args);
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "Program.Main: Uncaught Exception");
            }
            finally
            {
                Log.CloseAndFlush();
            }
        }
    }
}
