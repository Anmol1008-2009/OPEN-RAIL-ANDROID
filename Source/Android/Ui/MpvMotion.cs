#nullable enable

using System;
using Android.Animation;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Views.Animations;
using Color = Android.Graphics.Color;

namespace Orts.Android.Ui;

/// <summary>
/// Centralized animation & spring physics engine matching Riteshp2001/mpvRx/ui/theme/Motion.kt
/// and Theme.kt (exact CubicBezier(0.16, 1, 0.3, 1), damped harmonic springs, press feedback,
/// dialog enter, slide/fade controls, icon hand-offs, and Telegram-style feathered radial theme reveal).
/// </summary>
public static class MpvMotion
{
    public static readonly ITimeInterpolator EnterEasing = new PathInterpolator(0.16f, 1f, 0.3f, 1f);
    public static readonly ITimeInterpolator FastOutSlowIn = new FastOutSlowInInterpolatorCompat();

    private sealed class FastOutSlowInInterpolatorCompat : Java.Lang.Object, ITimeInterpolator
    {
        private readonly PathInterpolator _inner = new(0.4f, 0f, 0.2f, 1f);
        public float GetInterpolation(float input) => _inner.GetInterpolation(input);
    }

    public static bool ShouldReduceMotion()
    {
        if (MpvThemeEngine.ReduceMotion) return true;
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
                return !ValueAnimator.AreAnimatorsEnabled();
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Evaluates a damped harmonic oscillator spring matching Jetpack Compose's spring(dampingRatio, stiffness).
    /// </summary>
    public sealed class SpringInterpolator : Java.Lang.Object, ITimeInterpolator
    {
        private readonly float _zeta;
        private readonly float _omega;
        private readonly float _durationSec;

        public SpringInterpolator(float dampingRatio, float stiffness, float durationSec = 0.55f)
        {
            _zeta = Math.Clamp(dampingRatio, 0.3f, 1.5f);
            _omega = (float)Math.Sqrt(Math.Max(1f, stiffness));
            _durationSec = Math.Max(0.15f, durationSec);
        }

        public float GetInterpolation(float input)
        {
            if (input <= 0f) return 0f;
            if (input >= 1f) return 1f;
            float t = input * _durationSec;
            if (_zeta < 1f)
            {
                float wd = _omega * (float)Math.Sqrt(1f - _zeta * _zeta);
                float env = (float)Math.Exp(-_zeta * _omega * t);
                float val = 1f - env * ((float)Math.Cos(wd * t) + (_zeta * _omega / wd) * (float)Math.Sin(wd * t));
                return val;
            }
            if (Math.Abs(_zeta - 1f) < 0.001f)
            {
                float env = (float)Math.Exp(-_omega * t);
                return 1f - env * (1f + _omega * t);
            }
            float s = (float)Math.Sqrt(_zeta * _zeta - 1f);
            float r1 = -_omega * (_zeta - s);
            float r2 = -_omega * (_zeta + s);
            float c2 = r1 / (r1 - r2);
            float c1 = 1f - c2;
            return 1f - (c1 * (float)Math.Exp(r1 * t) + c2 * (float)Math.Exp(r2 * t));
        }
    }

    // Exact mpvRx AppMotion.Spatial presets
    public static SpringInterpolator ExpressiveDefault() => new(0.80f, 380f, 0.52f);
    public static SpringInterpolator ExpressiveFast() => new(0.60f, 800f, 0.42f);
    public static SpringInterpolator ExpressiveSlow() => new(0.80f, 200f, 0.72f);
    public static SpringInterpolator StandardDefault() => new(0.90f, 700f, 0.36f);
    public static SpringInterpolator ReleaseNoBounce() => new(1.00f, 700f, 0.30f);

    /// <summary>
    /// Attaches mpvRx's exact appPressFeedback (90ms press to pressedScale, no-bounce 700f spring release).
    /// Only drawing scales — hit bounds stay stationary. Preserves existing Click/Touch handlers!
    /// </summary>
    public static void AttachPressFeedback(View view, float pressedScale = 0.96f, bool haptics = false)
    {
        view.Touch += (s, e) =>
        {
            // In .NET for Android, TouchEventArgs.Handled defaults to true — explicitly release it
            // so Click, LongClick, RippleDrawable, and any additional Touch listeners continue to fire.
            e.Handled = false;
            if (s is not View v || !v.Enabled) return;
            var action = e.Event?.ActionMasked;
            if (action == MotionEventActions.Down || action == MotionEventActions.PointerDown)
            {
                if (haptics)
                {
                    try { v.PerformHapticFeedback(FeedbackConstants.KeyboardTap); } catch { }
                }
                if (!ShouldReduceMotion())
                {
                    v.Animate()?.Cancel();
                    v.Animate()?
                        .ScaleX(pressedScale)
                        .ScaleY(pressedScale)
                        .SetDuration(90)
                        .SetInterpolator(EnterEasing)
                        .Start();
                }
            }
            else if (action == MotionEventActions.Up || action == MotionEventActions.PointerUp || action == MotionEventActions.Cancel)
            {
                if (!ShouldReduceMotion())
                {
                    v.Animate()?.Cancel();
                    v.Animate()?
                        .ScaleX(1f)
                        .ScaleY(1f)
                        .SetDuration(300)
                        .SetInterpolator(ReleaseNoBounce())
                        .Start();
                }
                else
                {
                    v.ScaleX = 1f;
                    v.ScaleY = 1f;
                }
            }
        };
    }

    public static void AnimatePressDown(View v, float pressedScale = 0.95f)
    {
        if (ShouldReduceMotion()) return;
        v.Animate()?.Cancel();
        v.Animate()?.ScaleX(pressedScale).ScaleY(pressedScale).SetDuration(90).SetInterpolator(EnterEasing).Start();
    }

    public static void AnimatePressRelease(View v)
    {
        if (ShouldReduceMotion())
        {
            v.ScaleX = 1f;
            v.ScaleY = 1f;
            return;
        }
        v.Animate()?.Cancel();
        v.Animate()?.ScaleX(1f).ScaleY(1f).SetDuration(300).SetInterpolator(ReleaseNoBounce()).Start();
    }

    /// <summary>
    /// Exact mpvRx appDialogEnter: alpha 0->1 + scale 0.94->1.0 over 220ms EnterEasing.
    /// </summary>
    public static void AnimateDialogEnter(View v)
    {
        if (ShouldReduceMotion())
        {
            v.Alpha = 1f;
            v.ScaleX = 1f;
            v.ScaleY = 1f;
            return;
        }
        v.Alpha = 0f;
        v.ScaleX = 0.94f;
        v.ScaleY = 0.94f;
        v.Animate()?
            .Alpha(1f)
            .ScaleX(1f)
            .ScaleY(1f)
            .SetDuration(220)
            .SetInterpolator(EnterEasing)
            .Start();
    }

    public static void AnimateSheetEnter(View sheet, View? scrim = null)
    {
        if (ShouldReduceMotion())
        {
            sheet.Alpha = 1f;
            sheet.TranslationY = 0f;
            if (scrim != null) scrim.Alpha = 1f;
            return;
        }
        if (scrim != null)
        {
            scrim.Alpha = 0f;
            scrim.Animate()?.Alpha(1f).SetDuration(200).SetInterpolator(EnterEasing).Start();
        }
        sheet.Alpha = 0.2f;
        sheet.TranslationY = MpvThemeEngine.Dp(sheet.Context!, 44);
        sheet.Animate()?
            .Alpha(1f)
            .TranslationY(0f)
            .SetDuration(380)
            .SetInterpolator(ExpressiveDefault())
            .Start();
    }

    public static void AnimateSheetExit(View sheet, View? scrim, Action onDone)
    {
        if (ShouldReduceMotion())
        {
            onDone();
            return;
        }
        scrim?.Animate()?.Alpha(0f).SetDuration(180).Start();
        sheet.Animate()?
            .Alpha(0f)
            .TranslationY(MpvThemeEngine.Dp(sheet.Context!, 36))
            .SetDuration(200)
            .SetInterpolator(FastOutSlowIn)
            .WithEndAction(new Java.Lang.Runnable(onDone))
            .Start();
    }

    public static void AnimateVisibility(View v, bool visible, float offsetDpY = 12f, float offsetDpX = 0f, int durationMs = 240)
    {
        v.Animate()?.Cancel();
        if (ShouldReduceMotion())
        {
            v.Alpha = visible ? 1f : 0f;
            v.TranslationY = 0f;
            v.TranslationX = 0f;
            v.ScaleX = 1f;
            v.ScaleY = 1f;
            v.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;
            return;
        }
        var ctx = v.Context;
        float dy = ctx != null ? MpvThemeEngine.DpF(ctx, offsetDpY) : 0f;
        float dx = ctx != null ? MpvThemeEngine.DpF(ctx, offsetDpX) : 0f;

        if (visible)
        {
            if (v.Visibility != ViewStates.Visible)
            {
                v.Alpha = 0f;
                v.TranslationY = dy;
                v.TranslationX = dx;
                v.ScaleX = 0.96f;
                v.ScaleY = 0.96f;
                v.Visibility = ViewStates.Visible;
            }
            v.Animate()?
                .Alpha(1f)
                .TranslationY(0f)
                .TranslationX(0f)
                .ScaleX(1f)
                .ScaleY(1f)
                .SetDuration(durationMs)
                .SetInterpolator(ExpressiveDefault())
                .Start();
        }
        else
        {
            if (v.Visibility != ViewStates.Visible) return;
            v.Animate()?
                .Alpha(0f)
                .TranslationY(dy * 0.7f)
                .TranslationX(dx * 0.7f)
                .ScaleX(0.95f)
                .ScaleY(0.95f)
                .SetDuration(170)
                .SetInterpolator(FastOutSlowIn)
                .WithEndAction(new Java.Lang.Runnable(() =>
                {
                    v.Visibility = ViewStates.Gone;
                    v.TranslationY = 0f;
                    v.TranslationX = 0f;
                    v.ScaleX = 1f;
                    v.ScaleY = 1f;
                }))
                .Start();
        }
    }

    public static void AnimateTabSwap(View incoming, bool slideRight = true)
    {
        if (ShouldReduceMotion())
        {
            incoming.Alpha = 1f;
            incoming.TranslationX = 0f;
            incoming.ScaleX = 1f;
            incoming.ScaleY = 1f;
            return;
        }
        float shift = MpvThemeEngine.DpF(incoming.Context!, slideRight ? 18f : -18f);
        incoming.Alpha = 0f;
        incoming.TranslationX = shift;
        incoming.ScaleX = 0.985f;
        incoming.ScaleY = 0.985f;
        incoming.Animate()?
            .Alpha(1f)
            .TranslationX(0f)
            .ScaleX(1f)
            .ScaleY(1f)
            .SetDuration(340)
            .SetInterpolator(ExpressiveDefault())
            .Start();
    }

    public static void AnimateIconPop(View iconView, bool active)
    {
        float target = active ? 1.09f : 1f;
        if (ShouldReduceMotion())
        {
            iconView.ScaleX = target;
            iconView.ScaleY = target;
            return;
        }
        iconView.Animate()?.Cancel();
        iconView.Animate()?
            .ScaleX(target)
            .ScaleY(target)
            .SetDuration(320)
            .SetInterpolator(ExpressiveFast())
            .Start();
    }

    public static void AnimateFloat(float from, float to, int durationMs, ITimeInterpolator interpolator, Action<float> onUpdate, Action? onEnd = null)
    {
        if (ShouldReduceMotion())
        {
            onUpdate(to);
            onEnd?.Invoke();
            return;
        }
        var anim = ValueAnimator.OfFloat(from, to);
        if (anim == null)
        {
            onUpdate(to);
            onEnd?.Invoke();
            return;
        }
        anim.SetDuration(durationMs);
        anim.SetInterpolator(interpolator);
        anim.Update += (_, e) =>
        {
            if (e.Animation?.AnimatedValue is Java.Lang.Float f)
                onUpdate(f.FloatValue());
        };
        if (onEnd != null)
            anim.AddListener(new EndListener(onEnd));
        anim.Start();
    }

    private sealed class EndListener : AnimatorListenerAdapter
    {
        private readonly Action _onEnd;
        public EndListener(Action onEnd) => _onEnd = onEnd;
        public override void OnAnimationEnd(Animator animation) => _onEnd();
    }

    /// <summary>
    /// Exact mpvRx Telegram-style feathered radial theme transition (650ms, 30dp soft feather).
    /// Captures the current screen, invokes applyTheme(), and masks away the old frame radially
    /// from the user's tap point so the new palette unfolds smoothly without blurring text.
    /// </summary>
    public static void RunThemeReveal(Activity activity, ViewGroup decorHost, float centerX, float centerY, Action applyTheme)
    {
        if (ShouldReduceMotion() || decorHost.Width <= 0 || decorHost.Height <= 0)
        {
            applyTheme();
            return;
        }

        Bitmap? snapshot = null;
        try
        {
            snapshot = Bitmap.CreateBitmap(decorHost.Width, decorHost.Height, Bitmap.Config.Argb8888!);
            var canvas = new Canvas(snapshot);
            decorHost.Draw(canvas);
        }
        catch
        {
            snapshot?.Recycle();
            applyTheme();
            return;
        }

        var overlay = new RadialRevealOverlay(activity, snapshot, centerX, centerY);
        overlay.LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        decorHost.AddView(overlay);

        applyTheme();

        overlay.PostDelayed(() =>
        {
            var anim = ValueAnimator.OfFloat(0f, 1f);
            if (anim == null)
            {
                FinishOverlay(decorHost, overlay, snapshot);
                return;
            }
            anim.SetDuration(650);
            anim.SetInterpolator(FastOutSlowIn);
            anim.Update += (_, e) =>
            {
                if (e.Animation?.AnimatedValue is Java.Lang.Float f)
                    overlay.SetProgress(f.FloatValue());
            };
            anim.AddListener(new EndListener(() => FinishOverlay(decorHost, overlay, snapshot)));
            anim.Start();
        }, 70);
    }

    private static void FinishOverlay(ViewGroup host, View overlay, Bitmap snapshot)
    {
        try { host.RemoveView(overlay); } catch { }
        host.PostDelayed(() =>
        {
            try { if (!snapshot.IsRecycled) snapshot.Recycle(); } catch { }
        }, 96);
    }

    private sealed class RadialRevealOverlay : View
    {
        private readonly Bitmap _snapshot;
        private readonly float _cx;
        private readonly float _cy;
        private readonly float _featherPx;
        private float _progress;
        private readonly Paint _bitmapPaint = new(PaintFlags.FilterBitmap);
        private readonly Paint _maskPaint = new(PaintFlags.AntiAlias);

        public RadialRevealOverlay(Context ctx, Bitmap snapshot, float cx, float cy) : base(ctx)
        {
            _snapshot = snapshot;
            _cx = cx > 0 ? cx : 0f;
            _cy = cy > 0 ? cy : 0f;
            _featherPx = MpvThemeEngine.DpF(ctx, 30f);
            _maskPaint.SetXfermode(new PorterDuffXfermode(PorterDuff.Mode.DstIn));
            Clickable = true;
            Focusable = true;
        }

        public void SetProgress(float p)
        {
            _progress = Math.Clamp(p, 0f, 1f);
            Invalidate();
        }

        protected override void OnDraw(Canvas canvas)
        {
            if (_snapshot.IsRecycled) return;
            int w = Width;
            int h = Height;
            float cx = _cx > 0 ? _cx : w * 0.5f;
            float cy = _cy > 0 ? _cy : h * 0.5f;

            int saved = canvas.SaveLayer(0, 0, w, h, null);
            canvas.DrawBitmap(_snapshot, 0, 0, _bitmapPaint);

            if (_progress > 0f)
            {
                float maxRadius = Math.Max(
                    Math.Max(Hypot(cx, cy), Hypot(w - cx, cy)),
                    Math.Max(Hypot(cx, h - cy), Hypot(w - cx, h - cy)));
                float revealRadius = (maxRadius + _featherPx) * _progress;
                float maskRadius = Math.Max(1f, revealRadius + _featherPx);
                float clearStop = Math.Clamp((revealRadius - _featherPx) / maskRadius, 0f, 1f);
                float softStop = Math.Clamp(revealRadius / maskRadius, clearStop, 1f);

                var shader = new RadialGradient(
                    cx, cy, maskRadius,
                    new[] { Color.Transparent.ToArgb(), Color.Transparent.ToArgb(), Color.Argb(72, 0, 0, 0), Color.Black.ToArgb() },
                    new[] { 0f, clearStop, softStop, 1f },
                    Shader.TileMode.Clamp!);
                _maskPaint.SetShader(shader);
                canvas.DrawRect(0, 0, w, h, _maskPaint);
            }
            canvas.RestoreToCount(saved);
        }

        private static float Hypot(float dx, float dy) => (float)Math.Sqrt(dx * dx + dy * dy);
    }
}
