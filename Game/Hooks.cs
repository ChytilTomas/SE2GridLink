using System.Diagnostics;
using HarmonyLib;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.WorldObjects.Character;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.VRage.Animation.Client.Animator;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Input;
using Keen.VRage.Core.Platform;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Input;
using Keen.VRage.Input.EngineComponents;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.EngineComponents;
using SE2Core;

namespace SE2GridLink.Game;

/// <summary>
/// The grid list: which grids can be reached, and the game's own control panel of the chosen one. One key raises the arm with the emitter; while it
/// is up the mouse works the hologram: it moves the finger, left opens the grid under it, the wheel goes on in the list, right leaves.
///
/// Threads: the server scene's tick scans and decides; the client scene's tick reads keys and drives the terminal. They exchange
/// only the immutable values below. A panel opens only on a grant the server gave for that key press.
/// </summary>
[FeatureDeclarations]
internal static class Hooks
{
    private const string WristDefault = "Keyboard::O";        // no action of the game uses it, and every keyboard has it
    private const double SlowScan = 4;      // ms on the server thread
    private const int MaxLogged = 20;
    private static readonly TimeSpan SwitchTime = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan AlertTime = TimeSpan.FromSeconds(4);
    private static readonly string[] ArmBones = ["Shoulder_L", "Elbow_L", "ElbowPart1_L", "Wrist_L"];

    private static Feature _probe = null!, _panel = null!, _header = null!, _wrist = null!, _emitter = null!, _arm = null!, _hands = null!, _hologram = null!, _details = null!, _mouse = null!, _pointer = null!, _legend = null!, _sounds = null!;

    private sealed class Key(DigitalInput input)
    {
        public DigitalInput Input => input;

        private bool _down = true;      // a key held while the world loads, or since a menu was open, is not a press

        public bool Down => _down;

        public bool Pressed(IInputDevice? device, bool accepted)
        {
            bool down = device?.GetDigitalState(input) == true, pressed = down && !_down && accepted;
            _down = down;
            return pressed;
        }
    }

    private sealed record Scan(Session Server, GridList List);
    private sealed record Ask(Session Server, int GridId, bool Switch);              // from the open panel of another grid
    private sealed record Answer(Ask To, GridEntry? Entry);      // no entry: refused
    private sealed record ReportAsk(Session Server, HashSet<int> ClientGrids);

    // server -> client
    private static Scan? _scan;
    private static Answer? _answer;
    // client -> server
    private static Ask? _ask;
    private static ReportAsk? _reportAsk;

    // client thread
    private static Key? _wristKey;
    private static readonly Key Left = new(MouseInputs.Left), RightButton = new(MouseInputs.Right);
    private static readonly HashSet<InputId> MouseOfHologram = [(InputId)MouseInputs.Left, (InputId)MouseInputs.Right, MouseInputs.VerticalWheel];
    private static readonly HashSet<InputControl> Withheld = new(ReferenceEqualityComparer.Instance);     // the game must not get the rest of them either
    private static IPlatformWindow? _window;
    private static bool _mouseTaken;        // from the game, while the arm is up and until the buttons are released
    private static float _speed = .25f;
    private static bool _pointing;          // the same for its movement
    private static readonly Touchpad Pad = new();
    private static readonly ListPointer Pointer = new();
    private static readonly RowTouch Touch = new();
    private static readonly SignalWatch Signal = new();
    private static ArmLift _reach;          // of the right arm to the hologram
    private static int _tapped = -1;        // the grid under the finger when the tap began
    private static (GridEntry Entry, long At)? _switch;      // granted; opens as soon as the present panel is gone
    private static readonly ListPointer OnPage = new();     // the finger on the page of the settings; its "grids" are the rows
    private static bool _page;              // the hologram shows the settings
    private static Knob _tappedKnob;        // or this part of the upper line
    private static int _slide = -1;         // the setting whose slider the finger holds
    private static HashSet<InputId>? _heldBefore;   // waits for the new key; these were down already
    private static DigitalInput? _newKey;   // chosen, and not released yet: the game must not get it
    private static WristSettings _settings = new();
    private static SettingsFile? _settingsFile;
    private static bool _unsaved;
    private static (Notice What, long At)? _alert;
    private static Session? _client;
    private static int _selected = -1;      // the grid the pointer is on
    private static SessionEnd? _ended;      // a panel has closed, and it is not known yet why; the server thread looks at it too
    private static Entity? _me;             // the player's character, also while it sits
    private static Session? _mySession;
    private static ArmLift _lift;
    private static bool _raised;
    private static float _swayed;           // seconds into the present round
    private static bool _handsFree;         // since the arm went up; the game needs a moment to put a tool away
    private static bool _reportDue;         // a report follows each time the arm has arrived
    private static long _movedAt;
    private static float _seconds;          // since the tick before
    private static WristTuning _tuning = new(), _made = new();     // with the player's settings, and before them
    private static long _tuningReadAt;
    private static DateTime _tuningFrom;
    // server thread
    private static long _scannedAt;
    private static Scan? _logged;
    private static Scan? _idsOf;
    private static int[] _ids = [];        // of the grids in that scan
    private static (GridList? List, int Selected, int First, bool Pressed, Bearing? Bearing, Notice? Alert, SettingsView? Settings, Knob Knob) _viewOf;
    private static Bearing? _bearing;       // of the grid under the finger
    private static int _bearingOf = -1;
    private static PillView? _view;         // what the hologram shows of them
    private static bool _slowScan;
    private static bool _detailed;          // the last scan asked for batteries and damage

