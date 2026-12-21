using System.Windows;
using System.Windows.Controls;

namespace FilmPick;

public partial class MainWindow
{
    private long lastSelection;
    private void StartSelection(string path, bool navigate)
    {
        var play = navigate && ui.AutoPlay && !scanningInBenchmark;
        var now = Environment.TickCount64;
        var rapid = play && now - lastSelection < 150;
        lastSelection = now;
        LoadVideo(path, 0, resume: play, playAfter: rapid ? now + 150 : 0);
    }

    private void PlaybackOptions(object sender, RoutedEventArgs args)
    {
        var menu = new ContextMenu { PlacementTarget = (Button)sender };
        void Add(string label, bool value, Action<bool> apply)
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = value, StaysOpenOnClick = true };
            item.Click += (_, _) => apply(item.IsChecked);
            menu.Items.Add(item);
        }
        Add("切片后自动播放", ui.AutoPlay, v => { ui = ui with { AutoPlay = v }; SaveUi(); });
        Add("播完切换下一条", ui.NextOnEnd, v => { ui = ui with { NextOnEnd = v }; SaveUi(); });
        Add("标记后跳到下一条", session.AutoAdvance, v => { AutoBox.IsChecked = session.AutoAdvance = v; QueueSave(); });
        if (!SpeedMenuButton.IsVisible)
        {
            menu.Items.Add(new Separator());
            var speed = new MenuItem { Header = "选择倍速…" };
            speed.Click += (_, _) => OpenSpeedMenu(SpeedButton, new RoutedEventArgs());
            menu.Items.Add(speed);
            var reload = new MenuItem { Header = "重新加载预览" };
            reload.Click += (_, _) => ReloadPreview(this, new RoutedEventArgs());
            menu.Items.Add(reload);
        }
        menu.IsOpen = true;
    }
}
