using Spectre.Console;
using Spectre.Console.Rendering;

namespace GitNinja.Services
{
    public sealed class MenuOption
    {
        public required string Command { get; init; }
        public required string Label { get; init; }
        public string Description { get; init; } = "";
        public string? Hotkey { get; init; }
        public bool IsRecommended { get; init; }
    }

    /// <summary>
    /// Arrow-key menu with single-key shortcuts (letters and 1-9),
    /// Enter to select and Esc to go back.
    /// </summary>
    public static class HotkeyMenu
    {
        public static MenuOption? Show(
            string title,
            IReadOnlyList<MenuOption> options,
            int pageSize = 12,
            string? initialCommand = null)
        {
            if (options.Count == 0) return null;

            // Console.ReadKey is unavailable when input is redirected (CI, pipes,
            // some IDE consoles). Fall back to a standard Spectre selection prompt.
            if (Console.IsInputRedirected)
                return ShowFallback(title, options, pageSize);

            var selected = 0;
            if (!string.IsNullOrWhiteSpace(initialCommand))
            {
                for (var i = 0; i < options.Count; i++)
                {
                    if (string.Equals(options[i].Command, initialCommand, StringComparison.OrdinalIgnoreCase))
                    {
                        selected = i;
                        break;
                    }
                }
            }

            var offset = 0;
            MenuOption? result = null;
            var cancelled = false;

            AnsiConsole.Live(Render(title, options, selected, offset, pageSize))
                .AutoClear(true)
                .Start(ctx =>
                {
                    while (true)
                    {
                        if (selected < offset) offset = selected;
                        if (selected >= offset + pageSize) offset = selected - pageSize + 1;
                        if (offset > Math.Max(0, options.Count - pageSize))
                            offset = Math.Max(0, options.Count - pageSize);

                        ctx.UpdateTarget(Render(title, options, selected, offset, pageSize));
                        ctx.Refresh();

                        var key = Console.ReadKey(intercept: true);

                        switch (key.Key)
                        {
                            case ConsoleKey.UpArrow:
                            case ConsoleKey.K:
                                selected = (selected - 1 + options.Count) % options.Count;
                                continue;
                            case ConsoleKey.DownArrow:
                            case ConsoleKey.J:
                                selected = (selected + 1) % options.Count;
                                continue;
                            case ConsoleKey.Enter:
                                result = options[selected];
                                return;
                            case ConsoleKey.Escape:
                                cancelled = true;
                                return;
                        }

                        var ch = key.KeyChar;
                        if (ch == '\0') continue;

                        // Number shortcuts: 1-9
                        if (ch >= '1' && ch <= '9')
                        {
                            var index = ch - '1';
                            if (index < options.Count)
                            {
                                result = options[index];
                                return;
                            }
                            continue;
                        }

                        // Letter shortcuts
                        var hotkeyMatch = options.FirstOrDefault(o =>
                            !string.IsNullOrEmpty(o.Hotkey) &&
                            char.ToLowerInvariant(o.Hotkey![0]) == char.ToLowerInvariant(ch));

                        if (hotkeyMatch != null)
                        {
                            result = hotkeyMatch;
                            return;
                        }

                        if (char.ToLowerInvariant(ch) == 'q')
                        {
                            cancelled = true;
                            return;
                        }
                    }
                });

            return cancelled ? null : result;
        }

        private static MenuOption? ShowFallback(
            string title,
            IReadOnlyList<MenuOption> options,
            int pageSize)
        {
            var labels = options
                .Select(o => $"{(o.IsRecommended ? "★ " : "")}{o.Label}  —  {o.Description}")
                .ToList();

            var chosen = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title($"[cyan]  {Markup.Escape(title)}[/]")
                    .PageSize(pageSize)
                    .AddChoices(labels));

            var index = labels.IndexOf(chosen);
            return index >= 0 ? options[index] : null;
        }

        private static IRenderable Render(
            string title,
            IReadOnlyList<MenuOption> options,
            int selected,
            int offset,
            int pageSize)
        {
            var rows = new List<IRenderable>
            {
                new Markup($"[cyan]  {Markup.Escape(title)}[/]"),
                new Markup("")
            };

            var end = Math.Min(options.Count, offset + pageSize);
            for (var i = offset; i < end; i++)
            {
                var option = options[i];
                var isSelected = i == selected;

                var cursor = isSelected ? "[blue] > [/]" : "   ";
                var star = option.IsRecommended ? "[yellow]★[/] " : "  ";

                var keyHint = !string.IsNullOrEmpty(option.Hotkey)
                    ? $"[grey]{Markup.Escape(option.Hotkey!)}[/]"
                    : $"[grey]{(i < 9 ? (i + 1).ToString() : " ")}[/]";

                var labelColor = isSelected ? "blue" : "white";
                var label = $"[{labelColor}]{Markup.Escape(option.Label.PadRight(10))}[/]";
                var description = string.IsNullOrEmpty(option.Description)
                    ? string.Empty
                    : $"[grey]{Markup.Escape(option.Description)}[/]";

                rows.Add(new Markup($" {cursor}{star}{keyHint} {label}  {description}"));
            }

            rows.Add(new Markup(""));
            rows.Add(new Markup("  [grey]↑/↓ move · Enter select · 1-9 jump · Esc back[/]"));

            return new Rows(rows);
        }
    }
}
