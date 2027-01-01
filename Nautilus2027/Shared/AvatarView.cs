#nullable disable
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    /// <summary>
    /// The avatar in 3D from the game's own models (Formats\AvatarModel.cs), drawn in the background and always for the newest
    /// settings: quickly while something moves, then again with smooth edges. Drag turns it, the wheel zooms, right-drag or the arrow keys move it,
    /// a double-click puts the view back. With a Motion the avatar moves. Without the model files it falls back to the flat sketch.
    /// </summary>
    internal sealed class AvatarView : Border
    {
        // the models are big and the same for every view, so there is one of each, used by one picture at a time
        private static readonly object ModelGate = new object();
        private static readonly Lazy<AvatarModel>[] Models = new[] { false, true }.Select(f => new Lazy<AvatarModel>(() => AvatarModel.Available(f) ? new AvatarModel(f) : null)).ToArray();

        private readonly Image _image = new Image { Stretch = Stretch.Fill };
        private readonly TextBlock _text = new TextBlock { Text = "Loading the 3D model...", Foreground = new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA0)), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
        private readonly AvatarSketch _sketch = new AvatarSketch { Visibility = Visibility.Collapsed };

        private AvatarFile _shown;
        private bool _names, _beard, _bald, _hat, _whole, _busy, _dirty, _smoothNext, _failed;
        private float _yaw = 0.3f, _pitch = 0.04f, _zoom = 1, _moveX, _moveY;
        private float _full = 0.44f;         // the same without zoom
        private float _tall = 0.44f;        // height of the picture in metres
        private int _serial;
        private readonly System.Collections.Generic.HashSet<Key> _keys = new System.Collections.Generic.HashSet<Key>();
        private readonly System.Windows.Threading.DispatcherTimer _glide;
        private DateTime _glideAt;
        private Point _from;
        private MouseButton? _held;
        private bool? _drawnFemale;
        private AvatarRenderer.Picture _picture;        // the last one, to go on from when something on it moves
        private WriteableBitmap _canvas;
        private double _nextFrame, _stoppedAt = -1;
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private string _failedOn;                       // what was worn when the picture couldn't be drawn; null = there are no models at all
        private AvatarMotion _motion;
        private double _motionFrom, _cost = 1000;       // when it began; milliseconds the last quick picture took
        private bool Playing => _motion != null && _stoppedAt < 0;
        private double Time => _stoppedAt >= 0 ? _stoppedAt : Clock.Elapsed.TotalSeconds;
        private bool Moving => _picture != null && (_picture.Animated || _motion != null) && _stoppedAt < 0;

        /// <summary>What the avatar does, or null to stand still. It starts from the beginning, also when the picture was stopped.</summary>
        public AvatarMotion Motion
        {
            get => _motion;
            set { _motion = value != null && value.Moves ? value : null; _stoppedAt = -1; _motionFrom = Time; Ask(); }
        }
        /// <summary>An imported model in place of the avatar, on its skeleton; null = the avatar itself.</summary>
        public AvatarGuest Guest { get => _guest; set { _guest = value; Ask(); } }
        private AvatarGuest _guest;
        private static bool _preloading;

        /// <summary>After each picture, on the window's thread: names of worn items that aren't there, and of those still on their way.</summary>
        public event Action<string[], string[]> Drawn;

        public AvatarView()
        {
            Background = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x18));
            ClipToBounds = true;
            Cursor = Cursors.SizeAll;
            var g = new Grid();
            g.Children.Add(_sketch); g.Children.Add(_image); g.Children.Add(_text);
            Child = g;
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            SizeChanged += (s, e) => Ask();
            IsVisibleChanged += (s, e) => { if (IsVisible) Ask(); else _keys.Clear(); };
            Focusable = true;
            FocusVisualStyle = null;
            KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.None);
            // the keys work as soon as the mouse is over the picture, unless something is being typed
            MouseEnter += (s, e) => { if (!(Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)) Focus(); };
            _glide = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
            _glide.Tick += (s, e) => Glide();
        }

        /// <summary>The whole body rather than the face.</summary>
        public bool WholeBody
        {
            get => _whole;
            set { if (_whole == value) return; _whole = value; _zoom = 1; _moveX = _moveY = 0; Ask(); }
        }

        private void Shift(float x, float y) { _moveX = Math.Max(-1, Math.Min(1, _moveX + x)); _moveY = Math.Max(-2.5f, Math.Min(2.5f, _moveY + y)); }

        /// <summary>Shows these settings. names: the clothing list has been read.</summary>
        public void Show(AvatarFile a, bool names, bool beard, bool bald, bool hat)
        {
            _shown = a.Clone(); _names = names; _beard = beard; _bald = bald; _hat = hat;
            if (_failed && _failedOn != null && _failedOn != string.Join("|", a.Clothing) + a.Rig)
            {
                // something else is worn now: the 3D view may well work again
                _failed = false; _failedOn = null;
                _sketch.Visibility = Visibility.Collapsed; _image.Visibility = Visibility.Visible;
                Cursor = Cursors.SizeAll; ToolTip = null;
            }
            if (_failed) _sketch.Show(_shown, _beard, _bald, _hat);
            else Ask();
        }

        /// <summary>Draws again, for example after the objects folder changed.</summary>
        public void Ask()
        {
            _serial++; _dirty = true; _smoothNext = false;
            if (!_busy) Next();
        }

        private AvatarCamera Camera(AvatarModel m, double aspect)
        {
            var c = new AvatarCamera { Yaw = _yaw, Pitch = _pitch };
            float room = _motion?.Body != null ? 1.38f : 1.22f;      // arms go up, and to the sides
            float shown;       // metres from top to bottom of the picture
            if (_whole) { c.Target = new Vector3(0, (m.Top + m.Bottom) / 2 + (m.Top - m.Bottom) * 0.05f, 0); shown = (m.Top - m.Bottom) * room; }     // the buttons are above the head
            else { c.Target = m.FaceCentre - new Vector3(0, 0.005f, 0.05f); shown = 0.44f * m.Size; }
            if (aspect < 0.62) shown *= (float)(0.62 / aspect);       // a narrow window: keep the shoulders in
            _full = shown;
            shown /= _zoom;
            // the camera comes closer up to a point, then stays there and the lens zooms, so it never ends up inside the body
            float ahead = _whole ? 0 : 0.08f, away = Math.Max(AvatarCamera.NormalLens * shown / 2, _whole ? 1.2f : 0.7f);
            c.Distance = away + ahead;
            c.Lens = 2 * away / shown;
            var right = new Vector3((float)Math.Cos(_yaw), 0, -(float)Math.Sin(_yaw));
            // metres; up and down stops at the floor and above the head
            _moveY = Math.Max(m.Bottom - 0.1f - c.Target.Y, Math.Min(m.Top + 0.1f - c.Target.Y, _moveY));
            _tall = shown;
            c.Target += right * _moveX + Vector3.UnitY * _moveY;
            return c;
        }

        private async void Next()
        {
            // wait for something to show and to show it on; SizeChanged, IsVisibleChanged and Show come back here
            if (_shown == null || _failed || !IsVisible || ActualWidth < 8 || ActualHeight < 8) return;
            _busy = true;
            try
            {
                while (_dirty || _smoothNext || Moving)
                {
                    if (!_dirty && !_smoothNext)
                    {
                        // nothing changed but the time: draw the moving textures again
                        double wait = _nextFrame - Clock.Elapsed.TotalMilliseconds;
                        await Task.Delay((int)Math.Max(5, Math.Min(100, wait)));
                        if (!IsVisible) { _dirty = true; return; }
                        if (_dirty || !Moving) continue;
                        if (Window.GetWindow(this)?.WindowState == WindowState.Minimized) { _nextFrame = Clock.Elapsed.TotalMilliseconds + 300; continue; }
                        double began = Clock.Elapsed.TotalMilliseconds;
                        _nextFrame = began + (Playing ? 33 : 40);
                        var pic = _picture;
                        double time = Time;
                        var motion = _motion;
                        bool broken = false;
                        void Try(Action draw)
                        {
                            try { lock (ModelGate) draw(); }
                            catch (Exception ex) { broken = true; DebugLog.Error("Avatar preview", "moving picture", ex); }
                        }
                        if (motion == null) await Task.Run(() => Try(() => pic.Frame(time)));
                        else
                        {
                            var who = _shown;
                            int pxw = _canvas.PixelWidth, pxh = _canvas.PixelHeight;
                            bool fine = _cost < 7;       // smooth edges take four times as long: only when that is still quick
                            double at = time - _motionFrom;
                            await Task.Run(() => Try(() =>
                            {
                                var m = Model(who.IsFemale);
                                if (_guest != null) _guest.Pose(m, who, motion, at); else m.Pose(who, _names, motion, at);
                                pic = AvatarRenderer.Render(m, who, Camera(m, pxw / (double)pxh), pxw, pxh, fine, time);
                                if (_guest != null) m.GuestsGone();
                            }));
                            if (broken) { _motion = null; _dirty = true; continue; }      // back to standing still
                            double took = Clock.Elapsed.TotalMilliseconds - began;
                            _cost = _cost > 500 ? (fine ? took / 4 : took) : _cost * 0.8 + (fine ? took / 4 : took) * 0.2;
                            if (_dirty || motion != _motion || pic.Pixels.Length != _canvas.PixelWidth * _canvas.PixelHeight * 4) continue;
                            _picture = pic;
                        }
                        if (broken) { _stoppedAt = Clock.Elapsed.TotalSeconds; continue; }
                        if (_dirty) continue;
                        _canvas.WritePixels(new Int32Rect(0, 0, _canvas.PixelWidth, _canvas.PixelHeight), pic.Pixels, _canvas.PixelWidth * 4, 0);
                        continue;
                    }
                    bool smooth = !_dirty;
                    if (smooth)
                    {
                        int before = _serial;
                        await Task.Delay(90);       // still moving? then another quick one first
                        if (before != _serial) continue;
                    }
                    if (!IsVisible) { _dirty = true; return; }
                    _dirty = _smoothNext = false;
                    int serial = _serial;
                    var a = _shown;
                    bool names = _names;
                    var dpi = VisualTreeHelper.GetDpi(this);
                    double pw = ActualWidth * dpi.DpiScaleX, ph = ActualHeight * dpi.DpiScaleY, fit = Math.Min(1, Math.Sqrt(2000000 / (pw * ph)));     // very big windows: a slightly smaller picture, stretched
                    int w = Math.Max(8, (int)Math.Round(pw * fit)), h = Math.Max(8, (int)Math.Round(ph * fit));
                    if (_drawnFemale != a.IsFemale && !Models[a.IsFemale ? 1 : 0].IsValueCreated) { _image.Source = null; _text.Visibility = Visibility.Visible; }     // not the other body while it loads
                    AvatarRenderer.Picture px = null;
                    double now = Time, since = now - _motionFrom;
                    var doing = _motion;
                    var guest = _guest;
                    string[] missing = null, coming = null;
                    string problem = null;
                    await Task.Run(() =>
                    {
                        lock (ModelGate)
                        {
                            try
                            {
                                var m = Model(a.IsFemale);
                                if (m == null) { problem = "the model files aren't in " + AvatarModel.BodyFolder(a.IsFemale); return; }
                                if (guest != null) guest.Pose(m, a, doing, since);
                                else
                                {
                                    m.Pose(a, names);
                                    if (doing != null) m.Pose(a, names, doing, since);
                                }
                                px = AvatarRenderer.Render(m, a, Camera(m, w / (double)h), w, h, smooth, now);
                                if (guest != null) m.GuestsGone();
                                missing = m.StandIns.ToArray(); coming = m.Coming.ToArray();
                            }
                            catch (Exception ex) { problem = ex.Message; DebugLog.Error("Avatar preview", null, ex); }
                        }
                    });
                    if (problem != null)
                    {
                        _failed = true;
                        _failedOn = AvatarModel.Available(a.IsFemale) ? string.Join("|", a.Clothing) + a.Rig : null;
                        _image.Visibility = _text.Visibility = Visibility.Collapsed;
                        _sketch.Visibility = Visibility.Visible;
                        _sketch.Show(_shown, _beard, _bald, _hat);
                        Cursor = null;
                        ToolTip = "A flat sketch, because the 3D model couldn't be shown: " + problem;
                        return;
                    }
                    _picture = px;
                    if (_canvas == null || _canvas.PixelWidth != w || _canvas.PixelHeight != h || _image.Source != _canvas) _image.Source = _canvas = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                    _canvas.WritePixels(new Int32Rect(0, 0, w, h), px.Pixels, w * 4, 0);
                    _text.Visibility = Visibility.Collapsed;
                    Drawn?.Invoke(missing, coming);
                    _drawnFemale = a.IsFemale;
                    if (!smooth && !Playing) _smoothNext = true;
                    // get the other body ready too, so changing over is instant
                    var other = Models[a.IsFemale ? 0 : 1];
                    if (!other.IsValueCreated && !_preloading) { _preloading = true; _ = Task.Run(() => { try { _ = other.Value; } catch (Exception ex) { DebugLog.Error("Avatar preview", null, ex); } }); }
                }
            }
            finally { _busy = false; }
        }

        private static AvatarModel Model(bool female) => Models[female ? 1 : 0].Value;

        /// <summary>The avatar as a GLB file: posed, with its textures and colours as shown. Runs on any thread.</summary>
        public static byte[] Glb(AvatarFile a, string name, bool names)
        {
            lock (ModelGate)
            {
                var m = Model(a.IsFemale) ?? throw new System.IO.FileNotFoundException("The model files aren't in " + AvatarModel.BodyFolder(a.IsFemale));
                m.Pose(a, names);
                return AvatarExport.Glb(m, a, name);
            }
        }

        /// <summary>A still picture of the avatar (or a guest) as BGRA, for menus. Runs on any thread.</summary>
        public static byte[] Picture(AvatarFile a, bool names, bool whole, int w, int h, AvatarGuest guest = null)
        {
            lock (ModelGate)
            {
                var m = Model(a.IsFemale) ?? throw new System.IO.FileNotFoundException("The model files aren't in " + AvatarModel.BodyFolder(a.IsFemale));
                if (guest != null) guest.Pose(m, a, null, 0); else m.Pose(a, names);
                float shown = whole ? (m.Top - m.Bottom) * 1.08f : 0.42f * m.Size, away = AvatarCamera.NormalLens * shown / 2;
                var c = new AvatarCamera { Yaw = 0.3f, Pitch = 0.04f, Lens = AvatarCamera.NormalLens, Distance = away + (whole ? 0 : 0.08f), Target = whole ? new Vector3(0, (m.Top + m.Bottom) / 2, 0) : m.FaceCentre - new Vector3(0, 0.005f, 0.05f) };
                var o = AvatarRenderer.Render(m, a, c, w, h, true).Pixels;
                if (guest != null) m.GuestsGone();
                return o;
            }
        }

        /// <summary>Meshes as they are, without a skeleton, seen from far away (so nothing looks smaller for being further back). Runs on any thread.</summary>
        public static byte[] Still(bool female, System.Collections.Generic.List<AvatarMesh> meshes, Vector3 middle, float yaw, float tall, int w, int h)
        {
            lock (ModelGate)
            {
                var m = Model(female);
                if (m == null) return new byte[4 * w * h];
                m.Meshes = meshes;
                var o = AvatarRenderer.Render(m, new AvatarFile { Rig = female ? AvatarFile.FemaleRig : AvatarFile.MaleRig }, new AvatarCamera { Target = middle, Yaw = yaw, Distance = 60, Lens = 120 / tall }, w, h, true).Pixels;
                m.GuestsGone();
                return o;
            }
        }

        // ------------------------------------------------------------------ keys: arrows or WASD move the camera, Q / E turn, R / F tilt, + / - zoom, 1 2 3 front, side and back

        private static readonly Key[] Moves = { Key.Up, Key.Down, Key.Left, Key.Right, Key.W, Key.A, Key.S, Key.D, Key.Q, Key.E, Key.R, Key.F, Key.PageUp, Key.PageDown, Key.OemPlus, Key.Add, Key.OemMinus, Key.Subtract };

        private void Glide()
        {
            bool On(params Key[] k) => k.Any(_keys.Contains);
            if (_keys.Count == 0 || !IsKeyboardFocused) { _keys.Clear(); _glide.Stop(); return; }
            var now = DateTime.UtcNow;
            float t = Math.Min(0.1f, (float)(now - _glideAt).TotalSeconds);
            _glideAt = now;
            // a picture's height in about 1.4 seconds, three times that with Shift
            bool fast = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            float step = _tall * 0.7f * t * (fast ? 3 : 1);
            Shift((On(Key.Right, Key.D) ? step : 0) - (On(Key.Left, Key.A) ? step : 0), (On(Key.Up, Key.W, Key.PageUp) ? step : 0) - (On(Key.Down, Key.S, Key.PageDown) ? step : 0));
            float turn = 1.8f * t * (fast ? 2 : 1);
            _yaw += (On(Key.E) ? turn : 0) - (On(Key.Q) ? turn : 0);
            Tilt((On(Key.R) ? turn : 0) - (On(Key.F) ? turn : 0));
            if (On(Key.OemPlus, Key.Add)) Zoom((float)Math.Pow(fast ? 20 : 4, t));
            if (On(Key.OemMinus, Key.Subtract)) Zoom((float)Math.Pow(fast ? 20 : 4, -t));
            Ask();
        }

        /// <summary>Where the camera looks from. Setting it also ends any movement by keys.</summary>
        public (float Yaw, float Pitch) Angle { get => (_yaw, _pitch); set { _keys.Clear(); (_yaw, _pitch) = value; Ask(); } }

        private void Tilt(float by) => _pitch = Math.Max(-1.2f, Math.Min(1.3f, _pitch + by));
        private void Zoom(float by) => _zoom = Math.Max(_full / Farthest, Math.Min(_full / Closest, _zoom * by));
        private const float Farthest = 16, Closest = 0.01f;       // metres from top to bottom of the picture

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_failed || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0) return;
            if (e.Key == Key.Home || e.Key == Key.D0 || e.Key == Key.NumPad0) { ResetView(); e.Handled = true; }
            else if (e.Key == Key.Space) { _stoppedAt = _stoppedAt >= 0 ? -1 : Clock.Elapsed.TotalSeconds; Ask(); e.Handled = true; }
            else if (e.Key == Key.D1 || e.Key == Key.NumPad1) { Front(); e.Handled = true; }
            else if (e.Key == Key.D2 || e.Key == Key.NumPad2) { Side(); e.Handled = true; }
            else if (e.Key == Key.D3 || e.Key == Key.NumPad3) { Back(); e.Handled = true; }
            else if (Moves.Contains(e.Key))
            {
                if (_keys.Add(e.Key) && !_glide.IsEnabled) { _glideAt = DateTime.UtcNow.AddMilliseconds(-40); _glide.Start(); Glide(); }     // a tap moves a little too
                e.Handled = true;
            }
        }

        protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); if (_keys.Remove(e.Key)) e.Handled = true; }
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); _keys.Clear(); }

        // these turn the camera and leave where it is and the zoom alone
        public void Front() => Turn(0);
        public void Back() => Turn((float)Math.PI);
        /// <summary>From the side; again for the other side.</summary>
        public void Side() => Turn(Math.Abs(Math.Sin(_yaw) - 1) < 0.001 ? -(float)Math.PI / 2 : (float)Math.PI / 2);
        private void Turn(float yaw) { _yaw = yaw; _pitch = 0.04f; _moveX = 0; Ask(); }

        public void ResetView() { _yaw = 0.3f; _pitch = 0.04f; _zoom = 1; _moveX = _moveY = 0; Ask(); }

        // ------------------------------------------------------------------ mouse

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            if (_failed) return;
            Focus();
            if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
            {
                ResetView();
            }
            else if (_held == null && CaptureMouse()) { _held = e.ChangedButton; _from = e.GetPosition(this); }
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_held == null) return;
            var p = e.GetPosition(this);
            float dx = (float)(p.X - _from.X), dy = (float)(p.Y - _from.Y);
            if (dx == 0 && dy == 0) return;
            _from = p;
            if (_held == MouseButton.Left)
            {
                _yaw -= dx * 0.011f;
                Tilt(dy * 0.008f);
            }
            else
            {
                float s = _tall / (float)Math.Max(1, ActualHeight);
                Shift(-dx * s, dy * s);
            }
            Ask();
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (_held == e.ChangedButton) { _held = null; ReleaseMouseCapture(); e.Handled = true; }
        }

        protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); _held = null; }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_failed) return;
            // closer than the normal view, what is under the mouse stays under it
            float before = _full / Math.Max(1, _zoom);
            Zoom((float)Math.Pow(1.002, e.Delta));
            float by = (before - _full / Math.Max(1, _zoom)) / (float)Math.Max(1, ActualHeight);
            var p = e.GetPosition(this);
            Shift((float)(p.X - ActualWidth / 2) * by, (float)(ActualHeight / 2 - p.Y) * by);
            Ask();
            e.Handled = true;
        }
    }
}
