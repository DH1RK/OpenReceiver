using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Serilog;
using opentuner.MediaSources;

namespace opentuner.Utilities
{
    // the field "TELE" in the info line: no text, there is one, it is shown
    public enum TeleState { None, Available, Shown }

    // The text a station sends with its picture (#341), shown over the lower part of its video in the size of the settings:
    // as high as the text needs, at most the whole video.
    // The last messages of the station stay, the newest at the bottom (#345). Only when the user asks for it (field "TELE" in the info line, key T, menu of the video).
    // It is a sibling of the video control and lies in front of it.
    public sealed class StationTextOverlay : Control
    {
        private const int Margin_ = 6;

        private readonly Control _video;
        private readonly MainSettings _settings;
        private readonly Timer _hide_timer = new Timer();

        private const int HistoryLength = 3;

        private sealed class Message
        {
            public DateTime Time;
            public string Title;
            public string Text;

            // the time stands before the title, without a title before the text
            public string Head { get { return Title.Length > 0 ? Time.ToString("HH:mm:ss") + "  " + Title : ""; } }
            public string Body { get { return Title.Length > 0 ? Text : Time.ToString("HH:mm:ss") + "  " + Text; } }
        }

        private readonly List<Message> _history = new List<Message>();

        // the text was hidden again after its time
        public event Action StateChanged;
        private GuideText _text;
        private string _service;
        private bool _wanted;

        public StationTextOverlay(Control video, MainSettings settings)
        {
            _video = video;
            _settings = settings;
            _hide_timer.Tick += (s, e) =>
            {
                Wanted = false;
                StateChanged?.Invoke();
            };
            Disposed += (s, e) => _hide_timer.Dispose();
            _hand_timer.Tick += (s, e) =>
            {
                ShowHand();
                StateChanged?.Invoke();
            };
            Disposed += (s, e) => _hand_timer.Dispose();
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Color.Black;
            Visible = false;

            _video.SizeChanged += (s, e) => Place();
            _video.LocationChanged += (s, e) => Place();
            // full screen, large view, own window: the views move the video, the text goes with it
            _video.ParentChanged += (s, e) => Attach();
            Attach();
        }

        // The station moved to another tuner (#521): its texts and whether they are shown go with it.
        public sealed class State_
        {
            internal List<object> History;
            internal GuideText Text, Deleted;
            internal string Service;
            internal bool Wanted;
            internal DateTime HandUntil;
        }

        private DateTime _moved_until;     // so long the data of the station before are left aside

        public State_ Save()
        {
            return new State_ { History = new List<object>(_history), Text = _text, Deleted = _deleted, Service = _service, Wanted = _wanted, HandUntil = _hand_until };
        }

        public void Restore(State_ state)
        {
            _hand_until = state.HandUntil;
            _hide_timer.Stop();
            _history.Clear();
            foreach (object message in state.History)
                _history.Add((Message)message);
            _text = state.Text;
            _deleted = state.Deleted;
            _service = state.Service;
            _wanted = state.Wanted;
            _moved_until = DateTime.UtcNow.AddSeconds(15);
            ShowHand();
        }

        private void Attach()
        {
            Parent = _video.Parent;
            Place();
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Wanted
        {
            get { return _wanted; }
            set
            {
                _hide_timer.Stop();   // switched by the user: it stays as it is
                _wanted = value;
                Place();
            }
        }

        public bool HasText { get { return _history.Count > 0; } }

        private GuideText _deleted;     // the newest text when the user deleted them: it does not come back

        // Right click on the text, on the "T" of the info line or on the button TELE: the texts of this station are deleted.
        // A new one is taken again.
        public void Clear()
        {
            if (!HasText)
                return;

            Message newest = _history[_history.Count - 1];
            _deleted = new GuideText(newest.Title, newest.Text);
            _history.Clear();
            Wanted = false;
            Log.Information("Station text of {Station}: deleted", _service);
            StateChanged?.Invoke();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Right)
                return;

            _hand_until = DateTime.MinValue;
            ShowHand();
            Clear();
        }

        // Commands of the station (#529). The numbers acted on: a command is repeated for some seconds, and it stays done
        // when the station moves to another tuner (therefore one list for all videos).
        private static readonly HashSet<string> _done = new HashSet<string>();
        private const int HandSeconds = 30;
        private DateTime _hand_until;

        public bool HandRaised { get { return DateTime.UtcNow < _hand_until; } }

        private const string HandSign = "\u270B";
        private readonly Timer _hand_timer = new Timer();     // takes the hand down again

        private bool TextShown { get { return _wanted && HasText; } }

        // shows or hides the hand, and hides it when its time is over
        private void ShowHand()
        {
            _hand_timer.Stop();
            if (HandRaised)
            {
                _hand_timer.Interval = Math.Max(100, (int)(_hand_until - DateTime.UtcNow).TotalMilliseconds);
                _hand_timer.Start();
            }
            Place();
            Invalidate();
        }

        // the hand is twice as large as the text
        private Font HandFont()
        {
            using (Font text = TextFont())
                return new Font("Segoe UI Symbol", text.Size * 2);
        }

        private int HandHeight(Graphics g)
        {
            using (Font font = HandFont())
                return (int)Math.Ceiling(g.MeasureString(HandSign, font).Height);
        }

        private void Execute(GuideCommand command)
        {
            if (!_done.Add(_service + "#" + command.Number))
                return;

            Log.Information("Station {Station}: command {Command}", _service, command.Code);
            switch (command.Code)
            {
                case GuideCommandCode.Clear:
                    _history.Clear();
                    _deleted = null;
                    Wanted = false;
                    _hand_until = DateTime.MinValue;    // Clear takes the hand down too
                    ShowHand();
                    break;
                case GuideCommandCode.RaiseHand:
                    _hand_until = DateTime.UtcNow.AddSeconds(HandSeconds);
                    ShowHand();
                    break;
            }
        }

