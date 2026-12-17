using System;
using System.IO;
using System.Text.Json;

namespace GitNinja.Services
{
    public class SettingsService
    {
        private const int MaxRecentProjects = 5;

        private readonly string _settingsPath;
        private GitNinjaSettings _settings = null!;

        public SettingsService()
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var appFolder = Path.Combine(appData, "GitNinja");

            if (!Directory.Exists(appFolder))
                Directory.CreateDirectory(appFolder);

            _settingsPath = Path.Combine(appFolder, "settings.json");
            LoadSettings();
        }

        private void LoadSettings()
        {
            if (File.Exists(_settingsPath))
            {
                try
                {
                    var json = File.ReadAllText(_settingsPath);
                    _settings = JsonSerializer.Deserialize<GitNinjaSettings>(json) ?? new GitNinjaSettings();
                }
                catch
                {
                    _settings = new GitNinjaSettings();
                }
            }
            else
            {
                _settings = new GitNinjaSettings();
            }

            _settings.RecentProjects ??= new List<string>();
        }

        public void SaveSettings()
        {
            try
            {
                var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_settingsPath, json);
            }
            catch { /* Silently fail if can't save */ }
        }

        public string? LastProjectPath
        {
            get => _settings.LastProjectPath;
            set
            {
                _settings.LastProjectPath = value;
                SaveSettings();
            }
        }

        public bool HasLastProject => !string.IsNullOrEmpty(LastProjectPath) && Directory.Exists(LastProjectPath);

        public DateTime? LastUpdateCheckUtc
        {
            get => _settings.LastUpdateCheckUtc;
            set
            {
                _settings.LastUpdateCheckUtc = value;
                SaveSettings();
            }
        }

        public bool ShouldCheckForUpdates(TimeSpan interval)
        {
            if (_settings.LastUpdateCheckUtc is not { } last) return true;
            return DateTime.UtcNow - last >= interval;
        }

        public IReadOnlyList<string> GetRecentProjects()
        {
            return (_settings.RecentProjects ?? new List<string>())
                .Where(Directory.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxRecentProjects)
                .ToList();
        }

        public void AddRecentProject(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;

            var normalized = Path.GetFullPath(path);
            var list = _settings.RecentProjects ??= new List<string>();

            list.RemoveAll(p => string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, normalized);

            if (list.Count > MaxRecentProjects)
                list.RemoveRange(MaxRecentProjects, list.Count - MaxRecentProjects);

            _settings.LastProjectPath = normalized;
            SaveSettings();
        }
    }

    public class GitNinjaSettings
    {
        public string? LastProjectPath { get; set; }
        public List<string> RecentProjects { get; set; } = new();
        public DateTime? LastUpdateCheckUtc { get; set; }
    }
}