    public static void Declare()
    {
        _probe = Feature.Define("Grid scan and keys", f =>
            f.Postfix(typeof(Scene), nameof(Scene.Tick), typeof(Hooks), nameof(SceneTick), args: [typeof(bool)]));
        _panel = Feature.Define("Remote control panel", RemotePanel.Declare, _probe);
        Feature.Define("Grayed out buttons", GrayedOut.Declare, _panel);
        _header = Feature.Define("Connection in the panel header", _ => { }, _panel);      // on its own: only looks, must not stop the panel
        _wrist = Feature.Define("Wrist terminal", _ => { }, _probe);        // on its own: a fault here must not stop the grid list
        _emitter = Feature.Define("Emitter on the wrist", _ => { }, _wrist);
        _arm = Feature.Define("Raised arm", ArmRaise.Declare, _wrist);
        _hands = Feature.Define("Empty hands while the arm is up", _ => { }, _arm);
        _hologram = Feature.Define("Hologram", Projector.Declare, _emitter, _arm);
        ArmRaise.Finger = Feature.Define("Finger on the hologram", _ => { }, _hologram);
        ArmRaise.Head = Feature.Define("Head turns to the hologram", _ => { }, _hologram);
        _mouse = Feature.Define("Mouse only for the hologram while the arm is up", f => f.Prefix(typeof(InputContext), "Dispatch", typeof(Hooks), nameof(BeforeDispatch)), _wrist);
        _pointer = Feature.Define("Mouse moves the finger", f => f.Prefix(typeof(CharacterMovementInputHandlerComponent), "HandleMouseLook", typeof(Hooks), nameof(BeforeLook)), _mouse, _hologram);
        _details = Feature.Define("Direction, battery and damage on the hologram", _ => { }, _hologram);       // on its own: without it the list still works
        Projector.AboutGrid = action => _details.Run(action);
        _legend = Feature.Define("Legend of the controls", _ => { }, _wrist);
        _sounds = Feature.Define("Sounds", _ => { }, _probe);
    }

    /// <summary>Main thread, 1 Hz, and independent of the hooks: a feature that switched itself off must not leave a panel open.</summary>
    public static void Tick()
    {
        Projector.Release();
        if (RemotePanel.Target != null && !(_probe.On && _panel.On))
            RemotePanel.Abandon(Sessions.Client);
        if (!(_probe.On && _wrist.On))
            ForgetWrist();
        else
        {
            if (!_hologram.On)
                Projector.Remove();
            if (!_emitter.On)
                Emitter.Remove();
            if (!_legend.On)
                Legend.Remove();
        }
    }

    private static void SceneTick(Scene __instance)
    {
        if (Sessions.Server is { } server && ReferenceEquals(server.Scene, __instance))
            ServerTick(server);
        else if (Sessions.Client is { } client && ReferenceEquals(client.Scene, __instance))
            ClientTick(client);
    }

    // ------------------------------------------------------------------------------------------------ server thread

