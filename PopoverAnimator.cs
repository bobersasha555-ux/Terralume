using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace TerraLume
{
    // Плавная 60 FPS анимация появления и скрытия попапов верхней панели (fade + slide)
    // с сохранением правильного Z-порядка и возвратом фокуса главному окну.
    internal static class PopoverAnimator
    {
        private sealed class AnimState
        {
            public Timer Timer;
            public bool Opening;
            public int Tick;
            public int TotalTicks;
            public int TargetX;
            public int TargetY;
            public double StartOpacity;
            public int SlidePx;
            public Action AfterHide;
        }

        private static readonly ConditionalWeakTable<Form, AnimState> States = new ConditionalWeakTable<Form, AnimState>();

        private static AnimState GetState(Form f)
        {
            AnimState st;
            if (!States.TryGetValue(f, out st))
            {
                st = new AnimState();
                st.Timer = new Timer { Interval = 12 };
                st.Timer.Tick += delegate { OnTick(f, st); };
                States.Add(f, st);
            }
            return st;
        }

        public static void ShowSmooth(Form pop, int targetX, int targetY)
        {
            if (pop == null || pop.IsDisposed) return;
            AnimState st = GetState(pop);
            st.Timer.Stop();
            st.Opening = true;
            st.Tick = 0;
            st.TotalTicks = 12; // ~145 мс
            st.TargetX = targetX;
            st.TargetY = targetY;
            st.SlidePx = 10;
            st.StartOpacity = 0.08;
            st.AfterHide = null;

            pop.Opacity = st.StartOpacity;
            pop.Location = new Point(targetX, targetY - st.SlidePx);
            if (!pop.Visible) pop.Show();
            pop.Activate();
            st.Timer.Start();
        }

        public static void HideSmooth(Form pop, Action afterHide)
        {
            if (pop == null || pop.IsDisposed) return;
            if (!pop.Visible)
            {
                if (afterHide != null) afterHide();
                return;
            }
            AnimState st = GetState(pop);
            st.Timer.Stop();
            st.Opening = false;
            st.Tick = 0;
            st.TotalTicks = 8; // ~96 мс
            st.TargetX = pop.Location.X;
            st.TargetY = pop.Location.Y;
            st.SlidePx = 7;
            st.StartOpacity = Math.Max(0.2, pop.Opacity);
            st.AfterHide = afterHide;
            st.Timer.Start();
        }

        public static void HideSmooth(Form pop)
        {
            HideSmooth(pop, null);
        }

        public static void Cancel(Form pop)
        {
            if (pop == null) return;
            AnimState st;
            if (States.TryGetValue(pop, out st))
                st.Timer.Stop();
        }

        private static void OnTick(Form pop, AnimState st)
        {
            if (pop == null || pop.IsDisposed || !pop.IsHandleCreated)
            {
                st.Timer.Stop();
                return;
            }
            st.Tick++;
            double t = Math.Min(1.0, (double)st.Tick / st.TotalTicks);
            double ease = 1.0 - Math.Pow(1.0 - t, 3.0);

            if (st.Opening)
            {
                pop.Opacity = st.StartOpacity + (1.0 - st.StartOpacity) * ease;
                int y = st.TargetY - (int)Math.Round((1.0 - ease) * st.SlidePx);
                pop.Location = new Point(st.TargetX, y);
                if (t >= 1.0)
                {
                    st.Timer.Stop();
                    pop.Opacity = 1.0;
                    pop.Location = new Point(st.TargetX, st.TargetY);
                }
            }
            else
            {
                pop.Opacity = Math.Max(0.0, st.StartOpacity * (1.0 - ease));
                int y = st.TargetY - (int)Math.Round(ease * st.SlidePx);
                pop.Location = new Point(st.TargetX, y);
                if (t >= 1.0)
                {
                    st.Timer.Stop();
                    bool hadFocus = (pop.ContainsFocus || Form.ActiveForm == pop);
                    if (hadFocus && pop.Owner != null && !pop.Owner.IsDisposed && pop.Owner.Visible)
                    {
                        try { pop.Owner.Activate(); } catch { }
                    }
                    pop.Hide();
                    pop.Opacity = 1.0;
                    pop.Location = new Point(st.TargetX, st.TargetY);
                    Action cb = st.AfterHide;
                    st.AfterHide = null;
                    if (cb != null) { try { cb(); } catch { } }
                }
            }
        }
    }
}
