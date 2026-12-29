using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AITeam.Models;
using AITeam.Themes;

namespace AITeam.Views;

/// <summary>Biểu tượng tròn cho trạng thái một bước: dấu tích, vòng quay, vòng trống, dấu nhân, dấu chấm than hoặc ô vuông.</summary>
public sealed class StepIcon : FrameworkElement
{
    public static readonly DependencyProperty StateProperty = Register(nameof(State), typeof(StepState), StepState.Waiting, StateChanged);
    public static readonly DependencyProperty AccentProperty = Register(nameof(Accent), typeof(Brush), Brushes.BlueViolet);
    public static readonly DependencyProperty TrackProperty = Register(nameof(Track), typeof(Brush), Brushes.Gray);
    public static readonly DependencyProperty DangerProperty = Register(nameof(Danger), typeof(Brush), Brushes.Red);

    private readonly RotateTransform _turn = new();
    private DispatcherTimer? _timer;

    public StepIcon()
    {
        Width = Height = 18;
        RenderTransform = _turn;
        RenderTransformOrigin = new Point(0.5, 0.5);
        SetResourceReference(AccentProperty, "VioletLine");
        SetResourceReference(TrackProperty, "OutlineLine");
        SetResourceReference(DangerProperty, "RedFill");
        IsVisibleChanged += (_, _) => Spin(); // khuất khỏi màn hình thì thôi quay, để không tốn máy
    }

    public StepState State { get => (StepState)GetValue(StateProperty); set => SetValue(StateProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush Danger { get => (Brush)GetValue(DangerProperty); set => SetValue(DangerProperty, value); }

    private static DependencyProperty Register(string name, Type type, object value, PropertyChangedCallback? changed = null) =>
        DependencyProperty.Register(name, type, typeof(StepIcon), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender, changed));

    private static void StateChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) => ((StepIcon)sender).Spin();

    /// <summary>
    /// Chỉ quay khi đang chạy và đang nhìn thấy, trừ khi Windows tắt hiệu ứng chuyển động.
    /// Quay từng nấc bằng bộ hẹn giờ, vì hiệu ứng liên tục của WPF vẽ lại cửa sổ hàng chục lần mỗi giây và tốn máy.
    /// </summary>
    private void Spin()
    {
        var spin = State == StepState.Running && IsVisible && SystemParameters.ClientAreaAnimation;
        if (spin == _timer is not null) return;
        if (spin)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
            _timer.Tick += (_, _) => _turn.Angle = (_turn.Angle + 45) % 360;
            _timer.Start();
            return;
        }
        _timer!.Stop();
        _timer = null;
        _turn.Angle = 0;
    }

    protected override void OnRender(DrawingContext draw)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        var center = new Point(size / 2, size / 2);
        var radius = size / 2 - 1.25;
        Point At(double x, double y) => new(size * x, size * y);
        Pen Line(Brush brush, double width) => new(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

        switch (State)
        {
            case StepState.Done:
                draw.DrawEllipse(Accent, null, center, size / 2, size / 2);
                var tick = Accent is SolidColorBrush { Color: var color } && ThemePalette.Contrast(Colors.White, color) < 3 ? Brushes.Black : Brushes.White;
                draw.DrawLine(Line(tick, 1.8), At(0.29, 0.52), At(0.44, 0.66));
                draw.DrawLine(Line(tick, 1.8), At(0.44, 0.66), At(0.71, 0.36));
                break;
            case StepState.Failed:
                draw.DrawEllipse(Danger, null, center, size / 2, size / 2);
                draw.DrawLine(Line(Brushes.White, 1.8), At(0.34, 0.34), At(0.66, 0.66));
                draw.DrawLine(Line(Brushes.White, 1.8), At(0.66, 0.34), At(0.34, 0.66));
                break;
            case StepState.Running:
                draw.PushOpacity(0.4);
                draw.DrawEllipse(null, new Pen(Track, 2.5), center, radius, radius);
                draw.Pop();
                var arc = new StreamGeometry();
                using (var path = arc.Open())
                {
                    path.BeginFigure(new Point(center.X, center.Y - radius), false, false);
                    path.ArcTo(new Point(center.X + radius, center.Y), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                }
                draw.DrawGeometry(null, Line(Accent, 2.5), arc);
                break;
            default:
                draw.DrawEllipse(null, new Pen(Track, 1.5), center, radius, radius);
                if (State == StepState.Deciding) // dấu chấm than: cần người dùng quyết định
                {
                    draw.DrawLine(Line(Danger, 2), At(0.5, 0.27), At(0.5, 0.55));
                    draw.DrawEllipse(Danger, null, At(0.5, 0.74), 1.3, 1.3);
                }
                if (State == StepState.Stopped) draw.DrawRectangle(Track, null, new Rect(At(0.35, 0.35), At(0.65, 0.65)));
                break;
        }
    }
}
