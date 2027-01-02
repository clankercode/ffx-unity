#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.Setup
{
    [DefaultExecutionOrder(200)]
    public sealed class SetupFlow : MonoBehaviour
    {
        internal static SetupFlow? Instance { get; private set; }
        /// <summary>The welcome covers the screen (first run, loading, or the folder screens); the loading screen stays away.</summary>
        internal bool Covering => _active || _changing;
        private static readonly string[] Languages = { "Japanese", "English", "French", "German", "Italian", "Spanish", "Korean", "Chinese" };
        private GameHost _host = null!;
        private PanelSettings _settings = null!;
        private VisualElement? _safe;
        private VisualElement _root = null!, _card = null!;
        private Label _title = null!, _copy = null!, _status = null!;
        private ProgressBar _progress = null!;
        private ScrollView _body = null!;
        // Below the scrolling body: the screen's main action and its check, always in view.
        private VisualElement _footer = null!;
        private Material? _sea;
        private RenderTexture? _seaTexture;
        /// <summary>Lane B471: the sea as the horizon's background, for <see cref="LivePicture"/> (null: none).</summary>
        private void PutHorizon(Texture? texture) =>
            _horizon.style.backgroundImage = texture != null ? Background.FromRenderTexture((RenderTexture)texture) : new StyleBackground(StyleKeyword.None);
        private Texture2D? _seaStill;
        private VisualElement _horizon = null!, _horizonStill = null!;
        // the live sea's own clock (it starts where the still was taken) and the still's fade over it
        private double _seaStart = -1, _seaShown = -1;
        private float _stillOpacity = 1;
        private const float SeaFade = 0.3f;
        private SetupChoice? _saved;
        private SetupDiscovery.Candidate? _candidate;
        private IReadOnlyList<SetupDiscovery.Candidate> _candidates = Array.Empty<SetupDiscovery.Candidate>();
        private bool _selfTest, _badTest, _missingRuntimeTest, _bootErrorTest, _changing, _loading, _preferredInvalid;
        // --selftest-firstrun=shots --firstrun-shot-dir=DIR [--firstrun-browse=FOLDER]: walk the welcome's screens without choosing, saving a picture of each.
        private bool _shotsTest;
        private string? _shotDir;
        private bool _firstFrame, _active, _finished;
        private int _welcomeFrames, _steadyFrames = -1;
        private double _steadyFrom;
        private bool _uiWarmed;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _accept, _welcome, _testDeadline, _bootDeadline;
        private string _data = "", _cache = "", _documents = "";

        internal static void Begin(GameHost host)
        {
            if (Instance != null) return;
            var ui = new GameObject("First-run setup");
            ui.transform.SetParent(host.transform, false);
            ui.AddComponent<SetupFlow>().Initialize(host);
        }

        /// <summary>
        /// Settings › Game folder can always be cancelled while it is the change-folder modal, whatever
        /// <paramref name="hostError"/> says. An error used to hide Cancel and leave Esc unbound.
        /// </summary>
        internal static bool ChangeFolderCanCancel(bool changing, string hostError)
        {
            _ = hostError;
            return changing;
        }

        /// <summary>
        /// Shows the folder screens over the running game so the player can pick another copy for the next start
        /// (the PC menu's Game page calls this). Main thread only. It never stops or restarts the running game: the
        /// choice is saved to setup.json and used the next time FFX Unity starts. Does nothing before the game has
        /// started or while the welcome is already showing.
        /// </summary>
        public static void RequestChangeFolder()
        {
            if (GameHost.Instance is not { Started: true } host) return;
            if (Instance == null) Begin(host);
            var flow = Instance!;
            if (flow._active) return;
            flow._changing = true;
            flow.Show();
            flow.Picker("Choose the game folder to use next time FFX Unity starts.");
        }

        private void Initialize(GameHost host)
        {
            Instance = this;
            _host = host;
            (_data, _cache, _documents) = (Paths.Data, Paths.Classic, Paths.Documents);
            _missingRuntimeTest = GameSettings.Arg("selftest-firstrun") == "missing-runtime";
            _bootErrorTest = GameSettings.Arg("selftest-firstrun") == "boot-error";
            _selfTest = GameSettings.Flag("selftest-firstrun") || _missingRuntimeTest || _bootErrorTest || GameSettings.Arg("selftest-firstrun") == "bad";
            _badTest = GameSettings.Arg("selftest-firstrun") == "bad";
            _shotsTest = GameSettings.Arg("selftest-firstrun") == "shots";
            _shotDir = GameSettings.Arg("firstrun-shot-dir");
            _selfTest |= _shotsTest;
            _testDeadline = Time.realtimeSinceStartupAsDouble + 100;
            if (_selfTest && !IsolatedTestData(_data))
            {
                Debug.LogError("FFXU first-run selftest requires an explicit --data-dir under .scratch, outside the default player data.");
                FinishTest(false);
                return;
            }
            if (host.Started) { BuildPanel(); return; }
            _active = true;
            _host.Capture(this, true);
            _seaStill = Resources.Load<Texture2D>(SetupSea.StillFor(UnityEngine.Screen.width / (float)Math.Max(1, UnityEngine.Screen.height)));
            // The still is drawn by IMGUI until the panel exists; an OnGUI left enabled afterwards runs every frame.
            if (_seaStill != null) gameObject.AddComponent<SeaStill>().Texture = _seaStill;
        }

        private void BuildPanel()
        {
            if (GetComponent<SeaStill>() is { } still) Destroy(still);
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = SafeArea.Reference(UnityEngine.Screen.width, UnityEngine.Screen.height);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            _settings.sortingOrder = PanelSortOrder.SetupFlow;
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            FfxuKeys.WatchTextFocus(doc);
            _root = doc.rootVisualElement;
            _root.style.flexGrow = 1;
            _root.pickingMode = PickingMode.Ignore;
            if (Resources.Load<StyleSheet>("ffxu") is { } theme) _root.styleSheets.Add(theme);
            if (Resources.Load<StyleSheet>("ffxu-setup") is { } setup) _root.styleSheets.Add(setup);
            var font = Resources.Load<Font>("Lato-Regular");
            if (font != null) _root.style.unityFont = font;
            _root.AddToClassList("setup-root");
            _horizon = new VisualElement { pickingMode = PickingMode.Ignore };
            _horizon.AddToClassList("setup-horizon"); _root.Add(_horizon); Ui.Show(_horizon, false);
            // the still over the live sea until the sea has drawn, then faded out (SeaFade)
            _horizonStill = new VisualElement { pickingMode = PickingMode.Ignore };
            _horizonStill.AddToClassList("setup-horizon-still"); _horizon.Add(_horizonStill);
            // lane B11 / B84: the card lays out in the menu safe area; the sea fills the window
            SafeArea.SetLayout((UiLayout)UserSettings.Effective().UiLayout);
            var safe = _safe = SafeArea.Create(_root, SafeAreaRole.Menu); safe.AddToClassList("setup-safe");
            _card = new VisualElement(); _card.AddToClassList("setup-frame"); safe.Add(_card);
            var brand = new Label("FFX|Unity") { pickingMode = PickingMode.Ignore };
            brand.AddToClassList("setup-brand"); _card.Add(brand);
            _title = Label(_card, "setup-title");
            _copy = Label(_card, "setup-copy");
            _body = new ScrollView(ScrollViewMode.Vertical); _body.AddToClassList("setup-body"); _card.Add(_body);
            // Keyboard and pad focus scrolls the focused control into view.
            _body.RegisterCallback<FocusInEvent>(e => { if (e.target is VisualElement focused && focused != _body) _body.ScrollToIfChild(focused); });
            _footer = new VisualElement(); _footer.AddToClassList("setup-footer"); _card.Add(_footer);
            _status = Label(_card, "setup-status");
            _progress = new ProgressBar(); _card.Add(_progress);
            // Esc, or the pad's East button, goes back a screen (UI Toolkit sends both as a navigation cancel).
            _root.RegisterCallback<NavigationCancelEvent>(e => { if (_back is { } back && !_loading) { back(); e.StopPropagation(); } });
            Ui.Show(_card, false);
        }

        private static bool IsolatedTestData(string data)
        {
            var explicitData = GameSettings.Arg("data-dir");
            if (string.IsNullOrWhiteSpace(explicitData)) return false;
            var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string Trim(string p) => Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var path = Trim(data);
            var defaultPath = Trim(Application.persistentDataPath);
            if (path.Equals(defaultPath, comparison) || path.StartsWith(defaultPath + Path.DirectorySeparatorChar, comparison)) return false;
            var parts = path.Split(Path.DirectorySeparatorChar);
            var scratch = Array.IndexOf(parts, ".scratch");
            if (scratch < 0 || scratch == parts.Length - 1) return false;
            for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            return true;
        }

        private static Label Label(VisualElement parent, string style, string text = "")
        {
            var label = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList(style); parent.Add(label); return label;
        }

        /// <summary>The sea still before the setup panel is built (then removed, so no OnGUI runs per frame).</summary>
        private sealed class SeaStill : MonoBehaviour
        {
            internal Texture2D? Texture;
            private void OnGUI()
            {
                if (Texture == null || Event.current.type != EventType.Repaint) return;
                // cropped to the window's aspect, as the panel shows it (never stretched)
                var crop = SetupSea.Crop(Texture.width / (float)Texture.height, UnityEngine.Screen.width / (float)Math.Max(1, UnityEngine.Screen.height));
                GUI.DrawTextureWithTexCoords(new Rect(0, 0, UnityEngine.Screen.width, UnityEngine.Screen.height), Texture, crop);
            }
        }

        private void Show()
        {
            _active = true;
            var shader = Resources.Load<Shader>("SetupSea");
            if (shader != null && _sea == null) _sea = new Material(shader);
            Ui.Show(_horizon, true);
            Ui.Show(_card, true);
            _host.Capture(this, true);
        }

        /// <summary><c>--no-setup-sea</c> (timing only): the still stays and the live sea is not drawn.</summary>
        private static readonly bool NoLiveSea = GameSettings.Flag("no-setup-sea");

        private void DrawSea()
        {
            if (NoLiveSea) return;
            if (!_active || _sea == null || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            float aspect = UnityEngine.Screen.width / (float)Math.Max(1, UnityEngine.Screen.height);
            // Low-frequency scenery at the stills' height, full-resolution UI; the texture has the window's aspect.
            int width = Mathf.Clamp(Mathf.RoundToInt(SetupSea.Height * aspect), 160, 2048);
            if (_seaTexture == null || _seaTexture.width != width)
            {
                if (_seaTexture != null) Destroy(_seaTexture);
                _seaTexture = new RenderTexture(width, SetupSea.Height, 0, RenderTextureFormat.ARGB32) { name = "FFXU setup sea", wrapMode = TextureWrapMode.Clamp };
                LivePicture.Show(_horizon, _seaTexture, PutHorizon); // lane B471: through the one door
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (_seaStart < 0) _seaStart = now;
            SetupSea.Draw(_sea, _seaTexture, aspect, (float)(now - _seaStart));
            // the still stays over the sea for its first frame, then fades out
            if (_seaShown < 0) { _seaShown = now; return; }
            if (_stillOpacity <= 0) return;
            _stillOpacity = Mathf.Clamp01(1 - (float)(now - _seaShown) / SeaFade);
            _horizonStill.style.opacity = _stillOpacity;
            if (_stillOpacity <= 0) Ui.Show(_horizonStill, false);
        }

        private void Hide()
        {
            _active = false;
            _card?.panel?.focusController?.focusedElement?.Blur();
            _body?.Clear();
            Ui.Show(_horizon, false);
            Ui.Show(_card, false);
            _host.Capture(this, false);
        }

        private void Screen(string title, string copy, string status = "")
        {
            _title.text = title; _copy.text = copy; _status.text = status;
            _back = null;
            _body.Clear(); _body.scrollOffset = Vector2.zero; _footer.Clear();
            Ui.Show(_progress, false);
        }

        private Button Button(string text, Action action, bool primary = false, bool footer = false)
        {
            var button = new Button(action) { text = text, enableRichText = false };
            button.AddToClassList("setup-button");
            if (primary) button.AddToClassList("setup-primary");
            (footer ? _footer : _body).Add(button);
            return button;
        }

        private async void Discover()
        {
            Screen("Welcome.", "Use your Steam copy of FINAL FANTASY X to begin.", "Looking for the game on this computer…");
            try
            {
                var arg = GameSettings.Arg("game-dir");
                var env = Environment.GetEnvironmentVariable("FFX_GAME_DIR");
                var result = await Task.Run(() => {
                    var choice = SetupChoice.Load(_data);
                    return (choice, SetupDiscovery.Search(arg, env, choice?.gameDirectory));
                });
                if (this == null) return;
                _saved = result.choice;
                _candidates = result.Item2.Candidates;
                _libraries = result.Item2.Libraries;
                Ui.Show(_card, true);
                _card.style.opacity = 0;
                _card.schedule.Execute(() => _card.style.opacity = 1).StartingIn(1);
                _candidate = _candidates.FirstOrDefault();
                _preferredInvalid = _candidate?.Missing != null;
                if (_candidate == null) { Picker("Steam did not report an installation of the game."); return; }
                if (_candidate.Missing is { } missing) { Picker($"{missing} is missing from the {SourceName(_candidate.Source).ToLowerInvariant()} folder.", _candidate.Path); return; }
                // A returning start (setup.json names this folder) skips the welcome. Self-tests take it too, so a
                // second run on the same data folder exercises it.
                bool returning = _saved?.gameDirectory == _candidate.Path && !_badTest && !_missingRuntimeTest && !_shotsTest;
                if (returning) { Debug.Log("FFXU setup: returning player; loading the saved folder"); Validate(_candidate.Path, true); return; }
                Found();
                if (_shotsTest) StartCoroutine(Shots(_candidate.Path));
                else if (_selfTest) Validate(_candidate.Path);
            }
            catch (Exception e) { if (this != null) Failed(e.Message); }
        }

        /// <summary>"Game found": every copy that checks out, the first focused, and a way to choose another.</summary>
        private void Found()
        {
            var first = _candidates.FirstOrDefault(c => c.Missing == null);
            if (first == null) { Picker("Steam did not report an installation of the game."); return; }
            int copies = _candidates.Count(copy => copy.Missing == null);
            Screen("Game found.", copies == 1 ? (first.Source == "Steam" ? "Found your copy in Steam." : "Found your copy of the game.")
                : "Pick the copy you want to use.");
            Debug.Log("FFXU setup: found");
            foreach (var candidate in _candidates)
            {
                if (candidate.Missing != null) continue;
                var choice = FolderRow(_body, candidate.Path, SourceName(candidate.Source), copies == 1 ? "Continue" : "Use this copy",
                    () => Validate(candidate.Path), candidate == first);
                if (candidate == first) choice.schedule.Execute(choice.Focus);
            }
            Button("Choose another folder", () => Picker("Choose the folder that contains FFX.exe.", first.Path));
            _back = null;
        }

        /// <summary>Where Esc (or the pad's B / East) goes from the screen shown, if anywhere.</summary>
        private Action? _back;

        private static string SourceName(string source) => source switch
        {
            "Saved choice" => "Chosen last time",
            _ => source,
        };

        /// <summary>
        /// A focusable row for one game folder: a source line, the full path wrapped at folder boundaries (never
        /// clipped), and an action. The whole row is the button.
        /// </summary>
        private Button FolderRow(VisualElement parent, string path, string source, string action, Action onUse, bool primary = false)
        {
            var row = new Button(onUse) { text = "", enableRichText = false };
            row.AddToClassList("setup-button");
            row.AddToClassList("setup-folder-row");
            if (primary) row.AddToClassList("setup-primary");
            var head = new VisualElement { pickingMode = PickingMode.Ignore }; head.AddToClassList("setup-folder-head"); row.Add(head);
            Label(head, "setup-folder-source", source);
            Label(head, "setup-folder-action", action);
            Label(row, "setup-folder-path", SetupBrowser.Wrappable(path));
            parent.Add(row);
            return row;
        }

        private int _folderVersion;
        private IReadOnlyList<string> _libraries = Array.Empty<string>();

        /// <summary>
        /// "Find your game": what was found first (each copy, each Steam library), then the folder browser with its
        /// breadcrumbs, quick places, typed path with completion, subfolder list and live check of the folder in view.
        /// </summary>
        private async void Picker(string reason, string? path = null)
        {
            ++_folderVersion;
            _loading = false;
            bool prompt = reason.StartsWith("Choose ", StringComparison.Ordinal) && !_changing;
            Screen("Find your game.", "Choose the folder with FFX.exe. In Steam: Properties → Installed Files → Browse.", prompt ? "" : reason);
            Debug.Log("FFXU setup: picker " + reason);
            // Automated runs browse only their own data folder, never the machine owner's home.
            string home = SetupDiscovery.AutomatedRun(Environment.GetCommandLineArgs()) ? _data
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string current = SetupBrowser.Full(path ?? "") ?? (home.Length > 0 ? home : _data);
            var links = new VisualElement(); _body.Add(links);
            Label(_body, "setup-section", "Browse");
            var crumbs = new VisualElement(); crumbs.AddToClassList("setup-crumbs"); _body.Add(crumbs);
            var entry = new TextField("Folder") { value = current, isDelayed = false };
            entry.AddToClassList("setup-path"); _body.Add(entry);
            var completions = new VisualElement(); completions.AddToClassList("setup-completions"); _body.Add(completions);
            var verdict = new VisualElement(); verdict.AddToClassList("setup-verdict"); _footer.Add(verdict);
            var badge = new VisualElement { pickingMode = PickingMode.Ignore }; badge.AddToClassList("setup-badge"); verdict.Add(badge);
            var verdictText = Label(verdict, "setup-verdict-text");
            var use = new Button(() => { if (_inView is { } folder) Validate(folder); }) { enableRichText = false };
            use.AddToClassList("setup-button"); use.AddToClassList("setup-primary"); use.AddToClassList("setup-use");
            var useName = Label(use, "setup-use-name");
            var usePath = Label(use, "setup-use-path");
            _footer.Add(use);
            var places = new VisualElement(); places.AddToClassList("setup-places"); _body.Add(places);
            var folders = new VisualElement(); folders.AddToClassList("setup-folders"); _body.Add(folders);
            if (SetupFolderDialog.Available) Button("Open system folder picker", async () => {
                try { if (await SetupFolderDialog.Pick() is { } selected && entry.panel != null) Open(selected); }
                catch (Exception) { if (entry.panel != null) _status.text = "The system picker was unavailable. Browse here or paste the folder."; }
            });
            // What was found comes first: each copy that checks out, then every Steam library (even one without a copy).
            Button? firstLink = null;
            var found = _candidates.Where(c => c.Missing == null).ToArray();
            if (found.Length > 0 || _libraries.Count > 0)
            {
                Label(links, "setup-section", "Found on this computer");
                foreach (var candidate in found)
                    firstLink ??= FolderRow(links, candidate.Path, SourceName(candidate.Source), "Use this copy", () => Validate(candidate.Path));
                foreach (var library in _libraries)
                    firstLink ??= FolderRow(links, library, "Steam library", "Browse", () => Open(library));
            }
            // Settings › Game folder is modal over the running game. Cancel and Esc must leave it even when the
            // host is already showing an error (UI-11); that error used to hide the only way back.
            bool canCancel = ChangeFolderCanCancel(_changing, _host.Error);
            if (canCancel)
            {
                var cancel = new Button(() => { _changing = false; Hide(); }) { text = "Cancel", enableRichText = false };
                cancel.AddToClassList("setup-button"); links.Add(cancel);
            }
            _back = canCancel ? () => { _changing = false; Hide(); }
                : found.Length > 0 ? Found : (Action?)null;
            _inView = null;
            ShowUse(null, null);
            foreach (var (label, place) in SetupBrowser.Places(home).Concat(_libraries.Select(l => ("Steam library", l))))
            {
                var button = new Button(() => Open(place)) { text = label == place ? place : label, enableRichText = false };
                button.AddToClassList("setup-place"); places.Add(button);
            }
            entry.RegisterValueChangedCallback(e => { if (!_opening) List(e.newValue, true); });
            entry.RegisterCallback<KeyDownEvent>(e => {
                if (e.keyCode is KeyCode.Return or KeyCode.KeypadEnter)
                {
                    if (_inView != null && SetupBrowser.Full(entry.value) == _inView && use.enabledSelf) Validate(_inView);
                    else Open(entry.value);
                    e.StopPropagation();
                }
                else if (e.keyCode == KeyCode.Tab && completions.childCount > 0 && completions[0] is Button first && !e.shiftKey)
                { first.Focus(); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
            Open(current);
            (firstLink ?? (VisualElement)entry).schedule.Execute(() => (firstLink ?? (VisualElement)entry).Focus());
            if (_badTest || _missingRuntimeTest)
            {
                await Task.Yield();
                FinishTest((_missingRuntimeTest ? reason.Contains("msvcr110.dll") && reason.Contains("Verify integrity") : _preferredInvalid && reason.Contains("FFX")) && !use.enabledSelf && !_host.Started);
            }

            void Open(string folder) { _opening = true; entry.value = SetupBrowser.Full(folder) ?? folder; _opening = false; List(entry.value, false); }

            void ShowUse(string? folder, string? missing)
            {
                bool ok = folder != null && missing == null;
                use.SetEnabled(ok);
                useName.text = folder == null ? "Use this folder" : $"Use ‘{SetupBrowser.Name(folder)}’";
                usePath.text = folder == null ? "" : SetupBrowser.Wrappable(folder);
                Ui.Show(usePath, folder != null);
                verdict.EnableInClassList("setup-verdict-ok", ok);
                verdictText.text = folder == null ? "Checking…" : ok ? "This folder has FFX.exe and data/FFX_Data.vbf."
                    : $"{missing} is missing here.";
            }

            async void List(string typed, bool typing)
            {
                int version = ++_folderVersion;
                _inView = null;
                use.SetEnabled(false);
                verdictText.text = "Checking…";
                verdict.RemoveFromClassList("setup-verdict-ok");
                try
                {
                    var result = await Task.Run(() => {
                        var full = SetupBrowser.Full(typed);
                        var view = full == null ? null : SetupBrowser.Inspect(full);
                        var complete = typing ? SetupBrowser.Complete(typed) : Array.Empty<string>();
                        return (view, complete);
                    });
                    if (this == null || version != _folderVersion || entry.panel == null) return;
                    completions.Clear();
                    foreach (var suggestion in result.complete)
                    {
                        var button = new Button(() => Open(suggestion)) { text = SetupBrowser.Name(suggestion), enableRichText = false };
                        button.AddToClassList("setup-completion"); completions.Add(button);
                    }
                    if (result.view is not { Exists: true } view)
                    {
                        verdictText.text = typed.Trim().Length == 0 ? "Type or paste a folder." : "This folder does not exist.";
                        useName.text = "Use this folder"; Ui.Show(usePath, false);
                        if (!typing) { crumbs.Clear(); folders.Clear(); }
                        return;
                    }
                    _inView = view.Path;
                    ShowUse(view.Path, view.Missing);
                    _status.text = view.Missing == null || prompt ? "" : reason;
                    crumbs.Clear();
                    // Root, "…" for the folders between, and the last three: one or two lines even for deep paths.
                    var parts = SetupBrowser.Crumbs(view.Path);
                    for (int i = 0; i < parts.Count; i++)
                    {
                        if (parts.Count > 5 && i > 0 && i < parts.Count - 3)
                        {
                            if (i != 1) continue;
                            var hidden = parts[parts.Count - 4].Path;
                            Label(crumbs, "setup-crumb-gap", "›");
                            var more = new Button(() => Open(hidden)) { text = "…", enableRichText = false };
                            more.AddToClassList("setup-crumb"); crumbs.Add(more);
                            continue;
                        }
                        var (label, target) = parts[i];
                        if (i > 0) Label(crumbs, "setup-crumb-gap", "›");
                        var crumb = new Button(() => Open(target)) { text = label, enableRichText = false };
                        crumb.AddToClassList("setup-crumb");
                        if (i == parts.Count - 1) crumb.AddToClassList("setup-crumb-current");
                        crumbs.Add(crumb);
                    }
                    folders.Clear();
                    if (Directory.GetParent(view.Path) is { } parent)
                    {
                        var up = new Button(() => Open(parent.FullName)) { text = "↑  Up to " + SetupBrowser.Name(parent.FullName), enableRichText = false };
                        up.AddToClassList("setup-folder"); folders.Add(up);
                    }
                    foreach (var name in view.Subfolders)
                    {
                        var child = Path.Combine(view.Path, name);
                        var button = new Button(() => Open(child)) { text = name, enableRichText = false };
                        button.AddToClassList("setup-folder"); folders.Add(button);
                    }
                    if (view.Truncated) Label(folders, "setup-detail", $"Showing the first {SetupBrowser.MaxFolders} folders. Type a name to narrow it.");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    if (this != null && version == _folderVersion && entry.panel != null) verdictText.text = "This folder cannot be opened.";
                }
            }
        }
        private string? _inView;
        private bool _opening;

        private async void Validate(string path, bool returning = false)
        {
            ++_folderVersion;
            Screen(returning ? "Loading your game." : "Checking your game.", "Checking that FFX Unity can open this installation.", "Opening the game archive…");
            string game;
            try
            {
                game = Path.GetFullPath(path.Trim());
                var progress = new SetupWorkProgress();
                var check = await Wait(Task.Run(() => FfxGame.CheckInstallation(game, _cache, progress.Report)), progress);
                if (this == null) return;
                string error = FirstError(check);
                if (error.Length > 0) { Picker(error, game); return; }
                Debug.Log("FFXU setup: check passed");
                // Lane B166 (B156 follow-up): stale or missing rig maps only cost replacement models their sockets
                // until each map is rewritten, so this is a notice with the rebuild command, never a refusal.
                if (!check.rigMapsOk && check.rigMaps.Length > 0) Debug.LogWarning("FFXU setup: " + check.rigMaps);
                // A returning start keeps the language the game's settings now hold (the player may have changed it
                // in the game's own options since): it writes no language.
                if (returning) { Launch(game, null, _saved!.language, false, null, check.cacheFormat); return; }
                string? saves = _changing ? null : await Task.Run(SetupSaves.Find);
                if (this != null) Options(game, saves, check);
            }
            catch (Exception e) { if (this != null) Failed("The game check could not finish. " + e.Message); }
        }

        private const double GiB = 1024d * 1024 * 1024;
        private static string Size(double bytes) => bytes >= GiB ? $"{bytes / GiB:N1} GiB" : $"{bytes / (1024d * 1024):N0} MiB";

        private static string FirstError(FfxGame.SetupCheck check)
        {
            foreach (string message in new[] { check.archiveError, check.executableError, check.startupError, check.cacheError })
                if (!string.IsNullOrEmpty(message)) return message;
            return check.onDemand ? ""
                : $"Not enough free space for the cache: {Size(check.onDemandBytes)} needed, {Size(check.availableBytes)} free on {check.cacheVolume}.";
        }

        private string SourceOf(string game) =>
            _candidates.FirstOrDefault(c => string.Equals(c.Path, game, StringComparison.Ordinal)) is { } found ? SourceName(found.Source) : "Chosen by you";

        private void Options(string game, string? saves, FfxGame.SetupCheck check)
        {
            if (_changing)
            {
                Screen("Use this copy next time?", "Your current game keeps running. The new folder is used the next time FFX Unity starts.");
                FolderRow(_body, game, SourceOf(game), "Change", () => Picker("Choose a different copy of the game.", game));
                Button("Save folder choice", async () => {
                    try {
                        var previous = await Task.Run(() => SetupChoice.Load(_data));
                        await Task.Run(() => new SetupChoice { gameDirectory = game, language = previous?.language ?? "en", cacheFormat = check.cacheFormat }.Save(_data));
                        if (this == null) return;
                        Screen("Game folder saved.", "It is used the next time you start FFX Unity.");
                        Button("OK", () => { _changing = false; if (_host.Error.Length == 0 && _host.Started) Hide(); else Screen("Welcome back.", "Close and reopen FFX Unity to start with your new folder."); }, true).Focus();
                    }
                    catch (Exception e) { Failed(e.Message); }
                }, true, footer: true).Focus();
                Button("Cancel", () => { _changing = false; Hide(); }, footer: true);
                _back = () => { _changing = false; Hide(); };
                return;
            }
            Screen("Prepare the game.", "FFX Unity builds its own copies of the game's models, textures and sounds from your install. It never changes the install.");
            Label(_body, "setup-section", "Game folder");
            var folderRow = FolderRow(_body, game, SourceOf(game), "Change", () => Picker("Choose a different copy of the game.", game));

            Label(_body, "setup-section", "Prepare");
            string fullNeed = Size(check.fullBytes), free = Size(check.availableBytes);
            var mode = new RadioButtonGroup(null, new List<string> {
                $"As needed: a fast start, about {Size(check.onDemandBytes)} now",
                check.full ? $"Everything now: up to {fullNeed}, about 5 minutes"
                    : $"Everything now: needs {fullNeed}, only {free} free",
            }) { value = 0 };
            mode.AddToClassList("setup-modes");
            _body.Add(mode);
            if (!check.full)
                mode.schedule.Execute(() => { if (mode.Query<RadioButton>().ToList() is { Count: 2 } radios) radios[1].SetEnabled(false); });
            Label(_body, "setup-detail", $"Free space for FFX Unity's cache: {free}.");

            Label(_body, "setup-section", "Language");
            int lang = Array.IndexOf(GameSettings.GameLanguages, GameSettings.Arg("language") ?? _saved?.language ?? "en");
            if (lang < 0) lang = 1;
            var language = new DropdownField("Text and voices", Languages.ToList(), lang); _body.Add(language);
            language.AddToClassList("setup-field");
            Toggle? import = null;
            if (saves != null)
            {
                import = new Toggle("Copy my Steam saves into FFX Unity (your Steam saves are not changed)");
                import.AddToClassList("setup-field"); _body.Add(import);
            }
            _back = () => Picker("Choose a different copy of the game.", game);
            var start = Button("Start game", Start, true, footer: true);
            start.AddToClassList("setup-start");
            start.Focus();
            if (_selfTest && !_shotsTest) Start();
            void Start() => Launch(game, GameSettings.GameLanguages[language.index], GameSettings.GameLanguages[language.index],
                check.full && mode.value == 1, import?.value == true ? saves : null, check.cacheFormat);
        }

        /// <param name="writeLanguage">The language to write into the game's settings (the player's choice), or null to keep them.</param>
        private async void Launch(string game, string? writeLanguage, string language, bool full, string? saves, int format)
        {
            if (_loading) return;
            _loading = true;
            _accept = Time.realtimeSinceStartupAsDouble;
            Screen("Preparing your game.", "The original game files stay where they are.", "Opening the classic library…");
            Debug.Log("FFXU setup: choices accepted; loading");
            try
            {
                await Task.Yield(); // Render the named step before work starts.
                Shot(writeLanguage == null ? "8-returning-loading" : "7-loading");
                Ui.BuildDeferred(language);
                var setupWork = new SetupWorkProgress();
                var load = Task.Run(() => {
                    var openError = FfxGame.OpenClassicForSetup(game, _cache);
                    if (openError.Length > 0) throw new IOException(openError);
                    if (full) FfxGame.ImportClassicForSetup(game, _cache, setupWork.Report);
                    if (writeLanguage != null && GameSettings.SetGameLanguage(_documents, writeLanguage) is { } error) throw new IOException(error);
                    if (saves != null) SetupSaves.Copy(saves, _documents);
                    new SetupChoice { gameDirectory = game, language = language, cacheFormat = format }.Save(_data);
                });
                await Wait(load, setupWork);
                if (this == null) return;
                _status.text = "Starting the game…";
                await Task.Yield();
                if (this == null) return;
                _bootDeadline = Time.realtimeSinceStartupAsDouble + 45;
                // Exercise the real late-start failure path: simulate the validated folder vanishing.
                var launchDirectory = _bootErrorTest ? Path.Combine(game, ".ffxu-selftest-unavailable") : game;
                if (!_host.StartPrepared(launchDirectory)) { Failed(_host.Error, false); return; }
            }
            catch (Exception e) { if (this != null) Failed("The game could not be prepared. " + e.Message); }
        }

        private async Task<T> Wait<T>(Task<T> operation, SetupWorkProgress progress) { await Wait((Task)operation, progress); return await operation; }
        private async Task Wait(Task operation, SetupWorkProgress progress)
        {
            uint lastStage = 0;
            double stageStart = _clock.Elapsed.TotalSeconds;
            while (!operation.IsCompleted)
            {
                await Task.Yield();
                if (this == null) break;
                var (stage, done, total) = progress.Get();
                if (stage == 0) continue;
                if (stage != lastStage) { lastStage = stage; stageStart = _clock.Elapsed.TotalSeconds; }
                string name = stage switch { 1 => "Opening the game archive", 2 => "Checking the game executable", 3 => "Checking disk space", _ => "Importing game assets" };
                Ui.Show(_progress, total > 0);
                if (total > 0)
                {
                    var eta = done == 0 ? 0 : (_clock.Elapsed.TotalSeconds - stageStart) * (total - Math.Min(done, total)) / done;
                    string count = stage == 2 ? $"{done / 1048576d:N1} / {total / 1048576d:N1} MiB" : $"{done:N0} / {total:N0} files";
                    _progress.value = (float)(Math.Min(done, total) * 100d / total);
                    _progress.title = eta > 1 ? $"{count} · about {eta:N0}s left" : count;
                }
                _status.text = name + "…";
            }
            await operation;
        }

        private void Failed(string error, bool allowRetry = true)
        {
            if (_selfTest && !_bootErrorTest) { Debug.LogError("FFXU setup: " + error); FinishTest(false); return; }
            _loading = false;
            Ui.Show(_card, true);
            _card.style.opacity = 1;
            // lane B266 review: the boot-error self-test can stand a long native caller chain in for the real error
            if (_bootErrorTest && GameSettings.Flag("firstrun-boot-error-chain")) error = GameStoppedSelfTest.LongChainReason();
            // lane B266: the copy line is short (a native error can carry a whole caller chain); the full error scrolls in
            // the body, and the buttons sit in the footer, which never shrinks, so they stay whole at any window shape
            string full = (error ?? "").Trim();
            // only a native error with a caller chain is cut; plain setup errors stay whole in the copy line
            string shortError = full.Contains(" called from ") || full.Contains(" <- ") ? GameStoppedRules.ShortReason(full) : full;
            Screen("Welcome back.", allowRetry ? shortError : "The game did not start. " + shortError + " Choose a folder and restart FFX Unity to try again.");
            if (shortError != full) Label(_body, "setup-detail", full);
            var choose = Button("Choose game folder", () => {
                if (!allowRetry) _changing = true; // The pinned core installs process-global state once.
                Picker(allowRetry ? "Choose a Steam copy of the game." : "Choose a copy to use the next time FFX Unity starts.", _candidate?.Path);
            }, true, footer: true);
            // lane B266 review: keyboard and pad reach the action at once (as on the other setup screens). The footer was
            // hidden while loading (LateUpdate shows it only later) and a hidden element takes no focus: show it now and
            // try for a few ticks, until the button has laid out; never after it took the focus once.
            Ui.Show(_footer, true);
            int tries = 0;
            choose.schedule.Execute(() => { tries++; choose.Focus(); }).Every(50)
                .Until(() => tries >= 10 || choose.panel == null || choose.panel.focusController?.focusedElement == choose);
            if (ChangeFolderCanCancel(_changing, _host.Error))
            {
                Button("Cancel", () => { _changing = false; Hide(); }, footer: true);
                _back = () => { _changing = false; Hide(); };
            }
            Debug.Log("FFXU setup: returned to welcome: " + error);
            if (_bootErrorTest) StartCoroutine(BootErrorCheck(!allowRetry, choose));
        }

        /// <summary>
        /// The boot-error self-test's verdict (lane B266 review), after the screen has laid out: the footer button is the
        /// one asked for, focused, and wholly inside the card, which is inside the window; with
        /// <c>--firstrun-boot-error-chain</c> the copy line is short and the full chain is in the body. A picture goes to
        /// <c>--firstrun-shot-dir</c> when given.
        /// </summary>
        private System.Collections.IEnumerator BootErrorCheck(bool noRetry, Button choose)
        {
            yield return Settle();
            var problems = new List<string>();
            if (!noRetry) problems.Add("the failure offered a retry");
            if (_footer.Q<Button>() != choose || choose.text != "Choose game folder") problems.Add("no Choose game folder button");
            if (choose.panel?.focusController?.focusedElement != choose) problems.Add("Choose game folder is not focused");
            Rect root = _root.worldBound, card = _card.worldBound, button = choose.worldBound;
            bool Inside(Rect outer, Rect inner) => inner.width > 0 && inner.height > 0 && inner.xMin >= outer.xMin - 0.5f
                && inner.yMin >= outer.yMin - 0.5f && inner.xMax <= outer.xMax + 0.5f && inner.yMax <= outer.yMax + 0.5f;
            if (!Inside(root, card)) problems.Add($"card {card} runs off the window {root}");
            if (!Inside(card, button)) problems.Add($"button {button} is not wholly inside the card {card}");
            if (GameSettings.Flag("firstrun-boot-error-chain"))
            {
                if (_copy.text.Contains(" <- ")) problems.Add("the copy line holds the caller chain");
                if (_body.Q<Label>(className: "setup-detail") is not { } detail || !detail.text.Contains(" <- "))
                    problems.Add("the body does not hold the full error");
            }
            Shot("boot-error");
            Debug.Log("FFXU setup: boot-error check: " + (problems.Count == 0 ? "ok" : string.Join("; ", problems)));
            FinishTest(problems.Count == 0);
        }

        private void LateUpdate()
        {
            if (_finished) return;
            DrawSea();
            if (_root != null)
            {
                // lane B11: a portrait window gets the taller UI reference and the card centred (no room beside it)
                var reference = SafeArea.Reference(UnityEngine.Screen.width, UnityEngine.Screen.height);
                if (_settings.referenceResolution != reference) _settings.referenceResolution = reference;
                _safe?.EnableInClassList("setup-safe-portrait", UnityEngine.Screen.height > UnityEngine.Screen.width);
                // Only a screen with a footer action shows the footer rule; an empty body takes no room.
                Ui.Show(_footer, _footer.childCount > 0);
                _body.EnableInClassList("setup-body-filled", _body.contentContainer.childCount > 0);
            }
            if (_active && !_firstFrame)
            {
                _firstFrame = true; _welcome = Time.realtimeSinceStartupAsDouble;
                Debug.Log($"FFXU setup: welcome first frame at {_welcome:F3}s");
            }
            else if (_active && !_uiWarmed && !_changing)
            {
                _uiWarmed = true;
                BuildPanel();
                Show();
                if (_seaStill != null) _horizonStill.style.backgroundImage = Background.FromTexture2D(_seaStill);
                if (_selfTest && GameSettings.Flag("firstrun-sea-check")) StartCoroutine(SeaCheck());
                Ui.Show(_card, false);
                Discover();
                Ui.BuildDeferred();
            }
            if (_active && _welcomeFrames >= 0 && ++_welcomeFrames > 1 && Time.realtimeSinceStartupAsDouble - _welcome >= 3)
            {
                Debug.Log($"FFXU setup: welcome {_welcomeFrames / (Time.realtimeSinceStartupAsDouble - _welcome):F1} fps");
                _welcomeFrames = -1;
                // then the welcome at rest (built, found, faded in): five seconds more
                _steadyFrames = 0; _steadyFrom = Time.realtimeSinceStartupAsDouble;
            }
            else if (_active && _steadyFrames >= 0 && ++_steadyFrames > 1 && Time.realtimeSinceStartupAsDouble - _steadyFrom >= 5)
            {
                Debug.Log($"FFXU setup: welcome at rest {_steadyFrames / (Time.realtimeSinceStartupAsDouble - _steadyFrom):F1} fps"
                    + $"{(NoLiveSea ? " (the live sea off)" : "")}, frame budget: {Time.unscaledDeltaTime * 1000:F2} ms last");
                _steadyFrames = -1;
            }
            if (_selfTest && !_finished && Time.realtimeSinceStartupAsDouble > _testDeadline) FinishTest(false);
            if (_loading && _host.Started && _host.Game is { } game)
            {
                if (_host.Error.Length != 0) { Failed(_host.Error, false); return; }
                if (Time.realtimeSinceStartupAsDouble >= _bootDeadline) { Failed("The game did not respond while starting.", false); return; }
                var opening = game.OpeningState();
                if (opening.Waiting || ((opening.Ended || !_host.NativeOpening) && _host.View.Current != null))
                {
                    _loading = false;
                    Hide();
                    double now = Time.realtimeSinceStartupAsDouble;
                    Debug.Log($"FFXU setup: {(opening.Waiting ? "notice" : "opening bypassed")} in {now - _accept:F3}s after acceptance");
                    if (_selfTest) FinishTest(opening.Waiting);
                }
            }
        }

        /// <summary>
        /// <c>--firstrun-sea-check</c> (with a first-run self-test): the screen's left third (sea and sky, no card) from
        /// the still through the fade to the live sea, frame after frame; logs the largest change between two frames
        /// (a pop is one large step) and the change across the whole fade.
        /// </summary>
        private System.Collections.IEnumerator SeaCheck()
        {
            Color32[]? first = null, previous = null;
            int worst = 0, frames = 0, resized = 0, w = 0, h = 0;
            double start = Time.realtimeSinceStartupAsDouble;
            Texture2D? grab = null;
            // the largest change of one pixel's channel (single motes move: large), and the mean (a pop moves them all)
            int Most(Color32[] a, Color32[] b)
            {
                int most = 0;
                for (int i = 0; i < a.Length; i++)
                    most = Math.Max(most, Math.Max(Math.Abs(a[i].r - b[i].r), Math.Max(Math.Abs(a[i].g - b[i].g), Math.Abs(a[i].b - b[i].b))));
                return most;
            }
            double Mean(Color32[] a, Color32[] b)
            {
                long sum = 0;
                for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b);
                return sum / (3.0 * a.Length);
            }
            double worstMean = 0;
            while (Time.realtimeSinceStartupAsDouble - start < SeaFade + 0.4)
            {
                yield return new WaitForEndOfFrame();
                // a window the desktop resized is a new picture, not a step of the sea: start the comparison again
                if (grab == null || w != UnityEngine.Screen.width / 3 || h != UnityEngine.Screen.height)
                {
                    if (grab != null) { Destroy(grab); resized++; }
                    w = UnityEngine.Screen.width / 3; h = UnityEngine.Screen.height;
                    grab = new Texture2D(w, h, TextureFormat.RGB24, false);
                    previous = first = null;
                }
                grab.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                var pixels = grab.GetPixels32();
                int step = previous == null ? 0 : Most(previous, pixels);
                double mean = previous == null ? 0 : Mean(previous, pixels);
                worst = Math.Max(worst, step); worstMean = Math.Max(worstMean, mean);
                Debug.Log($"FFXU setup: sea check frame {frames} at {Time.realtimeSinceStartupAsDouble - start:F3}s ({UnityEngine.Screen.width}x{UnityEngine.Screen.height}): "
                    + $"still {_stillOpacity:F2}, sea drawn {_seaShown >= 0}, change {step}/255 at most, {mean:F2}/255 on average");
                if (_shotDir != null) { Directory.CreateDirectory(_shotDir); File.WriteAllBytes(Path.Combine(_shotDir, $"sea-{frames}-{UnityEngine.Screen.width}x{UnityEngine.Screen.height}.png"), grab.EncodeToPNG()); }
                first ??= pixels;
                previous = pixels; frames++;
            }
            Debug.Log($"FFXU setup: sea check over {frames} frames ({SeaFade:F1}s fade, still {_seaStill?.name}, {UnityEngine.Screen.width}x{UnityEngine.Screen.height}, "
                + $"{resized} resize(s) skipped): largest change between frames {worst}/255 at most and {worstMean:F2}/255 on average; "
                + $"still to live sea {(first != null && previous != null ? Most(first, previous) : 0)}/255 at most, {(first != null && previous != null ? Mean(first, previous) : 0):F2}/255 on average");
            if (grab != null) Destroy(grab);
        }

        private System.Collections.IEnumerator Shots(string game)
        {
            // Each step waits for the worker results and a few frames, then saves the screen.
            yield return Settle();
            Shot("1-found");
            Picker("Choose the folder that contains FFX.exe.", game);
            yield return Settle();
            Shot("2-find-your-game");
            if (GameSettings.Arg("firstrun-browse") is { Length: > 0 } browse)
            {
                Picker("Choose the folder that contains FFX.exe.", browse);
                yield return Settle();
                Shot("3-browser-long-path");
                var parent = Path.GetDirectoryName(browse);
                if (parent != null)
                {
                    Picker("Choose the folder that contains FFX.exe.", parent);
                    yield return Settle();
                    Shot("4-browser-not-a-game");
                }
                game = browse;
            }
            Validate(game);
            for (int i = 0; i < 600 && _title.text != "Prepare the game."; i++) yield return null;
            yield return Settle();
            Shot("5-prepare");
            if (_body.Q<RadioButton>() is { } option) option.Focus();
            yield return Settle();
            Shot("6-prepare-focus");
            FinishTest(_title.text == "Prepare the game." && _shotDir != null);
        }

        private System.Collections.IEnumerator Settle()
        {
            double until = Time.realtimeSinceStartupAsDouble + 1.2;
            while (Time.realtimeSinceStartupAsDouble < until || _title.text.EndsWith("…", StringComparison.Ordinal)) yield return null;
            yield return new WaitForEndOfFrame();
        }

        private void Shot(string name)
        {
            if (_shotDir == null) return;
            Directory.CreateDirectory(_shotDir);
            var file = Path.Combine(_shotDir, $"{name}-{UnityEngine.Screen.width}x{UnityEngine.Screen.height}.png");
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log("FFXU setup: picture " + file);
        }

        private void FinishTest(bool pass)
        {
            if (_finished) return;
            _finished = true;
            Debug.Log("FFXU SELFTEST first-run " + (pass ? "PASS" : "FAIL"));
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_host != null) _host.Capture(this, false);
            if (_sea != null) Destroy(_sea);
            LivePicture.Show(_horizon, null, PutHorizon); // lane B471: the sea goes, its picture first
            if (_seaTexture != null) Destroy(_seaTexture);
            if (_settings != null) Destroy(_settings);
        }
    }

    internal sealed class SetupWorkProgress
    {
        private readonly object _gate = new();
        private (uint Stage, ulong Done, ulong Total) _value;
        internal void Report(uint stage, ulong done, ulong total) { lock (_gate) _value = (stage, done, total); }
        internal (uint Stage, ulong Done, ulong Total) Get() { lock (_gate) return _value; }
    }
}
