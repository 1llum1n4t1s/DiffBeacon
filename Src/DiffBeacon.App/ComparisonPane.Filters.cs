using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using DiffBeacon.Core;

namespace DiffBeacon.App;

public sealed partial class ComparisonPane
{
    private readonly CheckBox _ignoreNumbers = new() { Content = "数字を無視" };
    private readonly ComboBox _whitespace = new() { ItemsSource = new[] { "空白: 無視なし", "前後だけ無視", "空白の増減を無視", "すべての空白を無視" }, SelectedIndex = 0, Width = 195 };
    private readonly ComboBox _comments = new() { ItemsSource = new[] { "コメント: 無視なし", "C / C++ / Java", "C#", "Python", "XML / HTML" }, SelectedIndex = 0, Width = 190 };
    private readonly ComboBox _inlineDiffLevel = new() { ItemsSource = new[] { "行内差分: 文字単位", "行内差分: 単語単位" }, SelectedIndex = 0,
        Width = 190, Name = "comparison-inline-diff-level" };
    private readonly CheckBox _breakOnSeparators = new() { Content = "句読点で単語を分割", IsChecked = true, Name = "comparison-break-on-separators" };
    private readonly TextBox _wordBreakSeparators = new() { PlaceholderText = "単語区切り文字", Text = ComparisonOptions.DefaultWordBreakSeparators,
        Width = 260, MaxLength = ComparisonOptions.MaximumWordBreakSeparatorsLength, Name = "comparison-word-break-separators" };
    private SubstitutionRule[] _substitutions = [];
    private readonly TextBlock _substitutionCount = new() { Text = "置換 0件", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) };
    private readonly TextBlock _lineTransformCount = new() { Text = "行変換 0件", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8), Name = "comparison-line-transform-count" };

    private Control CreateAdvancedFilters()
    {
        var panel = new WrapPanel();
        ToolTip.SetTip(_wordBreakSeparators,
            $"句読点として扱う文字を指定します。U+00FF 以下が対象で、最大 {ComparisonOptions.MaximumWordBreakSeparatorsLength} 文字です。");
        foreach (var control in new Control[] { _ignoreNumbers, _whitespace, _comments, _inlineDiffLevel, _breakOnSeparators, _wordBreakSeparators })
        { control.Margin = new Thickness(8, 4); panel.Children.Add(control); }
        AddAction(panel, "置換フィルター…", EditSubstitutionsAsync); panel.Children.Add(_substitutionCount);
        AddAction(panel, "行変換…", EditLineTransformsAsync); panel.Children.Add(_lineTransformCount);
        return panel;
    }
    public void SetAdvancedFilters(bool ignoreNumbers, CommentSyntax syntax, WhitespaceMode whitespace, params SubstitutionRule[] substitutions)
    {
        _ignoreNumbers.IsChecked = ignoreNumbers; _comments.SelectedIndex = (int)syntax; _whitespace.SelectedIndex = (int)whitespace;
        _substitutions = substitutions.ToArray(); _substitutionCount.Text = $"置換 {_substitutions.Count(rule => rule.Enabled)}件";
    }
    public void SetLineTransforms(IReadOnlyList<LineTransformRule> rules)
    {
        var copy = WorkspaceStore.CloneLineTransformRules(rules, _projectMetadata);
        _projectMetadata = _projectMetadata with { LineTransformRules = copy };
        _lineTransformCount.Text = $"行変換 {copy.Length}件";
    }

    private async Task EditLineTransformsAsync()
    {
        var project = _projectMetadata;
        var dialog = new LineTransformDialog(project.LineTransformRules, project);
        var rules = await dialog.ShowDialog<LineTransformRule[]?>(_owner);
        if (rules is null || _disposed) return;
        if (!ReferenceEquals(project, _projectMetadata))
        { _status.Text = "比較設定が変更されたため行変換を適用しませんでした。"; return; }
        SetLineTransforms(rules);
    }
    private async Task EditSubstitutionsAsync()
    {
        var rules = _substitutions.ToList();
        var dialog = new Window { Title = UiText.Phrase("Substitution Filters"), Width = 720, Height = 550, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel();
        var fields = new StackPanel { Spacing = 8 };
        fields.Children.Add(new TextBlock { Text = UiText.Phrase("Changes to the listed pairs below will be ignored or marked as insignificant. Patches are unaffected."), TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        var pattern = new TextBox { PlaceholderText = UiText.Phrase("Fi&nd what:") }; var replacement = new TextBox { PlaceholderText = UiText.Phrase("Re&place with:") };
        fields.Children.Add(pattern); fields.Children.Add(replacement);
        var flags = new WrapPanel(); var enabled = new CheckBox { Content = UiText.Phrase("Enable"), IsChecked = true }; var regex = new CheckBox { Content = UiText.Phrase("Regular &expression"), IsChecked = true };
        var matchCase = new CheckBox { Content = UiText.Phrase("Match &case"), IsChecked = true }; var wholeWord = new CheckBox { Content = UiText.Phrase("Match &whole word only") };
        foreach (var flag in new[] { enabled, regex, matchCase, wholeWord }) { flag.Margin = new Thickness(4); flags.Children.Add(flag); } fields.Children.Add(flags);
        var error = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var list = new ListBox { ItemTemplate = new FuncDataTemplate<SubstitutionRule>((rule, _) => new TextBlock { Text = rule is null ? "" : $"{(rule.Enabled ? "✓" : "—")} {rule.Pattern} → {rule.Replacement}" }) };
        void Refresh(int index = -1) { list.ItemsSource = rules.ToArray(); list.SelectedIndex = index; }
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is SubstitutionRule rule) { pattern.Text = rule.Pattern; replacement.Text = rule.Replacement; enabled.IsChecked = rule.Enabled; regex.IsChecked = rule.UseRegex; matchCase.IsChecked = rule.MatchCase; wholeWord.IsChecked = rule.WholeWord; } };
        var actions = new WrapPanel();
        void Upsert(bool update)
        {
            try
            {
                var rule = new SubstitutionRule(pattern.Text ?? "", replacement.Text ?? "", matchCase.IsChecked == true) { Enabled = enabled.IsChecked == true, UseRegex = regex.IsChecked == true, WholeWord = wholeWord.IsChecked == true };
                TextDiffer.Compare("", "", new ComparisonOptions { SubstitutionRules = [rule] });
                if (update && list.SelectedIndex >= 0) { var index = list.SelectedIndex; rules[index] = rule; Refresh(index); }
                else { rules.Add(rule); Refresh(rules.Count - 1); }
                error.Text = "";
            }
            catch (Exception exception) { error.Text = exception.Message; }
        }
        void Button(string label, Action action) { var button = new Button { Content = label, Margin = new Thickness(4) }; button.Click += (_, _) => action(); actions.Children.Add(button); }
        Button(UiText.Phrase("Add"), () => Upsert(false)); Button("変更", () => Upsert(true));
        Button(UiText.Phrase("Remove"), () => { if (list.SelectedIndex >= 0) { rules.RemoveAt(list.SelectedIndex); Refresh(); } });
        Button("↑", () => { var index = list.SelectedIndex; if (index > 0) { (rules[index - 1], rules[index]) = (rules[index], rules[index - 1]); Refresh(index - 1); } });
        Button("↓", () => { var index = list.SelectedIndex; if (index >= 0 && index + 1 < rules.Count) { (rules[index + 1], rules[index]) = (rules[index], rules[index + 1]); Refresh(index + 1); } });
        var cancel = new Button { Content = UiText.Phrase("Cancel") }; cancel.Click += (_, _) => dialog.Close(false);
        var apply = new Button { Content = UiText.Phrase("&Apply") }; apply.Click += (_, _) => dialog.Close(true);
        var footer = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Children = { cancel, apply } };
        fields.Children.Add(actions); fields.Children.Add(error); DockPanel.SetDock(fields, Dock.Top); panel.Children.Add(fields); panel.Children.Add(list); DialogChrome.Apply(dialog, panel, footer); Refresh();
        if (await dialog.ShowDialog<bool>(_owner)) { _substitutions = rules.ToArray(); _substitutionCount.Text = $"置換 {_substitutions.Count(rule => rule.Enabled)}件"; }
    }
}
