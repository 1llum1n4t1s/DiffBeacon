using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;

namespace DiffBeacon.App;

/// <summary>
/// 本家の「追加プロパティ」ダイアログ（Merge.rc の IDD_DIRADDITIONALPROPS）。
/// 左に選べる項目、右に表示する項目を置き、&gt; で追加、&lt; で削除、&lt;&lt; ですべて削除する。
/// 項目はファイルのバージョン情報の文字列だけ。Windows のシェルが列挙する System.* は Native AOT と macOS では読まない。
/// </summary>
internal sealed class FolderAdditionalPropertiesDialog : Window
{
    /// <summary>headless検証用: ダイアログを表示した直後に呼ぶ。</summary>
    internal static Action<FolderAdditionalPropertiesDialog>? Shown { get; set; }

    private readonly ListBox _available = new() { Name = "FolderPropertiesAvailable", Height = 240 };
    private readonly ListBox _selected = new() { Name = "FolderPropertiesSelected", Height = 240 };
    private readonly Button _add = new() { Content = ">", Name = "FolderPropertiesAdd", Width = 36 };
    private readonly Button _remove = new() { Content = "<", Name = "FolderPropertiesRemove", Width = 36 };
    private readonly Button _removeAll = new() { Content = "<<", Name = "FolderPropertiesRemoveAll", Width = 36 };
    private readonly Button _ok = new() { Content = UiText.Phrase("OK"), Name = "FolderPropertiesOk", MinWidth = 70, IsDefault = true };
    private readonly Button _cancel = new() { Content = UiText.Phrase("Cancel"), Name = "FolderPropertiesCancel", MinWidth = 70, IsCancel = true };
    private readonly List<FolderColumn> _chosen = [];

    internal FolderAdditionalPropertiesDialog(IReadOnlyList<FolderColumn> selected)
    {
        Title = UiText.Phrase("Additional Properties");
        Width = 560; Height = 360; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        foreach (var column in selected.Where(column => FolderColumnCatalog.PropertyColumns.Contains(column) && !_chosen.Contains(column)))
            _chosen.Add(column);
        var template = new FuncDataTemplate<FolderColumn>((column, _) =>
            new TextBlock { Text = FolderColumnCatalog.Info(column, false).Title }, false);
        _available.ItemTemplate = template;
        _selected.ItemTemplate = template;
        Reload();

        var buttons = new StackPanel
        {
            Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0),
            Children = { _add, _remove, _removeAll },
        };
        var lists = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Margin = new Thickness(12) };
        lists.Children.Add(ListFrame(_available, "バージョン情報"));
        Grid.SetColumn(buttons, 1); lists.Children.Add(buttons);
        var selectedHost = ListFrame(_selected, "表示するプロパティ");
        Grid.SetColumn(selectedHost, 2); lists.Children.Add(selectedHost);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Margin = new Thickness(12),
            Children = { _ok, _cancel },
        };
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer); root.Children.Add(lists);
        Content = root;

        _add.Click += (_, _) => AddSelected();
        _remove.Click += (_, _) => RemoveSelected();
        _removeAll.Click += (_, _) => { _chosen.Clear(); Reload(); };
        _ok.Click += (_, _) => Close(_chosen.ToArray());
        _cancel.Click += (_, _) => Close(null);
    }

    /// <summary>見出しと一覧を一つにまとめる。</summary>
    private static StackPanel ListFrame(ListBox list, string caption) => new()
    {
        Children =
        {
            new TextBlock { Text = caption, Margin = new Thickness(0, 0, 0, 4) },
            list,
        },
    };

    /// <summary>左で選んだ項目を右へ移す。</summary>
    private void AddSelected()
    {
        if (_available.SelectedItem is not FolderColumn column || _chosen.Contains(column)) return;
        _chosen.Add(column);
        Reload();
    }

    /// <summary>右で選んだ項目を戻す。</summary>
    private void RemoveSelected()
    {
        if (_selected.SelectedItem is not FolderColumn column) return;
        _chosen.Remove(column);
        Reload();
    }

    /// <summary>左右の一覧を、選んだ項目に合わせて作り直す。</summary>
    private void Reload()
    {
        _available.Items.Clear();
        foreach (var column in FolderColumnCatalog.PropertyColumns.Where(column => !_chosen.Contains(column)))
            _available.Items.Add(column);
        _selected.Items.Clear();
        foreach (var column in _chosen) _selected.Items.Add(column);
    }

    internal Button AddButton => _add;
    internal Button RemoveButton => _remove;
    internal Button RemoveAllButton => _removeAll;
    internal Button OkButton => _ok;
    internal Button CancelButton => _cancel;

    /// <summary>左の一覧でその列を選ぶ。</summary>
    internal void SelectAvailable(FolderColumn column) => _available.SelectedItem = column;

    /// <summary>右の一覧でその列を選ぶ。</summary>
    internal void SelectChosen(FolderColumn column) => _selected.SelectedItem = column;

    internal Task<FolderColumn[]?> ShowAsync(Window owner)
    {
        var result = ShowDialog<FolderColumn[]?>(owner);
        Shown?.Invoke(this);
        return result;
    }
}
