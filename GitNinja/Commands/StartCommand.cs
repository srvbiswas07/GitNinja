using GitNinja.Core;
using GitNinja.Services;
using Spectre.Console;

namespace GitNinja.Commands
{
    public class StartCommand
    {
        private readonly GitRunner _runner;
        private readonly ContextAnalyzer _analyzer;
        private readonly SafetyService _safety;
        private readonly bool _preview;

        public StartCommand(GitRunner runner, ContextAnalyzer analyzer,
                            SafetyService safety, bool preview = false)
        {
            _runner = runner;
            _analyzer = analyzer;
            _safety = safety;
            _preview = preview;
        }

        public bool Execute()
        {
            OutputService.BlankLine();
            var context = _analyzer.Analyze();

            // Already on a child branch
            if (!SafetyService.ProtectedBranches.Contains(context.CurrentBranch.ToLowerInvariant()))
            {
                OutputService.Success($"Already on branch '{context.CurrentBranch}' — ready to code!");
                OutputService.BlankLine();
                return true;
            }

            OutputService.Info($"You are on '{context.CurrentBranch}' — a new branch will be created.");
            OutputService.BlankLine();

            // Branch name input with cancel option
            AnsiConsole.MarkupLine("  [grey]Type 'cancel' to go back to menu[/]");

            var branchName = AnsiConsole.Prompt(
                new TextPrompt<string>("[cyan]  Branch name:[/]")
            ).Trim().Replace(" ", "-").ToLowerInvariant();

            // Handle cancel
            if (branchName == "cancel")
            {
                OutputService.Info("Cancelled. Returning to menu...");
                OutputService.BlankLine();
                return true;
            }

            if (string.IsNullOrEmpty(branchName))
            {
                OutputService.Error("Branch name cannot be empty.");
                return false;
            }

            if (_preview)
            {
                OutputService.Info("Preview — these commands will run:");
                AnsiConsole.MarkupLine($"[grey]    git pull origin {Markup.Escape(context.CurrentBranch)}[/]");
                AnsiConsole.MarkupLine($"[grey]    git checkout -b {Markup.Escape(branchName)}[/]");
                OutputService.BlankLine();
                return true;
            }

            var success = true;

            AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .SpinnerStyle(Style.Parse("blue"))
                .Start($"Pulling latest from origin/{context.CurrentBranch}...", ctx =>
                {
                    var pull = _runner.RunArgs("pull", "origin", context.CurrentBranch);
                    if (!pull.Success)
                    {
                        OutputService.Error($"Pull failed: {pull.Error}");
                        success = false;
                        return;
                    }

                    ctx.Status($"Creating branch '{branchName}'...");
                    var checkout = _runner.RunArgs("checkout", "-b", branchName);
                    if (!checkout.Success)
                    {
                        OutputService.Error($"Could not create branch: {checkout.Error}");
                        success = false;
                    }
                });

            if (success)
                OutputService.Success($"Switched to new branch '{branchName}' — start coding!");

            OutputService.BlankLine();
            return success;
        }
    }
}