    private static void ServerTick(Session server)
    {
        if (server.IsUnloading)
            return;
        var ask = Interlocked.Exchange(ref _ask, null);
        var report = Interlocked.Exchange(ref _reportAsk, null);
        if (report?.Server == server)
            GridScan.Report(server, report.ClientGrids);

        // Once a second; four times while a panel is open or has just closed, so that a lost connection is noticed soon.
        double every = RemotePanel.Target != null || Volatile.Read(ref _ended) != null ? 0.25 : 1;
        int open = RemotePanel.Target?.GridId ?? -1, closed = Volatile.Read(ref _ended)?.GridId ?? -1;
        if (ConditionScan.Pending || GridScan.Pending)
            every = 0.25;
        bool detailed = Volatile.Read(ref _raised) && RemotePanel.Target == null && _details.On;       // behind a panel the hologram is hidden
        if (ask == null && (!detailed || _detailed) && Stopwatch.GetElapsedTime(_scannedAt).TotalSeconds < every)
            return;
        bool first = detailed && !_detailed;        // compiles code, or counts everything at once
        _detailed = detailed;
        if (!detailed)
            ConditionScan.Forget();
        _scannedAt = Stopwatch.GetTimestamp();
        if (_logged?.Server != server)
        {
            _slowScan = false;
            GridScan.NewWorld();
        }
        var list = GridList.From(GridScan.Read(server, id => id == ask?.GridId || id == open || id == closed, detailed ? grids => _details.Run(() => ConditionScan.Read(server, grids, Volatile.Read(ref _selected)), null) : null));
        double took = Stopwatch.GetElapsedTime(_scannedAt).TotalMilliseconds;
        if (took > SlowScan && !_slowScan && !first && _logged?.Server == server)     // the first scan of a world also compiles the code
        {
            _slowScan = true;
            Log.Write($"SCAN is slow: {took:F1} ms for {list.All.Count} grids with an antenna");
        }
        var scan = new Scan(server, list);
        Volatile.Write(ref _scan, scan);
        if (ask?.Server == server)
            Volatile.Write(ref _answer, new Answer(ask, list.FindReachable(ask.GridId)));

        var changes = list.ChangesSince(_logged?.Server == server ? _logged.List : GridList.Empty).ToList();
        _logged = scan;
        foreach (string change in changes.Take(MaxLogged))
            Log.Write("SCAN " + change);
        if (changes.Count > 0)
            Log.Write($"SCAN changed: {list.Reachable.Count} grids can be reached{(changes.Count > MaxLogged ? $" ({changes.Count - MaxLogged} more changes)" : "")}");
    }

    // ------------------------------------------------------------------------------------------------ client thread

    private static void ClientTick(Session client)
    {
        if (!ReferenceEquals(_client, client))
        {
            _client = client;
            Pointer.Show([]);
            Volatile.Write(ref _ended, null);
            _switch = null;
            _alert = null;
            Signal.Forget();
            Withheld.Clear();
            RemotePanel.Forget();
            Interlocked.Exchange(ref _answer, null);
            ForgetWrist();
        }
        if (client.IsUnloading)
        {
            RemotePanel.Forget();
            ForgetWrist();
            return;
        }
        var scan = Volatile.Read(ref _scan) is { } s && s.Server == Sessions.Server ? s : null;

        if (Touch.Moved(Pointer.GridId) && _pointing)       // before the new list comes in: only what the mouse did
            Play(Cue.Row);
        if (!ReferenceEquals(_idsOf, scan))
            (_idsOf, _ids) = (scan, scan == null ? [] : [.. scan.List.ById.Select(e => e.GridId)]);
        Pointer.Show(_ids);
        _selected = Pointer.GridId;
        Touch.Rests(_selected);
        var engine = Singleton<VRageCore>.Instance.Engine;
        var window = engine.Single<IPlatformWindows>().Window;
        var devices = engine.Get<InputEngineComponent>().DeviceManager;
        _window = window;
        bool accepted = window.IsActive && !window.ShowCursor;      // the cursor shows in every menu, the terminal included
        _panel.Run(() => FollowPanel(client, scan, accepted));
        if (_settingsFile == null)
            LoadSettings();
        bool asking = _heldBefore != null;      // the press that answers is not also the one that lowers the arm
        TakeKey(devices.Keyboard, accepted);
        bool wrist = _wristKey!.Pressed(devices.Keyboard, accepted && !asking), left = Left.Pressed(devices.Mouse, accepted), right = RightButton.Pressed(devices.Mouse, accepted);
        int notches = accepted ? (int)MathF.Round(devices.Mouse?.GetAnalogState(MouseInputs.VerticalWheel) ?? 0) : 0;
        _wrist.Run(() =>
        {
            if (right && _page)
            {
                right = false;      // back to the list first
                ShowPage(false);
            }
            FollowMouse(scan, left, -notches);
            FollowArm(client, wrist || right && _raised, scan?.List);
        });
        _pointing = _pointer.On && _raised && Projector.On && RemotePanel.Target == null && _switch == null;
        _legend.Run(() => Legend.Show(client, _wrist.On && _raised && accepted && RemotePanel.Target == null && _switch == null
            ? new Legend.State(_pointer.On && _hologram.On, _hologram.On && scan?.List.Reachable.Count > 0, !_page && _selected >= 0, scan?.List.Reachable.Count > Pill.MaxRows,
                _page, _page && OnPage.GridId > 0, _page && _heldBefore == null && (OnPage.GridId >= 0 || KnobUnder() != Knob.None), KeyName()) : null, _wristKey.Input));
        _mouseTaken = _wrist.On && (_raised || _mouseTaken && (Left.Down || RightButton.Down));
    }

