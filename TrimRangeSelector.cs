using System;
using System.Drawing;
using System.Windows.Forms;

namespace AudioCompressor
{
    public sealed class TrimRangeSelector : Control
    {
        private const double MinimumGapSeconds = 0.1d;
        private const int HorizontalPadding = 14;
        private const int TopPadding = 14;
        private const int BottomPadding = 26;
        private const int HandleWidth = 12;
        private const int HandleHeight = 20;
        private const int PlayheadHitPadding = 8;

        private DragTarget _dragTarget;
        private double _maximumSeconds = 1;
        private double _selectionStartSeconds;
        private double _selectionEndSeconds = 1;
        private double _playheadSeconds = -1;
        private float[] _waveformPeaks = new float[0];

        private enum DragTarget
        {
            None,
            StartHandle,
            EndHandle,
            Playhead
        }

        public TrimRangeSelector()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Color.White;
            Height = 132;
            MinimumSize = new Size(320, 132);
            Cursor = Cursors.Hand;
        }

        public event EventHandler SelectionChanged;
        public event EventHandler PlayheadChanged;

        public double MaximumSeconds
        {
            get { return _maximumSeconds; }
            set
            {
                var nextValue = value <= MinimumGapSeconds ? 1 : value;
                if (Math.Abs(_maximumSeconds - nextValue) < 0.001d)
                {
                    return;
                }

                _maximumSeconds = nextValue;
                SetSelectionInternal(_selectionStartSeconds, _selectionEndSeconds, false);
                Invalidate();
            }
        }

        public double SelectionStartSeconds
        {
            get { return _selectionStartSeconds; }
            set { SetSelection(value, _selectionEndSeconds); }
        }

        public double SelectionEndSeconds
        {
            get { return _selectionEndSeconds; }
            set { SetSelection(_selectionStartSeconds, value); }
        }

        public double PlayheadSeconds
        {
            get { return _playheadSeconds; }
            set
            {
                var nextValue = value;
                if (nextValue < 0)
                {
                    nextValue = -1;
                }
                else
                {
                    nextValue = ClampPlayheadSeconds(nextValue);
                }

                if (Math.Abs(_playheadSeconds - nextValue) < 0.001d)
                {
                    return;
                }

                _playheadSeconds = nextValue;
                Invalidate();
            }
        }

        public float[] WaveformPeaks
        {
            get { return _waveformPeaks; }
            set
            {
                _waveformPeaks = value ?? new float[0];
                Invalidate();
            }
        }

