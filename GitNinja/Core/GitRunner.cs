using System.Diagnostics;

namespace GitNinja.Core
{
    public class GitResult
    {
        public bool Success { get; set; }
        public string Output { get; set; } = "";
        public string Error { get; set; } = "";
        public int ExitCode { get; set; }
    }

    public class GitRunner
    {
        private readonly string _workingDirectory;

        public string WorkingDirectory => _workingDirectory;

        public GitRunner(string? workingDirectory = null)
        {
            _workingDirectory = workingDirectory ?? Directory.GetCurrentDirectory();
        }

        public GitResult Run(string arguments) => RunCore(arguments, null);

        /// <summary>
        /// Runs git with individual arguments. Preferred when values may contain
        /// spaces, quotes or other characters that need proper escaping.
        /// </summary>
        public GitResult RunArgs(params string[] arguments) => RunCore(null, arguments);

        private GitResult RunCore(string? arguments, string[]? argumentList)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "git",
                WorkingDirectory = _workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            if (argumentList != null)
            {
                foreach (var arg in argumentList)
                    startInfo.ArgumentList.Add(arg);
            }
            else
            {
                startInfo.Arguments = arguments ?? string.Empty;
            }

            using var process = new Process { StartInfo = startInfo };
            process.Start();

            // Read both streams concurrently so large output can't deadlock.
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            process.WaitForExit();
            Task.WaitAll(outputTask, errorTask);

            return new GitResult
            {
                Success = process.ExitCode == 0,
                Output = outputTask.Result.Trim(),
                Error = errorTask.Result.Trim(),
                ExitCode = process.ExitCode
            };
        }

        public bool IsGitRepository()
        {
            var result = Run("rev-parse --is-inside-work-tree");
            return result.Success;
        }
    }
}
