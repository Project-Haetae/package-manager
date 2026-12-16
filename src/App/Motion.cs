using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace HaetaePm.App
{
    /// <summary>
    /// Small, quick movements: things appear rather than pop. Off when Windows' "animation effects" are off
    /// (the person asked for less motion); HAETAE_MOTION=1 or 0 overrides that, for checking.
    /// </summary>
    static class Motion
    {
        public static bool On { get; } = Detect();

        static bool Detect()
        {
            var env = Environment.GetEnvironmentVariable("HAETAE_MOTION");
            if (env == "1") return true;
            if (env == "0") return false;
            try
            {
                bool on = true;
                // SPI_GETCLIENTAREAANIMATION: Settings > Accessibility > Visual effects > Animation effects
                if (OperatingSystem.IsWindows() && SystemParametersInfo(0x1042, 0, ref on, 0)) return on;
            }
            catch (Exception) { }
            return true;
        }

        [DllImport("user32.dll")]
        static extern bool SystemParametersInfo(uint action, uint param, ref bool value, uint winIni);

        static readonly Easing Ease = new CubicEaseOut();

        /// <summary>Fades the control in, rising (or dropping) by dy pixels.</summary>
        public static void In(Control c, double dy = 0, int ms = 160)
        {
            if (!On || c == null) return;
            c.Transitions = null;
            c.Opacity = 0;
            if (dy != 0) c.RenderTransform = TransformOperations.Parse("translateY(" + dy.ToString(System.Globalization.CultureInfo.InvariantCulture) + "px)");
            var t = new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(ms), Easing = Ease } };
            if (dy != 0) t.Add(new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(ms + 40), Easing = Ease });
            c.Transitions = t;
            // once it is on screen, so the change runs as a transition and not as a jump
            Dispatcher.UIThread.Post(() =>
            {
                c.Opacity = 1;
                if (dy != 0) c.RenderTransform = TransformOperations.Parse("translateY(0px)");
            }, DispatcherPriority.Loaded);
        }
    }
}
