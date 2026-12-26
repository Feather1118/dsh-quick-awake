using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Diagnostics;
using Timer = System.Windows.Forms.Timer;

namespace QuickAwakeHelper
{
    // A separate non-activating tab leaves no invisible input window on a neighbouring monitor.
    internal sealed class EdgeTab : Form
    {
        public int Side;
        public bool Hot;
        public string Signal = "";
        public double Phase;
        protected override bool ShowWithoutActivation { get { return true; } }

        public EdgeTab()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            Text = "Quick Awake";
            AccessibleName = "展开快捷唤醒";
            MouseEnter += delegate { Hot = true; Invalidate(); };
            MouseLeave += delegate { Hot = false; Invalidate(); };
        }

        public void PositionAt(Rectangle bounds, int side)
        {
            Side = side;
            Bounds = bounds;
            using (GraphicsPath path = Outline())
            {
                Region previous = Region;
                Region = new Region(path);
                if (previous != null) previous.Dispose();
            }
            Invalidate();
        }

        private GraphicsPath Outline()
        {
            int w = Width, h = Height, d = Math.Min(w, h / 2);
            var path = new GraphicsPath();
            path.AddLine(0, 0, w - d / 2, 0);
            path.AddArc(w - d, 0, d, d, 270, 90);
            path.AddArc(w - d, h - d, d, d, 0, 90);
            path.AddLine(w - d / 2, h, 0, h);
            path.CloseFigure();
            if (Side > 0)
                using (var mirror = new Matrix(-1, 0, 0, 1, w, 0)) path.Transform(mirror);
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var bg = new LinearGradientBrush(ClientRectangle,
                Hot ? Color.FromArgb(54, 99, 185) : Color.FromArgb(40, 55, 85),
                Color.FromArgb(21, 26, 41), 90f)) g.FillRectangle(bg, ClientRectangle);
            using (var path = Outline())
            using (var border = new Pen(Color.FromArgb(115, 165, 240), 2)) g.DrawPath(border, path);
            // The arrow and blue dot echo the plugin's launcher icon.
            g.ScaleTransform(Width / 34f, Height / 64f);
            using (var pen = new Pen(Color.White, 2.4f))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLine(pen, 14, 38, 14, 23);
                g.DrawLines(pen, new PointF[] { new PointF(9, 28), new PointF(14, 23), new PointF(19, 28) });
            }
            Color signal = Signal == "busy" ? Color.FromArgb(170 + (int)(80 * Math.Sin(Phase)), 192, 140, 255) :
                Signal == "notice" ? Color.Orange : Signal == "error" ? Color.Salmon :
                Signal == "done" ? Color.FromArgb(94, 234, 197) : Color.FromArgb(112, 177, 255);
            using (var accent = new SolidBrush(signal))
                g.FillEllipse(accent, 20, 33, 6, 6);
            using (var grip = new Pen(Color.FromArgb(135, Color.White), 1.4f))
            {
                int x = Side < 0 ? 3 : 31;
                g.DrawLine(grip, x, 24, x, 40);
            }
        }
    }

    internal sealed partial class QuickForm
    {
        private readonly EdgeTab tab = new EdgeTab();
        private readonly Timer edgeTimer = new Timer();
        private readonly Stopwatch edgeClock = Stopwatch.StartNew();
        private int dockSide, candidateSide;
        private bool dockEnabled = true, previewOnly, waitForExit, showingQuietly;
        private long hoverSince, awaySince, transitionStart;
        private int transition; // -1 folding, +1 revealing, 0 settled
        private double openFraction = 1;
        protected override bool ShowWithoutActivation { get { return showingQuietly; } }

        private int NearestEdge(Rectangle rect, Rectangle area)
        {
            if (!dockEnabled || area.Width <= rect.Width) return 0;
            int left = Math.Abs(rect.Left - area.Left), right = Math.Abs(area.Right - rect.Right);
            if (Math.Min(left, right) > Px(28f)) return 0;
            return left < right ? -1 : 1;
        }

        private void SetupDock(ContextMenuStrip menu)
        {
            var toggle = new ToolStripMenuItem("左右贴边自动收起");
            toggle.Checked = dockEnabled;
            toggle.Click += delegate {
                toggle.Checked = dockEnabled = !dockEnabled;
                if (!dockEnabled) Undock();
                SaveWindow();
            };
            menu.Items.Insert(0, toggle);
            tab.MouseEnter += delegate {
                if (!tab.Visible || waitForExit || transition != 0) return;
                hoverSince = edgeClock.ElapsedMilliseconds;
                edgeTimer.Interval = 45;
                edgeTimer.Start();
            };
            tab.MouseLeave += delegate {
                waitForExit = false;
                hoverSince = 0;
                if (tab.Visible && transition == 0) edgeTimer.Stop();
            };
            tab.MouseDown += delegate(object sender, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left) Reveal(true);
            };
            edgeTimer.Tick += delegate { TickDock(); };
            Activated += delegate { previewOnly = false; };
            Disposed += delegate { edgeTimer.Dispose(); tab.Dispose(); };
        }

        private void Undock()
        {
            dockSide = candidateSide = 0;
            StopDockMotion();
        }

        private void StopDockMotion()
        {
            edgeTimer.Stop();
            transition = 0;
            previewOnly = false;
            openFraction = 1;
            hoverSince = awaySince = 0;
            tab.Hide();
            pulse.Stop();
            ApplyRegion();
        }

        private void AlignDock(Rectangle area)
        {
            if (dockSide == 0) return;
            int x = dockSide < 0 ? area.Left : area.Right - Width;
            int y = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
            Location = new Point(x, y);
        }

        private void SetTabBounds()
        {
            Rectangle area = Screen.FromControl(this).WorkingArea;
            int w = Px(34f), h = Px(64f);
            int y = Math.Max(area.Top, Math.Min(Top + Px(20f), area.Bottom - h));
            tab.PositionAt(new Rectangle(dockSide < 0 ? area.Left : area.Right - w, y, w, h), dockSide);
        }

        private void Fold()
        {
            if (dockSide == 0 || dragging || !Visible || transition < 0 || ContextMenuStrip.Visible) return;
            if (transition > 0) transitionStart = edgeClock.ElapsedMilliseconds - (long)((1 - openFraction) * 180);
            else transitionStart = edgeClock.ElapsedMilliseconds;
            transition = -1;
            edgeTimer.Interval = 15;
            edgeTimer.Start();
        }

        private void FinishFold()
        {
            transition = 0;
            SetTabBounds();
            RefreshSignal();
            waitForExit = tab.Bounds.Contains(Cursor.Position);
            hoverSince = awaySince = 0;
            edgeTimer.Stop();
            tab.Show();
            RefreshSignal();
            Hide();
        }

        private void Reveal(bool focus)
        {
            if (dockSide == 0 || !tab.Visible) return;
            transition = 1;
            openFraction = 0;
            previewOnly = !focus;
            awaySince = 0;
            AlignDock(Screen.FromControl(tab).WorkingArea);
            ApplyRegion();
            showingQuietly = !focus;
            try { Show(); } finally { showingQuietly = false; }
            tab.Hide();
            pulse.Stop();
            if (focus) { Activate(); BringToFront(); if (pickerOpen) search.Focus(); else input.Focus(); }
            transitionStart = edgeClock.ElapsedMilliseconds;
            edgeTimer.Interval = 15;
            edgeTimer.Start();
            if (available) RequestRefreshSessions();
        }

        private Rectangle DockClip()
        {
            int width = Math.Max(Px(34f), (int)Math.Round(Px(34f) + (Width - Px(34f)) * openFraction));
            int height = Math.Min(Height, (int)Math.Round(Px(64f) + (Height - Px(64f)) * openFraction));
            return new Rectangle(dockSide > 0 ? Width - width : 0,
                (int)Math.Round(Px(20f) * (1 - openFraction)), width, height);
        }

        private void TickDock()
        {
            long now = edgeClock.ElapsedMilliseconds;
            if (transition != 0)
            {
                double t = Math.Min(1, (now - transitionStart) / 180.0);
                double eased = t * t * (3 - 2 * t);
                openFraction = transition < 0 ? 1 - eased : eased;
                ApplyRegion();
                if (t >= 1)
                {
                    if (transition < 0) FinishFold();
                    else { transition = 0; edgeTimer.Interval = 60; if (!previewOnly) edgeTimer.Stop(); }
                }
                return;
            }
            if (tab.Visible)
            {
                if (!tab.Bounds.Contains(Cursor.Position)) { waitForExit = false; hoverSince = 0; edgeTimer.Stop(); }
                else if (!waitForExit && Control.MouseButtons == MouseButtons.None)
                {
                    if (hoverSince == 0) hoverSince = now;
                    else if (now - hoverSince >= 180) Reveal(false);
                }
                return;
            }
            if (!previewOnly || !Visible) { edgeTimer.Stop(); return; }
            if (ContainsFocus) { previewOnly = false; edgeTimer.Stop(); return; }
            if (Bounds.Contains(Cursor.Position) || ContextMenuStrip.Visible) awaySince = 0;
            else if (awaySince == 0) awaySince = now;
            else if (now - awaySince >= 500) Fold();
        }
    }
}
