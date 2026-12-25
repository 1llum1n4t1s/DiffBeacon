using Avalonia.Controls;
using Avalonia.Input;
using DiffBeacon.Core;

namespace DiffBeacon.App;

internal static class PathText
{
    internal static void Trim(TextBox box)
    {
        var trimmed = PathInput.Trim(box.Text);
        if (trimmed != (box.Text ?? "")) box.Text = trimmed;
    }

    // 欄を離れたときと Enter で整える。別のウィンドウへ移っただけ、欄の右クリックメニューを開いただけのフォーカス喪失では書き換えない。
    internal static void OnCommit(TextBox box, Action<TextBox> commit)
    {
        box.LostFocus += (_, _) =>
        {
            if (box.ContextFlyout is { IsOpen: true } menu)
            {
                // メニューは全欄で共有される。別の欄で開いたときに書き換えると閉じてしまうので、閉じてから整える。
                if (menu.Target != box) menu.Closed += OnClosed;
                return;

                void OnClosed(object? s, EventArgs args)
                {
                    menu.Closed -= OnClosed;
                    if (!box.IsFocused && TopLevel.GetTopLevel(box) is not Window { IsActive: false }) commit(box);
                }
            }
            if (TopLevel.GetTopLevel(box) is not Window { IsActive: false }) commit(box);
        };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) commit(box); };
    }
}
