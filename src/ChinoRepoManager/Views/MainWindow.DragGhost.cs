using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ChinoRepoManager.Views;

/// <summary>
/// The dragged tag, or the name of a dragged repository, in a frame that moves with the mouse. It keeps the distance to the
/// mouse it had when the button went down.
/// </summary>
public partial class MainWindow
{
    private Point _ghostStart; // in DragLayer
    private Point _grab;       // the mouse then, in the window
    private int _ghostRun;     // so the end of an earlier drag's animation does not hide the next ghost

    private void ShowGhost(Point grab, Point start, Brush? dot, string title, Size? size = null)
    {
        _ghostRun++;
        StopGhostAnimations();
        GhostTitle.Text = title;
        GhostDot.Fill = dot;
        GhostDot.Visibility = dot is null ? Visibility.Collapsed : Visibility.Visible;
        (DragGhost.Width, DragGhost.Height) = (size?.Width ?? double.NaN, size?.Height ?? double.NaN);
        (_grab, _ghostStart) = (grab, start);
        (GhostMove.X, GhostMove.Y) = (start.X, start.Y);
        DragGhost.Visibility = Visibility.Visible;
        DragGhost.UpdateLayout(); // its height decides where a tag goes
    }

    private void MoveGhost(Point mouse) =>
        (GhostMove.X, GhostMove.Y) = (_ghostStart.X + mouse.X - _grab.X, _ghostStart.Y + mouse.Y - _grab.Y);

    /// <param name="back">Slides back to where it started, then calls <paramref name="done"/>; otherwise it is gone at once.</param>
    private void HideGhost(bool back, Action? done = null)
    {
        if (!back || !SystemParameters.ClientAreaAnimation)
        {
            DragGhost.Visibility = Visibility.Collapsed;
            done?.Invoke();
            return;
        }
        var run = _ghostRun;
        Animate(GhostMove, TranslateTransform.XProperty, GhostMove.X, _ghostStart.X, SlideTime);
        Animate(GhostMove, TranslateTransform.YProperty, GhostMove.Y, _ghostStart.Y, SlideTime, () =>
        {
            if (run == _ghostRun)
            {
                DragGhost.Visibility = Visibility.Collapsed;
                StopGhostAnimations();
            }
            done?.Invoke();
        });
    }

    private void StopGhostAnimations()
    {
        GhostMove.BeginAnimation(TranslateTransform.XProperty, null);
        GhostMove.BeginAnimation(TranslateTransform.YProperty, null);
    }

    private const int SlideTime = 180;

    private static void Animate(IAnimatable on, DependencyProperty property, double from, double to, int ms, Action? done = null)
    {
        var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        if (done is not null) animation.Completed += (_, _) => done();
        on.BeginAnimation(property, animation);
    }
}