    /// <summary>The hologram's own controls. steps: how far down the list the wheel was turned.</summary>
    private static void FollowMouse(Scan? scan, bool click, int steps)
    {
        bool works = _raised && RemotePanel.Target == null && _switch == null && Projector.On;     // nothing is done blindly
        if (_page)
        {
            FollowPage(works, click, steps);
            return;
        }
        if (works && steps != 0 && (_ended == null || !_panel.On))     // else the list may still have the grid that was just lost; the new one comes by itself
        {
            bool scrolled = Pointer.Step(steps);
            if (scrolled)
                Pad.Swipe(steps);
            _selected = Pointer.GridId;
            if (Touch.Moved(_selected))
                Play(scrolled ? Cue.Scroll : Cue.Row);
        }
        var spot = KnobUnder();
        if (works && click)
        {
            if (_selected < 0 && spot == Knob.None)
                Play(Cue.Refused);
            else if (Pad.Tap())
                (_tapped, _tappedKnob) = (_selected, spot);
        }
        bool pressed = Pad.Move(Pointer.At, _seconds);
        if (pressed && works && _tappedKnob == Knob.Gear && spot == Knob.Gear)
        {
            Play(Cue.Open);
            ShowPage(true);
        }
        else if (pressed && works && _tapped >= 0 && _tapped == _selected)       // not another grid than the one under the finger at the click
            RequestOpen(scan);
        if (pressed || !works)
            (_tapped, _tappedKnob) = (-1, Knob.None);
        Pointer.Held = Pad.Tapping;
    }

    // ------------------------------------------------------------------------------------------------ the settings, client thread

    private static Knob KnobUnder() => _page ? Pill.KnobAt(WristSettings.Count, OnPage.At, settings: true)
        : Pill.KnobAt(Math.Min(_ids.Length, Pill.MaxRows), Pointer.At, settings: false);

    private static void ShowPage(bool on)
    {
        if (_page == on)
            return;
        if (on)
        {
            OnPage.Show([.. Enumerable.Range(0, WristSettings.Count)]);
            OnPage.Put(new System.Numerics.Vector2(162, 9.8f));     // on the arrow, wherever the gear was on a shorter list: a second click goes back
        }
        else
        {
            Pointer.Put(OnPage.At);
            _selected = Pointer.GridId;
            Touch.Rests(_selected);
            SaveSettings();
        }
        _page = on;
        _slide = -1;
        _heldBefore = null;
        (_tapped, _tappedKnob) = (-1, Knob.None);
        Pointer.Held = OnPage.Held = Pad.Tapping;
        Log.Write(on ? "SETTINGS shown" : "SETTINGS left");
    }

    private static void FollowPage(bool works, bool click, int steps)
    {
        int row = OnPage.GridId;
        var spot = KnobUnder();
        if (works && click && _heldBefore != null)
        {
            _heldBefore = null;     // no new key after all
            click = false;
        }
        if (works && click && (row >= 0 || spot != Knob.None && (spot != Knob.Reset || _settings.Changed)) && Pad.Tap())
            (_tapped, _tappedKnob) = (row, spot);
        if (works && steps != 0 && row > 0 && _slide < 0)
            Change(_settings.Turn((Setting)row, -steps));
        bool hold = _slide >= 0 && works && Left.Down;
        if (_slide >= 0 && !hold)
            _slide = -1;
        bool pressed = Pad.Move(OnPage.At, _seconds, hold);
        if (pressed && works && _tappedKnob == spot && _tapped == row)
        {
            if (spot == Knob.Back)
            {
                Play(Cue.Open);
                ShowPage(false);
                return;
            }
            if (spot == Knob.Reset)
            {
                Play(Cue.Open);
                Change(new WristSettings());
            }
            else if (row == 0)
            {
                Play(Cue.Open);
                _heldBefore = [];
                _newKey = null;
            }
            else if (row > 0 && Pill.SliderAt(OnPage.At.X) != null)
                _slide = row;
        }
        if (_slide >= 0)
            Change(_settings.Slide((Setting)_slide, Math.Clamp((OnPage.At.X - Pill.SliderFrom) / Pill.SliderWide, 0, 1)));
        if (pressed || !works)
            (_tapped, _tappedKnob) = (-1, Knob.None);
        OnPage.Held = Pad.Tapping && _slide < 0;
    }

    private static void Change(WristSettings now)
    {
        if (now == _settings)
            return;
        bool key = now.Key != _settings.Key;
        _settings = now;
        _unsaved = true;
        _tuning = now.Apply(_made);
        if (key)
            BindKey();
        Play(Cue.Row);      // also lets hear how loud it is now
    }