        public void SetSelection(double startSeconds, double endSeconds)
        {
            SetSelectionInternal(startSeconds, endSeconds, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.Clear(BackColor);

            var waveformRectangle = GetWaveformRectangle();
            var selectionRectangle = GetSelectionRectangle(waveformRectangle);

            using (var waveformBackgroundBrush = new SolidBrush(Color.FromArgb(241, 244, 239)))
            using (var selectedBackgroundBrush = new SolidBrush(Color.FromArgb(214, 232, 207)))
            using (var outOfSelectionBrush = new SolidBrush(Color.FromArgb(186, 196, 181)))
            using (var selectedWaveBrush = new SolidBrush(Color.FromArgb(92, 111, 86)))
            using (var borderPen = new Pen(Color.FromArgb(203, 210, 202)))
            using (var playheadPen = new Pen(Color.FromArgb(17, 21, 23), 2F))
            using (var handleBrush = new SolidBrush(Color.FromArgb(74, 154, 67)))
            using (var labelBrush = new SolidBrush(Color.FromArgb(86, 98, 112)))
            using (var activeTimeBackgroundBrush = new SolidBrush(Color.FromArgb(17, 21, 23)))
            using (var activeTimeTextBrush = new SolidBrush(Color.White))
            {
                e.Graphics.FillRectangle(waveformBackgroundBrush, waveformRectangle);
                e.Graphics.FillRectangle(selectedBackgroundBrush, selectionRectangle);
                e.Graphics.DrawRectangle(borderPen, waveformRectangle);

                DrawWaveform(e.Graphics, waveformRectangle, selectionRectangle, outOfSelectionBrush, selectedWaveBrush);
                DrawHandles(e.Graphics, waveformRectangle, handleBrush);
                DrawTimeLabels(e.Graphics, waveformRectangle, labelBrush);
                DrawPlayhead(e.Graphics, waveformRectangle, playheadPen, activeTimeBackgroundBrush, activeTimeTextBrush);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            Focus();
            var waveformRectangle = GetWaveformRectangle();
            var startHandle = GetHandleRectangle(true, waveformRectangle);
            var endHandle = GetHandleRectangle(false, waveformRectangle);
            if (startHandle.Contains(e.Location))
            {
                _dragTarget = DragTarget.StartHandle;
            }
            else if (endHandle.Contains(e.Location))
            {
                _dragTarget = DragTarget.EndHandle;
            }
            else if (IsPlayheadHit(e.Location, waveformRectangle))
            {
                _dragTarget = DragTarget.Playhead;
            }
            else if (waveformRectangle.Contains(e.Location))
            {
                _dragTarget = DragTarget.Playhead;
                SetPlayheadInternal(PositionToSeconds(e.X, waveformRectangle), true);
            }
            else
            {
                _dragTarget = DragTarget.None;
                return;
            }

        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_dragTarget == DragTarget.None)
            {
                UpdateCursor(e.Location);
                return;
            }

            var waveformRectangle = GetWaveformRectangle();
            if (_dragTarget == DragTarget.StartHandle)
            {
                SetSelection(PositionToSeconds(e.X, waveformRectangle), _selectionEndSeconds);
            }
            else if (_dragTarget == DragTarget.EndHandle)
            {
                SetSelection(_selectionStartSeconds, PositionToSeconds(e.X, waveformRectangle));
            }
            else if (_dragTarget == DragTarget.Playhead)
            {
                SetPlayheadInternal(PositionToSeconds(e.X, waveformRectangle), true);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragTarget = DragTarget.None;
            UpdateCursor(e.Location);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_dragTarget == DragTarget.None)
            {
                Cursor = Cursors.Hand;
            }
        }

        private void SetSelectionInternal(double startSeconds, double endSeconds, bool raiseEvent)
        {
            if (_maximumSeconds <= MinimumGapSeconds)
            {
                _maximumSeconds = 1;
            }

            if (startSeconds < 0)
            {
                startSeconds = 0;
            }

            if (endSeconds > _maximumSeconds)
            {
                endSeconds = _maximumSeconds;
            }

            if (endSeconds - startSeconds < MinimumGapSeconds)
            {
                if (endSeconds >= _selectionEndSeconds)
                {
                    endSeconds = Math.Min(_maximumSeconds, startSeconds + MinimumGapSeconds);
                }
                else
                {
                    startSeconds = Math.Max(0, endSeconds - MinimumGapSeconds);
                }
            }

            if (endSeconds <= startSeconds)
            {
                endSeconds = Math.Min(_maximumSeconds, startSeconds + MinimumGapSeconds);
                startSeconds = Math.Max(0, endSeconds - MinimumGapSeconds);
            }

            if (Math.Abs(_selectionStartSeconds - startSeconds) < 0.001d &&
                Math.Abs(_selectionEndSeconds - endSeconds) < 0.001d)
            {
                return;
            }

            _selectionStartSeconds = startSeconds;
            _selectionEndSeconds = endSeconds;
            if (_playheadSeconds >= 0)
            {
                _playheadSeconds = ClampPlayheadSeconds(_playheadSeconds);
            }

            Invalidate();

            if (raiseEvent && SelectionChanged != null)
            {
                SelectionChanged(this, EventArgs.Empty);
            }
        }

        private Rectangle GetWaveformRectangle()
        {
            var width = Math.Max(80, Width - (HorizontalPadding * 2));
            var height = Math.Max(50, Height - TopPadding - BottomPadding);
            return new Rectangle(HorizontalPadding, TopPadding, width, height);
        }

        private Rectangle GetSelectionRectangle(Rectangle waveformRectangle)
        {
            var startX = SecondsToPosition(_selectionStartSeconds, waveformRectangle);
            var endX = SecondsToPosition(_selectionEndSeconds, waveformRectangle);
            return new Rectangle(startX, waveformRectangle.Top, Math.Max(2, endX - startX), waveformRectangle.Height);
        }

        private Rectangle GetHandleRectangle(bool isStartHandle, Rectangle waveformRectangle)
        {
            var seconds = isStartHandle ? _selectionStartSeconds : _selectionEndSeconds;
            var x = SecondsToPosition(seconds, waveformRectangle) - (HandleWidth / 2);
            return new Rectangle(x, waveformRectangle.Top - 2, HandleWidth, waveformRectangle.Height + 4);
        }

        private void DrawWaveform(Graphics graphics, Rectangle waveformRectangle, Rectangle selectionRectangle, Brush outsideSelectionBrush, Brush selectedWaveBrush)
        {
            if (_waveformPeaks == null || _waveformPeaks.Length == 0)
            {
                return;
            }

            var barWidth = Math.Max(1, waveformRectangle.Width / Math.Max(1, _waveformPeaks.Length));
            var centerY = waveformRectangle.Top + (waveformRectangle.Height / 2);

            for (var i = 0; i < _waveformPeaks.Length; i++)
            {
                var peak = Math.Max(0.04f, Math.Min(1f, _waveformPeaks[i]));
                var height = Math.Max(2, (int)Math.Round((waveformRectangle.Height * 0.92f) * peak, MidpointRounding.AwayFromZero));
                var x = waveformRectangle.Left + (i * waveformRectangle.Width / Math.Max(1, _waveformPeaks.Length));
                var y = centerY - (height / 2);
                var rectangle = new Rectangle(x, y, Math.Max(1, barWidth), height);
                var isInsideSelection = rectangle.Right >= selectionRectangle.Left && rectangle.Left <= selectionRectangle.Right;
                graphics.FillRectangle(isInsideSelection ? selectedWaveBrush : outsideSelectionBrush, rectangle);
            }
        }

        private void DrawHandles(Graphics graphics, Rectangle waveformRectangle, Brush handleBrush)
        {
            DrawHandle(graphics, waveformRectangle, true, handleBrush);
            DrawHandle(graphics, waveformRectangle, false, handleBrush);
        }

        private void DrawHandle(Graphics graphics, Rectangle waveformRectangle, bool isStartHandle, Brush handleBrush)
        {
            var seconds = isStartHandle ? _selectionStartSeconds : _selectionEndSeconds;
            var centerX = SecondsToPosition(seconds, waveformRectangle);
            var points = new[]
            {
                new Point(centerX - 10, waveformRectangle.Top - 1),
                new Point(centerX + 10, waveformRectangle.Top - 1),
                new Point(centerX, waveformRectangle.Top + HandleHeight),
            };
            graphics.FillPolygon(handleBrush, points);
        }

        private void DrawTimeLabels(Graphics graphics, Rectangle waveformRectangle, Brush labelBrush)
        {
            using (var font = new Font("Segoe UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point))
            {
                graphics.DrawString("0:00", font, labelBrush, new PointF(waveformRectangle.Left, waveformRectangle.Bottom + 6));

                var endText = AudioCompressor.Models.AudioFileInfo.FormatTimecode(_maximumSeconds);
                var endSize = graphics.MeasureString(endText, font);
                graphics.DrawString(endText, font, labelBrush, new PointF(waveformRectangle.Right - endSize.Width, waveformRectangle.Bottom + 6));
            }
        }

        private void DrawPlayhead(Graphics graphics, Rectangle waveformRectangle, Pen playheadPen, Brush backgroundBrush, Brush textBrush)
        {
            if (_playheadSeconds < 0 || _playheadSeconds > _maximumSeconds)
            {
                return;
            }

            var x = SecondsToPosition(_playheadSeconds, waveformRectangle);
            graphics.DrawLine(playheadPen, x, waveformRectangle.Top, x, waveformRectangle.Bottom);

            var timeText = AudioCompressor.Models.AudioFileInfo.FormatTimecode(_playheadSeconds);
            using (var font = new Font("Segoe UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point))
            {
                var textSize = graphics.MeasureString(timeText, font);
                var labelRectangle = new RectangleF(
                    Math.Max(waveformRectangle.Left, Math.Min(waveformRectangle.Right - textSize.Width - 10, x - 8)),
                    waveformRectangle.Bottom - 24,
                    textSize.Width + 10,
                    18);
                graphics.FillRectangle(backgroundBrush, labelRectangle);
                graphics.DrawString(timeText, font, textBrush, new PointF(labelRectangle.Left + 5, labelRectangle.Top + 1));
            }
        }

        private int SecondsToPosition(double seconds, Rectangle waveformRectangle)
        {
            var ratio = _maximumSeconds <= 0 ? 0 : seconds / _maximumSeconds;
            return waveformRectangle.Left + (int)Math.Round(waveformRectangle.Width * ratio, MidpointRounding.AwayFromZero);
        }

        private double PositionToSeconds(int x, Rectangle waveformRectangle)
        {
            if (x < waveformRectangle.Left)
            {
                x = waveformRectangle.Left;
            }
            else if (x > waveformRectangle.Right)
            {
                x = waveformRectangle.Right;
            }

            var ratio = (x - waveformRectangle.Left) / (double)Math.Max(1, waveformRectangle.Width);
            return ratio * _maximumSeconds;
        }

        private double ClampPlayheadSeconds(double seconds)
        {
            var nextValue = seconds;
            if (nextValue < 0)
            {
                return -1;
            }

            if (nextValue > _maximumSeconds)
            {
                nextValue = _maximumSeconds;
            }

            if (nextValue < _selectionStartSeconds)
            {
                nextValue = _selectionStartSeconds;
            }
            else if (nextValue > _selectionEndSeconds)
            {
                nextValue = _selectionEndSeconds;
            }

            return nextValue;
        }

        private void SetPlayheadInternal(double seconds, bool raiseEvent)
        {
            var nextValue = ClampPlayheadSeconds(seconds);
            if (nextValue < 0)
            {
                nextValue = _selectionStartSeconds;
            }

            if (Math.Abs(_playheadSeconds - nextValue) < 0.001d)
            {
                return;
            }

            _playheadSeconds = nextValue;
            Invalidate();

            if (raiseEvent && PlayheadChanged != null)
            {
                PlayheadChanged(this, EventArgs.Empty);
            }
        }

        private bool IsPlayheadHit(Point location, Rectangle waveformRectangle)
        {
            if (_playheadSeconds < 0)
            {
                return false;
            }

            var playheadX = SecondsToPosition(_playheadSeconds, waveformRectangle);
            var hitRectangle = new Rectangle(
                playheadX - PlayheadHitPadding,
                waveformRectangle.Top,
                PlayheadHitPadding * 2,
                waveformRectangle.Height);
            return hitRectangle.Contains(location);
        }

        private void UpdateCursor(Point location)
        {
            var waveformRectangle = GetWaveformRectangle();
            if (GetHandleRectangle(true, waveformRectangle).Contains(location) || GetHandleRectangle(false, waveformRectangle).Contains(location))
            {
                Cursor = Cursors.SizeWE;
            }
            else if (IsPlayheadHit(location, waveformRectangle) || waveformRectangle.Contains(location))
            {
                Cursor = Cursors.Hand;
            }
            else
            {
                Cursor = Cursors.Hand;
            }
        }
    }
}
