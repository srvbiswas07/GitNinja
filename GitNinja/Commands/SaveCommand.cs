using GitNinja.Core;
using GitNinja.Services;
using Spectre.Console;
using System.Diagnostics;

namespace GitNinja.Commands
{
    public class SaveCommand
    {
        private readonly GitRunner _runner;
        private readonly ContextAnalyzer _analyzer;
        private readonly SafetyService _safety;
        private readonly SuggestionService _suggestion;
        private readonly bool _preview;

        public SaveCommand(GitRunner runner, ContextAnalyzer analyzer,
                           SafetyService safety, SuggestionService suggestion,
                           bool preview = false)
        {
            _runner = runner;
            _analyzer = analyzer;
            _safety = safety;
            _suggestion = suggestion;
            _preview = preview;
        }

        public bool Execute()
        {
            OutputService.BlankLine();
            var context = _analyzer.Analyze();

            // Safety check
            var safety = _safety.CheckCommitSafety();
            if (!safety.IsSafe)
            {
                OutputService.Error(safety.WarningMessage!);
                return false;
            }

            if (!context.HasUncommittedChanges)
            {
                OutputService.Warning("Nothing to commit — working tree is clean.");
                return false;
            }

            // Show files
            OutputService.Info($"Files to be committed ({context.ChangedFiles.Count}):");
            foreach (var file in context.ChangedFiles)
                OutputService.FileRow(file.StatusCode, file.Path, file.IsStaged, file.IsUntracked);
            OutputService.BlankLine();

            // Commit message
            var suggested = _suggestion.SuggestCommitMessage();
            var messageChoice = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[cyan]  Commit message:[/]")
                    .AddChoices(new[] {
                        $"Use suggested:  \"{suggested}\"",
                        "Write my own message"
                    })
            );

            string commitMessage = messageChoice.StartsWith("Use suggested")
                ? suggested
                : AnsiConsole.Ask<string>("[cyan]  Your message:[/]");

            if (string.IsNullOrWhiteSpace(commitMessage))
            {
                OutputService.Error("Commit message cannot be empty.");
                return false;
            }

            if (_preview)
            {
                OutputService.Info("Preview — these commands will run:");
                AnsiConsole.MarkupLine("[grey]    git add .[/]");
                AnsiConsole.MarkupLine($"[grey]    git commit -m \"{Markup.Escape(commitMessage)}\"[/]");
                AnsiConsole.MarkupLine($"[grey]    git push origin {Markup.Escape(context.CurrentBranch)}[/]");
                OutputService.BlankLine();
                return true;
            }

            var success = true;

            // Execute save
            AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .SpinnerStyle(Style.Parse("blue"))
                .Start("Saving changes...", ctx =>
                {
                    ctx.Status("Staging...");
                    var add = _runner.Run("add .");
                    if (!add.Success)
                    {
                        OutputService.Error($"Staging failed: {add.Error}");
                        success = false;
                        return;
                    }

                    ctx.Status("Committing...");
                    var commit = _runner.RunArgs("commit", "-m", commitMessage);
                    if (!commit.Success)
                    {
                        OutputService.Error($"Commit failed: {commit.Error}");
                        success = false;
                        return;
                    }

                    ctx.Status($"Pushing to origin/{context.CurrentBranch}...");
                    var push = _runner.RunArgs("push", "origin", context.CurrentBranch);
                    if (!push.Success)
                    {
                        push = _runner.RunArgs("push", "--set-upstream", "origin", context.CurrentBranch);
                        if (!push.Success)
                        {
                            OutputService.Error($"Push failed: {push.Error}");
                            success = false;
                            return;
                        }
                    }
                });

            if (!success) return false;

            OutputService.Success($"Saved and pushed to origin/{context.CurrentBranch}!");
            OutputService.BlankLine();

            // Offer the PR page — never open it automatically
            if (!SafetyService.ProtectedBranches.Contains(context.CurrentBranch.ToLowerInvariant()))
            {
                var openPr = AnsiConsole.Confirm(
                    "  [cyan]Open the pull request page for this branch?[/]",
                    defaultValue: false);

                if (openPr)
                {
                    OpenPullRequestPage(context.CurrentBranch);
                    OutputService.Info("PR page opened in your browser.");
                    OutputService.BlankLine();
                }
            }

            return true;
        }

        private void OpenPullRequestPage(string branchName)
        {
            var remoteResult = _runner.Run("remote get-url origin");
            if (!remoteResult.Success) return;

            var remoteUrl = remoteResult.Output.Trim();
            var defaultBranch = GetDefaultBranch();
            var prUrl = BuildPrUrl(remoteUrl, defaultBranch, branchName);

            try
            {
                Process.Start(new ProcessStartInfo(prUrl) { UseShellExecute = true });
            }
            catch
            {
                OutputService.Error($"Open manually: {prUrl}");
            }
        }

        private string GetDefaultBranch()
        {
            var result = _runner.Run("symbolic-ref refs/remotes/origin/HEAD --short");
            if (result.Success)
            {
                var output = result.Output.Trim(); // "origin/main" or "origin/master"
                return output.Replace("origin/", "");
            }
            return "main"; // fallback
        }

        private string BuildPrUrl(string remoteUrl, string baseBranch, string headBranch)
        {
            // HTTPS: https://github.com/user/repo.git
            if (remoteUrl.StartsWith("https://github.com/"))
            {
                var clean = remoteUrl.Replace(".git", "");
                return $"{clean}/compare/{baseBranch}...{headBranch}?expand=1";
            }

            // SSH: git@github.com:user/repo.git
            if (remoteUrl.StartsWith("git@github.com:"))
            {
                var clean = remoteUrl.Replace("git@github.com:", "https://github.com/")
                                     .Replace(".git", "");
                return $"{clean}/compare/{baseBranch}...{headBranch}?expand=1";
            }

            return remoteUrl;
        }
    }
}