    /// <summary>After a click on the key's row: the next key that goes down is the new one. Escape and a click leave everything as it was.</summary>
    private static void TakeKey(IInputDevice? keyboard, bool accepted)
    {
        if (_newKey is { } taken && keyboard?.GetDigitalState(taken) != true)
            _newKey = null;
        if (_heldBefore is not { } held)
            return;
        if (!accepted || keyboard == null || !_raised || !_page)
        {
            _heldBefore = null;
            return;
        }
        bool starts = held.Count == 0;
        if (starts)
            held.Add(MouseInputs.Left);      // so that it is not empty; the rest is what is down now
        foreach (var (id, about) in KeyboardInputs.Inputs)
        {
            if (id.Type != InputType.Digital)
                continue;
            var input = new DigitalInput(id);
            if (!keyboard.GetDigitalState(input))
                held.Remove(id);
            else if (starts)
                held.Add(id);
            else if (!held.Contains(id) && (about.Name == "Keyboard::Escape" || WristSettings.KeyAllowed(about.Name)))
            {
                _heldBefore = null;
                _newKey = input;
                if (about.Name != "Keyboard::Escape")
                    Change(_settings with { Key = about.Name == PluginKeys.Name("wrist", WristDefault) ? null : about.Name });
                return;
            }
        }
    }

    private static string KeyName() => WristSettings.KeyLabel(_settings.Key ?? PluginKeys.Name("wrist", WristDefault));

    private static void BindKey()
    {
        var own = _settings.Key == null ? null : PluginKeys.Parse(_settings.Key);
        if (own == null && _settings.Key != null)
        {
            Log.Write($"SETTINGS: {_settings.Key} is not a key, using the default");
            _settings = _settings with { Key = null };
        }
        _wristKey = new Key(own ?? PluginKeys.Get("wrist", WristDefault));
        Log.Write($"KEY to raise the arm: {KeyName()}");
    }

    private static void LoadSettings()
    {
        _settingsFile = new SettingsFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers2", "GridLink", "settings.json"));
        _settings = _settingsFile.Load(out string? problem);
        if (problem != null)
            Log.Write($"SETTINGS not readable, using the defaults: {problem}");
        _tuning = _settings.Apply(_made);
        BindKey();
        Log.Write($"SETTINGS size {_settings.Size}, brightness {_settings.Brightness}, finger {_settings.Finger}, sounds {_settings.Sounds} %");
    }

    /// <summary>When the page is left, however that happens.</summary>
    private static void SaveSettings()
    {
        if (!_unsaved || _settingsFile == null)
            return;
        _unsaved = false;
        string? problem = _settingsFile.Save(_settings);
        Log.Write(problem == null ? $"SETTINGS saved: key {KeyName()}, size {_settings.Size}, brightness {_settings.Brightness}, finger {_settings.Finger}, sounds {_settings.Sounds} %" : $"SETTINGS not saved: {problem}");
    }

    /// <summary>The game's step that turns the view. The hologram takes the movement; only what goes beyond its edge turns the view. The game always
    /// gets the call, if only with nothing in it: it keeps turning at the last speed until it hears of a new one.</summary>
    private static void BeforeLook(ref Keen.VRage.Library.Mathematics.Vector2 control)
    {
        if (!_pointing || !_probe.On || _window is not { ShowCursor: false })
            return;
        if (_slide < 0)
            _speed = _tuning.PointerSpeed;      // its own slider must not change it while the finger is on it
        var move = new System.Numerics.Vector2(control.X, control.Y) * _speed;
        System.Numerics.Vector2 rest;
        if (_slide >= 0)
        {
            OnPage.Push(move with { Y = 0 });       // the finger stays on its slider, and the view stays where it is
            rest = default;
        }
        else
            rest = (_page ? OnPage : Pointer).Push(move) / _speed;
        control = new Keen.VRage.Library.Mathematics.Vector2(rest.X, rest.Y);
    }

    /// <summary>False keeps the action from the game: with the arm up the mouse buttons and the wheel are the hologram's.</summary>
    private static bool BeforeDispatch(InputControl control, ControlActivation activation)
    {
        if (activation is ControlActivation.End or ControlActivation.Cancel)
            return Withheld.Count == 0 || !Withheld.Remove(control);
        // The window is asked again: when a menu closes with a button held, the game starts that action before the next tick.
        // While GridLink waits for a new key, that key must not do in the game what it does there.
        bool ours = _probe.On && _window is { ShowCursor: false } && (_mouseTaken && control.Inputs.Any(MouseOfHologram.Contains)
            || (_heldBefore != null || _newKey != null) && activation == ControlActivation.Start && control.Inputs.Any(KeyboardInputs.Inputs.ContainsKey));
        if (!ours)
        {
            if (Withheld.Count == 0)
                return true;
            if (activation == ControlActivation.ValueChange)
                return !Withheld.Contains(control);
            Withheld.Remove(control);
            return true;
        }
        if (activation == ControlActivation.Start)
            Withheld.Add(control);
        return false;
    }

