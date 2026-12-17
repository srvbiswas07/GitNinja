using GitNinja.Commands;
using GitNinja.Core;
using GitNinja.Services;
using Spectre.Console;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GitNinja
{
    class Program
    {
        static void Main(string[] args)
        {
            try
            {
                Run(args);
            }
            catch (InvalidOperationException ex) when (
                ex.Message.Contains("non-interactive", StringComparison.OrdinalIgnoreCase))
            {
                AnsiConsole.MarkupLine("[red]✖  GitNinja needs an interactive terminal to ask questions.[/]");
                AnsiConsole.MarkupLine("[grey]  Run it directly in Command Prompt, PowerShell or a terminal.[/]");
                Environment.ExitCode = 1;
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[red]✖  Unexpected error: {Markup.Escape(ex.Message)}[/]");
                Environment.ExitCode = 1;
            }
        }

        static void Run(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            var loweredArgs = args.Select(a => a.ToLowerInvariant()).ToArray();

            // ── Early flags that work anywhere ─────────────────────────────────
            if (loweredArgs.Contains("--version") || loweredArgs.Contains("-v"))
            {
                Console.WriteLine($"GitNinja v{GetVersion()}");
                return;
            }

            if (loweredArgs.Contains("--help") || loweredArgs.Contains("-h") ||
                (loweredArgs.Length > 0 && loweredArgs[0] == "help"))
            {
                ShowBanner();
                ShowHelp();
                return;
            }

            ShowBanner();

            var settings = new SettingsService();

            // ── Silent update check (at most once per day) ─────────────────────
            UpdateCheckResult? pendingUpdate = null;
            if (settings.ShouldCheckForUpdates(TimeSpan.FromHours(24)))
            {
                settings.LastUpdateCheckUtc = DateTime.UtcNow;

                var updateService = new UpdateService(GetVersion(), "srvbiswas07", "gitninja");
                var updateTask = Task.Run(() => updateService.CheckSilentAsync());

                // Show update notice if found (wait max 2 seconds)
                try
                {
                    if (updateTask.Wait(TimeSpan.FromSeconds(2)))
                    {
                        pendingUpdate = updateTask.Result;
                        if (pendingUpdate?.UpdateAvailable == true)
                        {
                            AnsiConsole.Write(new Rule("[yellow]Update Available[/]").RuleStyle("yellow"));
                            AnsiConsole.MarkupLine(
                                $"  [yellow]GitNinja v{pendingUpdate.LatestVersion} is available![/] " +
                                $"[grey](you have v{pendingUpdate.CurrentVersion})[/]");
                            AnsiConsole.MarkupLine(
                                "  [grey]Select 'update' from the menu to install.[/]");
                            AnsiConsole.Write(new Rule().RuleStyle("grey"));
                            AnsiConsole.WriteLine();
                        }
                    }
                }
                catch { /* Silent fail */ }
            }

            // Step 1: Git installed?
            if (!IsGitInstalled())
            {
                HandleGitNotInstalled();
                return;
            }

            // Step 2: Resolve working directory
            var workingDir = ResolveWorkingDirectory(pendingUpdate, settings);
            if (workingDir == null)
            {
                AnsiConsole.MarkupLine("  [grey]Bye! 👋[/]");
                return;
            }

            // Remember this project
            if (IsGitRepository(workingDir))
                settings.AddRecentProject(workingDir);

            // Step 3: Boot services
            var runner = new GitRunner(workingDir);
            var analyzer = new ContextAnalyzer(runner);
            var safety = new SafetyService(analyzer);
            var suggest = new SuggestionService(runner);

            // Step 4: Is it a Git repo?
            if (!runner.IsGitRepository())
            {
                HandleNotAGitRepo(workingDir, runner, analyzer, safety, suggest);
                return;
            }

            // Step 5: Route or show menu
            if (args.Length > 0)
            {
                var command = args[0].ToLowerInvariant();
                var preview = loweredArgs.Contains("--preview");
                RunCommand(command, preview, runner, analyzer, safety, suggest);
            }
            else
            {
                RunMenu(runner, analyzer, safety, suggest);
            }
        }

        // ── Version helper ────────────────────────────────────────────────────
        static string GetVersion() =>
            System.Reflection.Assembly
                .GetExecutingAssembly()
                .GetName().Version?.ToString(3) ?? "1.0.0";

        // ── Git installed check ───────────────────────────────────────────────
        static bool IsGitInstalled()
        {
            try
            {
                var p = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "git",
                        Arguments = "--version",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };
                p.Start();
                p.WaitForExit();
                return p.ExitCode == 0;
            }
            catch { return false; }
        }

        static void HandleGitNotInstalled()
        {
            AnsiConsole.WriteLine();
            AnsiConsole.Write(new Rule("[red]Git Not Found[/]").RuleStyle("red"));
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine("  [red]✖  Git is not installed or not in your PATH.[/]");
            AnsiConsole.MarkupLine("  [grey]GitNinja needs Git to work.[/]");
            AnsiConsole.WriteLine();

            var choice = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[cyan]  What would you like to do?[/]")
                    .AddChoices(new[]
                    {
                        "Open Git download page in browser",
                        "Show manual install instructions",
                        "Exit"
                    })
            );

            AnsiConsole.WriteLine();

            switch (choice)
            {
                case "Open Git download page in browser":
                    OpenUrl("https://git-scm.com/downloads");
                    AnsiConsole.MarkupLine(
                        "  [green]✔  Opened https://git-scm.com/downloads in your browser.[/]");
                    AnsiConsole.MarkupLine(
                        "  [grey]  After installing Git, restart your terminal and run gitninja again.[/]");
                    break;
                case "Show manual install instructions":
                    ShowGitInstallInstructions();
                    break;
                case "Exit":
                    AnsiConsole.MarkupLine("  [grey]Bye! 👋[/]");
                    break;
            }

            AnsiConsole.WriteLine();
        }

        static void ShowGitInstallInstructions()
        {
            AnsiConsole.WriteLine();

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                AnsiConsole.MarkupLine("  [cyan]Windows — choose one:[/]");
                AnsiConsole.MarkupLine(
                    "  [white]Option 1:[/] [grey]Download installer → https://git-scm.com/download/win[/]");
                AnsiConsole.MarkupLine("  [white]Option 2:[/] [grey]Run in PowerShell:[/]");
                AnsiConsole.MarkupLine(
                    "  [grey]    winget install --id Git.Git -e --source winget[/]");
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                AnsiConsole.MarkupLine("  [cyan]macOS — run in terminal:[/]");
                AnsiConsole.MarkupLine("  [grey]    brew install git[/]");
                AnsiConsole.MarkupLine("  [grey]  or: xcode-select --install[/]");
            }
            else
            {
                AnsiConsole.MarkupLine("  [cyan]Linux — run in terminal:[/]");
                AnsiConsole.MarkupLine("  [grey]    sudo apt install git        (Ubuntu/Debian)[/]");
                AnsiConsole.MarkupLine("  [grey]    sudo dnf install git        (Fedora)[/]");
                AnsiConsole.MarkupLine("  [grey]    sudo pacman -S git          (Arch)[/]");
            }

            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine(
                "  [grey]After installing, restart your terminal and run gitninja again.[/]");
            AnsiConsole.WriteLine();
        }

        // ── Working directory resolver ────────────────────────────────────────
        static string? ResolveWorkingDirectory(UpdateCheckResult? pendingUpdate, SettingsService settings)
        {
            var current = Directory.GetCurrentDirectory();

            bool isInstalledLocation =
                current.Contains("Program Files") ||
                current.Contains("Program Files (x86)");

            bool isBuildOutput =
                current.Contains("bin\\Debug") || current.Contains("bin/Debug") ||
                current.Contains("bin\\Release") || current.Contains("bin/Release");

            if (!isInstalledLocation && !isBuildOutput)
                return current;

            AnsiConsole.MarkupLine(isInstalledLocation
                ? "  [yellow]  GitNinja is running from the installation folder.[/]"
                : "  [yellow]  Running from build output directory.[/]");
            AnsiConsole.WriteLine();

            while (true)
            {
                var recents = settings.GetRecentProjects();

                var choices = new List<string>();
                if (pendingUpdate?.UpdateAvailable == true &&
                    !string.IsNullOrWhiteSpace(pendingUpdate.InstallerDownloadUrl))
                {
                    choices.Add($"Install update v{pendingUpdate.LatestVersion}");
                }

                foreach (var path in recents)
                    choices.Add($"Open  {Path.GetFileName(path)}  —  {path}");

                choices.Add("Browse to a project folder");
                choices.Add("Type a folder path manually");
                choices.Add("Check for Updates");
                choices.Add("Exit");

                var pick = AnsiConsole.Prompt(
                    new SelectionPrompt<string>()
                        .Title("[cyan]  What would you like to do?[/]")
                        .PageSize(12)
                        .AddChoices(choices)
                );

                AnsiConsole.WriteLine();

                if (pick.StartsWith("Install update"))
                {
                    RunUpdateAndRestart(pendingUpdate!);
                    return null;
                }

                if (pick.StartsWith("Open  "))
                {
                    var path = recents.FirstOrDefault(p =>
                        pick.EndsWith(p, StringComparison.OrdinalIgnoreCase));

                    if (path != null && IsGitRepository(path))
                    {
                        Directory.SetCurrentDirectory(path);
                        settings.AddRecentProject(path);
                        AnsiConsole.MarkupLine(
                            $"  [green]✔  Opened: {Markup.Escape(path)}[/]");
                        AnsiConsole.WriteLine();
                        return path;
                    }

                    AnsiConsole.MarkupLine(
                        "  [red]✖  That folder is no longer a valid Git repository.[/]");
                    AnsiConsole.WriteLine();
                    continue;
                }

                switch (pick)
                {
                    case "Browse to a project folder":
                        var browsed = BrowseDirectoriesWithDrives();
                        if (browsed == null) break;

                        if (IsGitRepository(browsed))
                        {
                            Directory.SetCurrentDirectory(browsed);
                            settings.AddRecentProject(browsed);
                            return browsed;
                        }

                        AnsiConsole.MarkupLine(
                            $"  [yellow]⚠  '{Markup.Escape(browsed)}' is not a Git repository.[/]");
                        AnsiConsole.MarkupLine(
                            "  [grey]  Browse deeper to find your project folder.[/]");
                        AnsiConsole.WriteLine();

                        var deeper = BrowseDirectories(browsed);
                        if (deeper != null && IsGitRepository(deeper))
                        {
                            Directory.SetCurrentDirectory(deeper);
                            settings.AddRecentProject(deeper);
                            return deeper;
                        }
                        break;

                    case "Type a folder path manually":
                        var typed = AskForPathWithRetry();
                        if (typed != null)
                        {
                            settings.AddRecentProject(typed);
                            return typed;
                        }
                        break;

                    case "Check for Updates":
                        new UpdateCommand(preview: false).Execute();
                        pendingUpdate = RefreshUpdateStatus();
                        AnsiConsole.WriteLine();
                        AnsiConsole.MarkupLine("[grey]  Press any key to continue...[/]");
                        Console.ReadKey(true);
                        AnsiConsole.Clear();
                        ShowBanner();
                        break;

                    case "Exit":
                        return null;
                }
            }
        }

        // ── Refresh update status after manual check ──────────────────────────
        static UpdateCheckResult? RefreshUpdateStatus()
        {
            try
            {
                var svc = new UpdateService(GetVersion(), "srvbiswas07", "gitninja");
                return svc.CheckSilentAsync().GetAwaiter().GetResult();
            }
            catch { return null; }
        }

        // ── Download and install update ───────────────────────────────────────
        static void RunUpdateAndRestart(UpdateCheckResult update)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.Write(new Rule("[yellow]Update GitNinja[/]").RuleStyle("yellow"));
            AnsiConsole.WriteLine();

            // Guard — no installer URL
            if (string.IsNullOrWhiteSpace(update.InstallerDownloadUrl))
            {
                OutputService.Warning("No installer file found in this release.");
                AnsiConsole.MarkupLine(
                    $"  [grey]Download manually: {Markup.Escape(update.ReleasePageUrl)}[/]");
                AnsiConsole.WriteLine();
                AnsiConsole.MarkupLine("[grey]  Press any key to continue...[/]");
                Console.ReadKey(true);
                return;
            }

            var updateService = new UpdateService(
                update.CurrentVersion, "srvbiswas07", "gitninja");

            // Download with progress bar
            var installerPath = updateService
                .DownloadInstallerAsync(update.InstallerDownloadUrl, update.LatestVersion)
                .GetAwaiter().GetResult();

            if (installerPath == null)
            {
                OutputService.Error("Download failed. Try again or download manually.");
                AnsiConsole.MarkupLine(
                    $"  [grey]Release page: {Markup.Escape(update.ReleasePageUrl)}[/]");
                AnsiConsole.WriteLine();
                AnsiConsole.MarkupLine("[grey]  Press any key to continue...[/]");
                Console.ReadKey(true);
                return;
            }

            AnsiConsole.WriteLine();

            // Ask before installing
            var confirmed = AnsiConsole.Confirm(
                "  [cyan]Ready to install. GitNinja will close and the installer will open. Continue?[/]",
                defaultValue: true);

            if (!confirmed)
            {
                AnsiConsole.WriteLine();
                OutputService.Info($"Installer saved at: {installerPath}");
                OutputService.Info("Run it manually whenever you are ready.");
                AnsiConsole.WriteLine();
                AnsiConsole.MarkupLine("[grey]  Press any key to continue...[/]");
                Console.ReadKey(true);
                return;
            }

            AnsiConsole.WriteLine();
            updateService.LaunchInstaller(installerPath);
            Task.Delay(1500).Wait();
            Environment.Exit(0);
        }

        // ── Helper: check if path is git repo ────────────────────────────────
        static bool IsGitRepository(string path) =>
            Directory.Exists(Path.Combine(path, ".git")) ||
            File.Exists(Path.Combine(path, ".git"));

        // ── Helper: ask for path with retry ──────────────────────────────────
        static string? AskForPathWithRetry()
        {
            while (true)
            {
                AnsiConsole.MarkupLine(
                    "  [grey]Enter a full path like: C:\\Projects\\MyApp[/]");
                AnsiConsole.MarkupLine(
                    "  [grey]Type 'back' to return to previous menu[/]");
                AnsiConsole.WriteLine();

                var path = AnsiConsole
                    .Ask<string>("  [cyan]Enter full path to your project:[/]")
                    .Trim();

                if (path.ToLowerInvariant() == "back") return null;

                path = AutoCorrectPath(path);

                if (!Directory.Exists(path))
                {
                    AnsiConsole.WriteLine();
                    AnsiConsole.MarkupLine(
                        $"  [red]✖  Directory not found: {Markup.Escape(path)}[/]");
                    AnsiConsole.MarkupLine(
                        "  [yellow]  Please try again or type 'back' to return.[/]");
                    AnsiConsole.WriteLine();
                    continue;
                }

                AnsiConsole.WriteLine();
                AnsiConsole.MarkupLine(
                    $"  [green]✔  Navigated to: {Markup.Escape(path)}[/]");
                AnsiConsole.WriteLine();
                return path;
            }
        }

        // ── Helper: auto-correct short path input ─────────────────────────────
        static string AutoCorrectPath(string path)
        {
            if (path.Length == 1 && char.IsLetter(path[0]))
                return path + ":\\";
            if (path.Length == 2 && char.IsLetter(path[0]) && path[1] == ':')
                return path + "\\";
            return path.Trim();
        }

        // ── Helper: browse from drive selection ───────────────────────────────
        static string? BrowseDirectoriesWithDrives()
        {
            var drives = DriveInfo.GetDrives()
                .Where(d => d.IsReady)
                .Select(d => $"{d.Name} ({FormatBytes(d.TotalFreeSpace)} free)")
                .ToList();

            drives.Add("Cancel (go back)");

            var selected = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[cyan]  Select a drive:[/]")
                    .PageSize(10)
                    .AddChoices(drives)
            );

            if (selected == "Cancel (go back)") return null;

            var driveRoot = selected.Substring(0, 3);
            return BrowseDirectories(driveRoot);
        }

        // ── Helper: format bytes ──────────────────────────────────────────────
        static string FormatBytes(long bytes)
        {
            string[] sizes = { "B", "KB", "MB", "GB", "TB" };
            int order = 0;
            double size = bytes;
            while (size >= 1024 && order < sizes.Length - 1)
            {
                order++;
                size /= 1024;
            }
            return $"{size:0.##} {sizes[order]}";
        }

        // ── Helper: folder browser ────────────────────────────────────────────
        static string? BrowseDirectories(string startPath)
        {
            var current = startPath;

            while (true)
            {
                AnsiConsole.MarkupLine($"  [grey]Current: {Markup.Escape(current)}[/]");
                AnsiConsole.WriteLine();

                var entries = new List<string>();
                var parent = Directory.GetParent(current);
                bool isDriveRoot =
                    current.EndsWith(":\\") || current.EndsWith(":");

                if (!isDriveRoot && parent != null)
                    entries.Add("Go up to parent folder");
                else if (isDriveRoot)
                    entries.Add("Back to drive selection");

                try
                {
                    var dirs = Directory.GetDirectories(current)
                        .Select(d => Path.GetFileName(d) ?? d)
                        .Where(d => !d.StartsWith("."))
                        .OrderBy(d => d)
                        .ToList();
                    entries.AddRange(dirs);
                }
                catch (Exception ex)
                {
                    AnsiConsole.MarkupLine(
                        $"  [red]✖  Cannot read directory: {Markup.Escape(ex.Message)}[/]");
                    return null;
                }

                entries.Add("Use this folder");
                entries.Add("Cancel (go back)");

                var choice = AnsiConsole.Prompt(
                    new SelectionPrompt<string>()
                        .Title("[cyan]  Select a folder:[/]")
                        .PageSize(15)
                        .AddChoices(entries)
                );

                AnsiConsole.WriteLine();

                switch (choice)
                {
                    case "Use this folder": return current;
                    case "Cancel (go back)": return null;
                    case "Back to drive selection": return null;
                    case "Go up to parent folder":
                        current = parent!.FullName;
                        break;
                    default:
                        current = Path.Combine(current, choice);
                        break;
                }
            }
        }

        // ── Not a git repo handler ────────────────────────────────────────────
        static void HandleNotAGitRepo(string workingDir, GitRunner runner,
            ContextAnalyzer analyzer, SafetyService safety, SuggestionService suggest)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.Write(new Rule("[yellow]No Git Repository Found[/]").RuleStyle("yellow"));
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine($"  [yellow]⚠  '{Markup.Escape(workingDir)}'[/]");
            AnsiConsole.MarkupLine("  [grey]  This folder is not a Git repository.[/]");
            AnsiConsole.WriteLine();

            var choice = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[cyan]  What would you like to do?[/]")
                    .AddChoices(new[]
                    {
                        "Initialize a new Git repo here  (git init)",
                        "Navigate to a different folder",
                        "Exit"
                    })
            );

            AnsiConsole.WriteLine();

            switch (choice)
            {
                case "Initialize a new Git repo here  (git init)":
                    InitializeRepo(workingDir, runner, analyzer, safety, suggest);
                    break;

                case "Navigate to a different folder":
                    var newDir = BrowseDirectories(workingDir);
                    if (newDir != null)
                    {
                        var newRunner = new GitRunner(newDir);
                        var newAnalyzer = new ContextAnalyzer(newRunner);

                        if (!newRunner.IsGitRepository())
                        {
                            OutputService.Error("That folder is also not a Git repository.");
                        }
                        else
                        {
                            var newSafety = new SafetyService(newAnalyzer);
                            var newSuggest = new SuggestionService(newRunner);
                            RunMenu(newRunner, newAnalyzer, newSafety, newSuggest);
                        }
                    }
                    break;

                case "Exit":
                    AnsiConsole.MarkupLine("  [grey]Bye! 👋[/]");
                    break;
            }
        }

        static void InitializeRepo(string path, GitRunner runner,
            ContextAnalyzer analyzer, SafetyService safety, SuggestionService suggest)
        {
            var result = runner.Run("init");
            if (!result.Success)
            {
                OutputService.Error($"git init failed: {result.Error}");
                return;
            }

            OutputService.Success("Git repository initialized!");
            AnsiConsole.WriteLine();

            var branch = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[cyan]  Default branch name:[/]")
                    .AddChoices("main", "master", "develop")
            );

            runner.Run($"checkout -b {branch}");
            OutputService.Success($"Default branch set to '{branch}'");
            AnsiConsole.WriteLine();

            RunMenu(runner, analyzer, safety, suggest);
        }

        // ── Open URL cross-platform ───────────────────────────────────────────
        static void OpenUrl(string url)
        {
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                    Process.Start("open", url);
                else
                    Process.Start("xdg-open", url);
            }
            catch
            {
                AnsiConsole.MarkupLine(
                    $"  [grey]Could not open browser. Visit manually: {url}[/]");
            }
        }

        // ── Interactive menu ──────────────────────────────────────────────────
        static void RunMenu(GitRunner runner, ContextAnalyzer analyzer,
            SafetyService safety, SuggestionService suggestion)
        {
            string? lastCommand = null;
            var firstRender = true;

            while (true)
            {
                if (!firstRender)
                    AnsiConsole.Clear();
                firstRender = false;

                var context = analyzer.Analyze();
                RenderContextHeader(context);

                var options = BuildMainMenu(context);
                var initialCommand = options[0].IsRecommended ? null : lastCommand;

                var pick = HotkeyMenu.Show(
                    "What do you want to do?",
                    options,
                    pageSize: 12,
                    initialCommand: initialCommand);

                if (pick == null || pick.Command == "exit")
                {
                    AnsiConsole.MarkupLine("  [grey]Bye! 👋[/]");
                    break;
                }

                AnsiConsole.WriteLine();

                lastCommand = pick.Command;
                var success = RunCommand(pick.Command, false, runner, analyzer, safety, suggestion);

                var quickCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "start", "checkout", "save", "sync", "cleanup", "undo"
                };

                if (success && quickCommands.Contains(pick.Command))
                {
                    AnsiConsole.MarkupLine("[grey]  Returning to menu...[/]");
                    Thread.Sleep(1200);
                }
                else
                {
                    AnsiConsole.WriteLine();
                    AnsiConsole.MarkupLine("[grey]  Press any key to return to menu...[/]");
                    Console.ReadKey(intercept: true);
                }
            }
        }

        // ── Main menu definition with smart recommendation ────────────────────
        static List<MenuOption> BuildMainMenu(RepositoryContext context)
        {
            var options = new List<MenuOption>
            {
                new() { Command = "start",    Label = "start",    Description = "Create a new branch from latest main", Hotkey = "n" },
                new() { Command = "checkout", Label = "checkout", Description = "Switch to an existing branch",         Hotkey = "c" },
                new() { Command = "save",     Label = "save",     Description = "Stage, commit and push my changes",    Hotkey = "s" },
                new() { Command = "sync",     Label = "sync",     Description = "Pull latest main into my branch",      Hotkey = "y" },
                new() { Command = "status",   Label = "status",   Description = "Show branch and file status",          Hotkey = "i" },
                new() { Command = "cleanup",  Label = "cleanup",  Description = "Delete merged branches",               Hotkey = "x" },
                new() { Command = "undo",     Label = "undo",     Description = "Undo last commit safely",              Hotkey = "u" },
                new() { Command = "update",   Label = "update",   Description = "Check for GitNinja updates",           Hotkey = "p" },
                new() { Command = "help",     Label = "help",     Description = "Show all commands",                    Hotkey = "h" },
                new() { Command = "exit",     Label = "exit",     Description = "Quit",                                 Hotkey = "q" },
            };

            // Decide the single most useful next action
            string? recommended = null;
            string? reason = null;

            if (context.IsDetachedHead)
            {
                recommended = "checkout";
                reason = "HEAD is detached — pick a branch";
            }
            else if (SafetyService.ProtectedBranches.Contains(context.CurrentBranch.ToLowerInvariant()))
            {
                recommended = "start";
                reason = "You're on a protected branch";
            }
            else if (context.HasUncommittedChanges)
            {
                recommended = "save";
                reason = $"{context.ChangedFiles.Count} file(s) waiting to be saved";
            }
            else if (context.IsBehindOrigin)
            {
                recommended = "sync";
                reason = $"Behind origin by {context.CommitsBehind} commit(s)";
            }
            else if (context.IsAheadOfOrigin)
            {
                recommended = "sync";
                reason = $"{context.CommitsAhead} commit(s) not pushed yet";
            }

            if (recommended != null)
            {
                var index = options.FindIndex(o => o.Command == recommended);
                if (index >= 0)
                {
                    var option = options[index];
                    options.RemoveAt(index);
                    options.Insert(0, new MenuOption
                    {
                        Command = option.Command,
                        Label = option.Label,
                        Description = $"{option.Description} · {reason}",
                        Hotkey = option.Hotkey,
                        IsRecommended = true
                    });
                }
            }

            return options;
        }

        // ── Status header shown above the menu ────────────────────────────────
        static void RenderContextHeader(RepositoryContext context)
        {
            var repoName = string.IsNullOrEmpty(context.RepoName)
                ? Path.GetFileName(Directory.GetCurrentDirectory())
                : context.RepoName;

            AnsiConsole.Write(new Rule(
                $"[blue]GitNinja[/] [grey]›[/] [white]{Markup.Escape(repoName)}[/]")
                .RuleStyle("grey"));
            AnsiConsole.WriteLine();

            var branchValue = context.IsDetachedHead
                ? $"[red]{Markup.Escape(context.CurrentBranch)}[/]"
                : $"[white]{Markup.Escape(context.CurrentBranch)}[/]";

            AnsiConsole.MarkupLine($"  [cyan]{"Branch:",-10}[/] {branchValue}");

            if (context.HasUncommittedChanges)
                AnsiConsole.MarkupLine(
                    $"  [cyan]{"Changes:",-10}[/] [yellow]{context.ChangedFiles.Count} file(s) not committed[/]");
            else
                AnsiConsole.MarkupLine(
                    $"  [cyan]{"Status:",-10}[/] [green]Working tree clean[/]");

            if (context.HasUpstream)
            {
                var ahead = context.CommitsAhead ?? 0;
                var behind = context.CommitsBehind ?? 0;

                if (ahead == 0 && behind == 0)
                    AnsiConsole.MarkupLine(
                        $"  [cyan]{"Remote:",-10}[/] [green]Up to date with origin[/]");
                else
                    AnsiConsole.MarkupLine(
                        $"  [cyan]{"Remote:",-10}[/] [yellow]{ahead} ahead · {behind} behind origin[/]");
            }
            else
            {
                AnsiConsole.MarkupLine(
                    $"  [cyan]{"Remote:",-10}[/] [grey]No upstream — branch not pushed yet[/]");
            }

            if (!string.IsNullOrEmpty(context.LastCommitHash))
                AnsiConsole.MarkupLine(
                    $"  [cyan]{"Last:",-10}[/] [grey]{Markup.Escape(context.LastCommitHash)} {Markup.Escape(context.LastCommitSubject ?? "")} · {Markup.Escape(context.LastCommitAge ?? "")}[/]");

            AnsiConsole.WriteLine();
        }

        // ── Command router ────────────────────────────────────────────────────
        static bool RunCommand(string command, bool preview,
            GitRunner runner, ContextAnalyzer analyzer,
            SafetyService safety, SuggestionService suggestion)
        {
            switch (command)
            {
                case "start":
                    return new StartCommand(runner, analyzer, safety, preview).Execute();
                case "checkout":
                    return new CheckoutCommand(runner, analyzer, preview).Execute();
                case "save":
                    return new SaveCommand(runner, analyzer, safety, suggestion, preview).Execute();
                case "sync":
                    return new SyncCommand(runner, analyzer, preview).Execute();
                case "status":
                    new StatusCommand(analyzer).Execute();
                    return true;
                case "cleanup":
                    return new CleanupCommand(runner, analyzer, safety, preview).Execute();
                case "undo":
                    return new UndoCommand(runner, safety, preview).Execute();
                case "update":
                    return new UpdateCommand(preview).Execute();
                case "help":
                    ShowHelp();
                    return true;
                default:
                    AnsiConsole.MarkupLine(
                        $"  [red]✖  Unknown command '[white]{Markup.Escape(command)}[/]'[/]");
                    AnsiConsole.MarkupLine(
                        "  [grey]  Run [white]gitninja --help[/] to see all commands.[/]");
                    return false;
            }
        }

        // ── Banner ────────────────────────────────────────────────────────────
        static void ShowBanner()
        {
            AnsiConsole.WriteLine();
            AnsiConsole.Write(
                new FigletText("GitNinja")
                    .Centered()
                    .Color(Color.Blue));
            AnsiConsole.MarkupLine($"[grey]        Smart Git Workflow CLI — v{GetVersion()}[/]");
            AnsiConsole.WriteLine();
        }

        // ── Help table ────────────────────────────────────────────────────────
        static void ShowHelp()
        {
            AnsiConsole.WriteLine();

            var table = new Table()
                .Border(TableBorder.Rounded)
                .BorderColor(Color.Grey)
                .Title("[cyan]GitNinja Commands[/]")
                .AddColumn(new TableColumn("[cyan]Command[/]").Width(12))
                .AddColumn(new TableColumn("[cyan]What it does[/]"))
                .AddColumn(new TableColumn("[cyan]Example[/]").Width(30));

            table.AddRow("[white]start[/]", "Create new branch from latest main", "[grey]gitninja start[/]");
            table.AddRow("[white]checkout[/]", "Switch to an existing branch", "[grey]gitninja checkout[/]");
            table.AddRow("[white]save[/]", "Stage, commit and push changes", "[grey]gitninja save[/]");
            table.AddRow("[white]sync[/]", "Pull latest main into your branch", "[grey]gitninja sync[/]");
            table.AddRow("[white]status[/]", "Show branch and file status", "[grey]gitninja status[/]");
            table.AddRow("[white]cleanup[/]", "Delete all merged branches", "[grey]gitninja cleanup[/]");
            table.AddRow("[white]undo[/]", "Safely undo the last commit", "[grey]gitninja undo[/]");
            table.AddRow("[white]update[/]", "Check for and install updates", "[grey]gitninja update[/]");
            table.AddRow("[white]help[/]", "Show this screen", "[grey]gitninja help[/]");

            AnsiConsole.Write(table);
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine(
                "  [grey]Tip: add [white]--preview[/] to any command to see what runs without executing.[/]");
            AnsiConsole.MarkupLine(
                "  [grey]Tip: run [white]gitninja[/] with no args for the interactive menu.[/]");
            AnsiConsole.MarkupLine(
                "  [grey]Tip: [white]gitninja --version[/] prints the version, [white]--help[/] shows this screen.[/]");
            AnsiConsole.WriteLine();
        }
    }
}