        public TeleState State { get { return !HasText ? TeleState.None : _wanted ? TeleState.Shown : TeleState.Available; } }

        // the data of the tuner, several times a second (UI thread)
        public void UpdateData(OTSourceData data)
        {
            // just moved here: the tuner may still report its station from before, until the new one is received
            if (DateTime.UtcNow < _moved_until)
            {
                if (data.service_name != _service)
                    return;
                _moved_until = DateTime.MinValue;
            }

            // another station: the list starts again and is not shown before the user asks
            if (!string.IsNullOrEmpty(data.service_name) && data.service_name != _service)
            {
                if (_service != null)
                {
                    _hide_timer.Stop();
                    _wanted = false;
                    _history.Clear();
                    _text = null;   // its text may have arrived before its name
                    _deleted = null;
                    _hand_until = DateTime.MinValue;
                    ShowHand();
                }
                _service = data.service_name;
            }

            if (ReferenceEquals(data.guide, _text))
                return;
            _text = data.guide;

            if (_text != null)
            {
                foreach (GuideCommand command in _text.Commands)
                    Execute(command);
                if (_text.Title.Length == 0 && _text.Text.Length == 0)
                    return;     // only commands
            }

            if (_text != null && _deleted != null)
            {
                if (_text.Title == _deleted.Title && _text.Text == _deleted.Text)
                    return;
                _deleted = null;
            }

            // a new entry only when the text changes, not when the same one is read again
            if (_text == null || (_history.Count > 0 && _history[_history.Count - 1].Title == _text.Title && _history[_history.Count - 1].Text == _text.Text))
                return;

            _history.Add(new Message { Time = DateTime.Now, Title = _text.Title, Text = _text.Text });
            if (_history.Count > HistoryLength)
                _history.RemoveAt(0);
            // Warning: the messages belong into the log at its normal level too
            Log.Warning("Station text of {Station}: {Title} {Text}", _service, _text.Title, _text.Text.Replace("\n", " / "));

            // a new text appears on its own if the user wants that, for the time set; if the user has switched it on, it stays
            if (_settings.station_text_auto && !(_wanted && !_hide_timer.Enabled))
            {
                _hide_timer.Stop();
                _wanted = true;
                if (_settings.station_text_seconds > 0)
                {
                    _hide_timer.Interval = Math.Min(_settings.station_text_seconds, 3600) * 1000;
                    _hide_timer.Start();
                }
            }

            Place();
            Invalidate();
        }

        // as high as the text needs, at most the whole video, at its lower edge
        private void Place()
        {
            bool show = (TextShown || HandRaised) && _video.Width > 4 * Margin_ && _video.Height > 0;

            if (show)
            {
                using (Graphics g = CreateGraphics())
                using (Font font = TextFont())
                {
                    int height = 2 * Margin_ + (HandRaised ? HandHeight(g) : 0);
                    int width = _video.Width;
                    if (TextShown)
                        foreach (Message message in _history)
                            height += Height_(g, font, _video.Width, message);
                    else
                        width = Math.Min(height, _video.Width);
                    height = Math.Min(height, _video.Height);
                    Bounds = new Rectangle(_video.Left, _video.Bottom - height, width, height);
                }
            }

            if (Visible != show)
                Visible = show;
            if (show)
            {
                BringToFront();
                Invalidate();
            }
        }

        // the size of the settings, never smaller to make a long text fit (what does not fit is cut off)
        private Font TextFont()
        {
            return new Font("Segoe UI Semibold", Math.Max(8, Math.Min(24, _settings.station_text_font)));
        }

        private static int Height_(Graphics g, Font font, int width, Message message)
        {
            return Measure(g, font, width, message.Head) + Measure(g, font, width, message.Body);
        }

        private static int Measure(Graphics g, Font font, int width, string text)
        {
            return string.IsNullOrEmpty(text) ? 0 : (int)Math.Ceiling(g.MeasureString(text, font, width - 2 * Margin_).Height);
        }

        private float DrawBlock(Graphics g, Font font, StringFormat format, string text, Brush brush, float y)
        {
            int height = Measure(g, font, Width, text);
            float room = Math.Min(height, Height - y - Margin_);
            if (room > 0)
                g.DrawString(text, font, brush, new RectangleF(Margin_, y, Width - 2 * Margin_, room), format);
            return y + height;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            int hand_height = 0;
            if (HandRaised)
            {
                hand_height = HandHeight(e.Graphics);
                using (Font hand = HandFont())
                    e.Graphics.DrawString(HandSign, hand, Brushes.Gold, Margin_, Margin_);
            }

            if (!TextShown)
                return;

            using (Font font = TextFont())
            using (StringFormat format = new StringFormat() { Trimming = StringTrimming.EllipsisWord, FormatFlags = StringFormatFlags.LineLimit })
            {
                // if not all fit into the video, the oldest are left out
                int first = _history.Count - 1;
                int used = 2 * Margin_ + hand_height + Height_(e.Graphics, font, Width, _history[first]);
                while (first > 0 && used + Height_(e.Graphics, font, Width, _history[first - 1]) <= Height)
                    used += Height_(e.Graphics, font, Width, _history[--first]);

                float y = Margin_ + hand_height;
                for (int c = first; c < _history.Count; c++)
                {
                    Message message = _history[c];
                    bool newest = c == _history.Count - 1;
                    y = DrawBlock(e.Graphics, font, format, message.Head, newest ? Brushes.Gold : Brushes.DarkGoldenrod, y);
                    y = DrawBlock(e.Graphics, font, format, message.Body, newest ? Brushes.White : Brushes.DarkGray, y);
                }
            }
        }
    }
}