    // ------------------------------------------------------------------------------------------------ the wrist, client thread

    private static void ForgetWrist()
    {
        if (_me is { } me)
            _mySession!.OnBeforeEntityRemovedFromScene.Remove(me, CharacterGoes);
        LetGo();
    }

    private static void CharacterGoes(Entity _) => LetGo();     // the game has already dropped this listener

    private static void LetGo()
    {
        _me = null;
        _mySession = null;
        ShowPage(false);
        SaveSettings();
        _newKey = null;
        _raised = _reportDue = _mouseTaken = _pointing = false;
        _lift.Drop();
        _reach.Drop();
        Pad.Forget();
        Pointer.Held = false;
        _tapped = -1;
        ArmRaise.Stop();
        Hands.Forget();
        try     // the mouse is free by now, whatever happens here
        {
            Legend.Remove();
        }
        finally
        {
            try     // these two must not outlive the character
            {
                Projector.Remove();
            }
            finally
            {
                Emitter.Remove();
            }
        }
    }

    /// <summary>As the player looks, first or third person; up is the engineer's.</summary>
    private static Bearing? BearingTo(GridEntry entry)
    {
        if (_me is not { } me)
            return null;
        var camera = RenderEngineComponent.Instance.RenderContracts.GetSettings().CameraTransform;
        var ahead = camera.Orientation * new Keen.VRage.Library.Mathematics.Vector3(0, 0, -1);
        var up = me.Data.GetWorldTransform().Orientation * new Keen.VRage.Library.Mathematics.Vector3(0, 1, 0);
        return Bearing.From(entry.Antenna.At.From(new Spot(camera.Position.X, camera.Position.Y, camera.Position.Z)), new(ahead.X, ahead.Y, ahead.Z), new(up.X, up.Y, up.Z), _bearing);
    }

    private static PillView View(GridList? list)
    {
        var entry = list?.FindReachable(_selected);
        if (entry?.GridId != _bearingOf)
            (_bearing, _bearingOf) = (null, entry?.GridId ?? -1);
        _bearing = entry == null ? null : _details.Run<Bearing?>(() => BearingTo(entry), null);
        if (_alert is { } old && Stopwatch.GetElapsedTime(old.At) > AlertTime)
            _alert = null;
        var page = _page ? new SettingsView(_settings, KeyName(), _slide >= 0 ? _slide : OnPage.GridId, _heldBefore != null) : null;
        var of = (list, _selected, Pointer.First, Pad.Pressed, _bearing, _alert?.What, page, _pointing ? KnobUnder() : Knob.None);
        if (_view == null || of != _viewOf)
            (_viewOf, _view) = (of, PillView.From(list, of._selected, of.First, of._bearing) with { Pressed = of.Pressed, Alert = of.Item6, Settings = page, Knob = of.Item8 });
        return _view;
    }

    private static void FollowArm(Session client, bool pressed, GridList? list)
    {
        ReadTuning();
        float seconds = _seconds = Math.Min((float)Stopwatch.GetElapsedTime(_movedAt).TotalSeconds, 0.1f);
        _movedAt = Stopwatch.GetTimestamp();
        bool panel = RemotePanel.Target != null || _switch != null;

        var controlled = Character(client);
        if (controlled != null && !ReferenceEquals(controlled, _me))
        {
            ForgetWrist();
            _me = controlled;
            _mySession = client;
            client.OnBeforeEntityRemovedFromScene.Add(controlled, CharacterGoes);
        }
        if (_me is not { } me)
            return;
        bool alive = me.TryGet<CharacterLifeComponent>()?.IsAlive != false, seated = me.TryGet<SeatableComponent>()?.CurrentSeat != null;
        string? refusal = !alive ? "the engineer is dead" : seated ? "not in a seat" : controlled == null ? "the engineer is not controlled" : null;
        if (pressed && refusal != null)
        {
            Log.Write($"ARM stays down: {refusal}");
            Play(Cue.Refused);
        }
        string? held = _raised ? _hands.Run(() => Hands.Holding(client), null) : null;
        if (panel)
        {
            _handsFree = false;     // nothing can be chosen behind a panel, but the game may take the old tool in hand again by itself
            if (held != null)
                _hands.Run(() => Hands.EmptyAgain(client));
        }
        else if (held == null)
            _handsFree = true;
        else if (_handsFree || _hands.Run(() => Hands.Chosen(client), false))      // chosen while the old tool is still being put away
            refusal ??= "something was taken in hand: " + held;      // the arm makes room for it
        bool raise = refusal == null && _raised != pressed;
        if (raise != _raised)
        {
            _raised = _reportDue = raise;
            ShowPage(false);
            if (raise)
            {
                _handsFree = false;
                Pointer.Start(_selected >= 0 ? _selected : list?.Next(-1)?.GridId ?? -1);       // the nearest one, ready to open
                _selected = Pointer.GridId;
                Touch.Rests(_selected);
                _hands.Run(() => Hands.Empty(client));
                Pad.Forget();
            }
            else if (refusal == null)
                _hands.Run(() => Hands.TakeBack(client));
            else
                Hands.Forget();     // something else is in hand, or the engineer sits or is dead
            if (alive)
                Play(raise ? Cue.ArmUp : Cue.ArmDown);
            Log.Write(raise ? "ARM up" : $"ARM down{(refusal == null ? "" : ": " + refusal)}");
        }
        if (alive)
            _lift.Move(_raised, seconds, _tuning.RaiseSeconds);
        else
        {
            _lift.Drop();       // the body falls, nothing may hold its arms
            _reach.Drop();
        }
        _reach.Move(_raised && !panel && Projector.On, seconds, _tuning.RaiseSeconds);
        _swayed = _lift.Weight > 0 ? (_swayed + seconds) % _tuning.SwaySeconds : 0;
        var sway = ArmSway.Turn(_tuning, _swayed);
        ArmRaise.Set(me, _lift.Weight, Emitter.PlaceOn(me, _tuning), sway, _reach.Weight, Pad.Tip,
            Emitter.ThirdPerson ? new System.Numerics.Vector3(Pill.Width / 2, Pill.Height - Pill.Heights[_page ? WristSettings.Count : Math.Min(list?.Reachable.Count ?? 0, Pill.MaxRows)] / 2, 0) : null, _tuning);
        _emitter.Run(() => Emitter.Follow(me, controlled != null, seated, alive, _raised, _tuning));
        _hologram.Run(() =>
        {
            if (Emitter.Place(me, _tuning) is { } at)
                Projector.Follow(at.Root, at.Strip, at.Shoulder, at.Eyes, sway, _raised && !panel, _lift.Weight >= 1, Emitter.PlaceOn(me, _tuning), _tuning, View(list), seconds);
            else
                Projector.Remove();
        });
        if (_reportDue && _lift.Weight >= 1)
        {
            _reportDue = false;
            Log.Write($"REPORT hands: {_hands.Run(() => Hands.Holding(client), "unknown") ?? "empty"}");
            Report(client, me);
        }
    }

    private static Entity? Character(Session client)
    {
        CharacterComponent? character = null;
        client.Get<ClientPlayersSessionComponent>().LocalPlayerController?.TryGetTopControllableWithComponent(out character);
        return character != null && client.IsEntityInScene(character.Entity) ? character.Entity : null;      // the player may still hold one that is just leaving
    }

    /// <summary>A wrist.json next to the DLL is read again whenever it changes, so that the pose can be adjusted while the game runs.</summary>
    private static void ReadTuning()
    {
        if (Stopwatch.GetElapsedTime(_tuningReadAt).TotalSeconds < 1)
            return;
        _tuningReadAt = Stopwatch.GetTimestamp();
        try
        {
            string path = Path.Combine(Path.GetDirectoryName(typeof(Hooks).Assembly.Location) ?? "", "wrist.json");
            var from = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
            if (from == _tuningFrom)
                return;
            _tuningFrom = from;
            _made = from == default ? new WristTuning() : WristTuning.Parse(File.ReadAllText(path));
            _tuning = _settings.Apply(_made);
            Log.Write(from == default ? "TUNING back to the built-in values" : "TUNING read from wrist.json");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException)
        {
            Log.Write($"TUNING not usable, keeping the values before: {ex.Message}");
        }
    }

    private static void RequestOpen(Scan? scan)
    {
        bool asks = false;
        if (!_panel.On)
            Tell("Remote panel unavailable", _panel.OffReason ?? "the feature is off");
        else if (scan != null && _selected >= 0)
        {
            asks = true;
            Volatile.Write(ref _ask, new Ask(scan.Server, _selected, Switch: false));
        }
        Play(asks ? Cue.Open : Cue.Refused);
    }

    private static void FollowPanel(Session client, Scan? scan, bool accepted)
    {
        if (_switch is { } old && Stopwatch.GetElapsedTime(old.At) > SwitchTime)
            _switch = null;     // the present panel did not close in time; the grant is too old
        if (Interlocked.Exchange(ref _answer, null) is { } answer && answer.To.Server == Sessions.Server)
        {
            if (answer.Entry is not { } entry)
                Refuse("Connection refused", "the grid can no longer be reached");
            else if (answer.To.Switch)
            {
                if (RemotePanel.Screen(client) != null && RemotePanel.Close(client, $"to go on to grid id={entry.GridId}"))     // else the player closed it meanwhile
                    _switch = (entry, Stopwatch.GetTimestamp());
            }
            else if (!accepted)
                Log.Write("OPEN dropped: a menu opened meanwhile");
            else
                Open(client, entry);
        }

        var target = RemotePanel.Target;
        // First see what is on screen: the player may have another terminal by now, and that one is not GridLink's to close.
        if (RemotePanel.Tick(client) is { } happened)
        {
            if (happened.Text != null)
                Refuse("Remote panel", happened.Text);
            if (happened.Closed && _switch is { } next)
            {
                _switch = null;
                if (scan != null && scan.List.Recheck(next.Entry) == Refusal.None)
                    Open(client, next.Entry);
                else
                    Refuse("Connection refused", "the grid can no longer be reached");
            }
            else if (happened.Closed)
                Volatile.Write(ref _ended, new SessionEnd(target!, happened.AntennaGone, scan?.List));
        }
        else if (target != null && scan != null && scan.List.Recheck(target) is var now && now != Refusal.None)
        {
            if (RemotePanel.Close(client, Access.Text(now)))
            {
                _switch = null;
                PanelHeader.Lost();
            }
        }
        else if (PanelHeader.Asked() is var button && button == LinkButton.End)
            RemotePanel.Close(client, "ended by the player with the button");
        else if (button != LinkButton.None && target != null && scan?.List.Step(target.GridId, button == LinkButton.Next ? 1 : -1, round: true) is { } other && other.GridId != target.GridId)
            Volatile.Write(ref _ask, new Ask(scan.Server, other.GridId, Switch: true));
        if (RemotePanel.Target is { } open && scan?.List.FindReachable(open.GridId) is { } live && RemotePanel.Screen(client) is { } screen)
        {
            _header.Run(() => PanelHeader.Show(screen, live, scan.List));
            if (Signal.TurnedWeak(live.GridId, LinkView.From(live).State))
                Play(Cue.Weak);
        }
        else if (RemotePanel.Target == null)
            Signal.Forget();
        if (_ended != null && scan != null && _ended.Judge(scan.List) is { } notices)
        {
            Volatile.Write(ref _ended, null);
            if (notices.Count > 0 && notices[0].Title == SessionEnd.Lost)
            {
                PanelHeader.Lost();         // when the game was faster than GridLink
                Play(Cue.Lost);
            }
            if (notices.Count > 0)
                Tell(notices[0].Title, notices[0].Text);
        }
    }

    private static void Open(Session client, GridEntry entry)
    {
        Volatile.Write(ref _ended, null);
        Pointer.Start(entry.GridId);        // the finger is on it when the player comes back
        _selected = Pointer.GridId;
        Touch.Rests(_selected);
        Log.Write("OPEN granted: " + GridScan.Describe(entry));
        if (RemotePanel.Open(client, entry) is { } problem)
            Refuse("Could not open the control panel", problem);
    }

    private static void Report(Session client, Entity me)
    {
        var ids = client.GetEntitiesOfType<CubeGridComponent>().Select(g => GridHelper.GetGridId(g.Data)).ToHashSet();
        Log.Write($"REPORT client: {ids.Count} grids [{string.Join(", ", ids.Take(60))}]");
        if (Sessions.Server is { } server)
            Volatile.Write(ref _reportAsk, new ReportAsk(server, ids));
        foreach (var animator in me.Components.OfType<IRiggedAnimator>())
            foreach (string name in ArmBones)
            {
                string text = "missing";
                if (animator.Skeleton.TryGetBone(name) is { } bone)
                {
                    var pose = animator.GetPose();
                    var at = pose.GetAbsolute(bone.Index).Translation;
                    var turn = pose.GetRelative(bone.Index).Orientation;
                    text = FormattableString.Invariant($"at ({at.X:F3}, {at.Y:F3}, {at.Z:F3}) turn ({turn.X:F3}, {turn.Y:F3}, {turn.Z:F3}, {turn.W:F3})");
                }
                Log.Write($"REPORT arm: {animator.GetType().Name} {name} {text}");
            }
    }

    /// <summary>Client thread.</summary>
    private static void Play(Cue cue)
    {
        if (_client is { } client)
            _sounds.Run(() => Speaker.Play(client, cue, _tuning.SoundVolume));
    }

    private static void Refuse(string title, string content)
    {
        Tell(title, content);
        Play(Cue.Refused);
    }

    /// <summary>For a few seconds in the upper line of the hologram, and in the log. GridLink shows nothing anywhere else.</summary>
    private static void Tell(string title, string content)
    {
        Log.Write($"SAY {title} | {content}");
        _alert = (new Notice(title, content), Stopwatch.GetTimestamp());
    }
}
