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
        private static readonly string[] Languages = { "Japanese", "English", "French", "German", "Italian", "Spanish", "Korean", "Chinese" };
        private GameHost _host = null!;
        private PanelSettings _settings = null!;
        private VisualElement _root = null!, _card = null!;
        private Label _title = null!, _copy = null!, _status = null!, _map = null!;
        private ProgressBar _progress = null!;
        private ScrollView _body = null!;
        private Material? _sea;
        private RenderTexture? _seaTexture;
        private Texture2D? _seaStill;
        private VisualElement _horizon = null!;
        private SetupChoice? _saved;
        private SetupDiscovery.Candidate? _candidate;
        private IReadOnlyList<SetupDiscovery.Candidate> _candidates = Array.Empty<SetupDiscovery.Candidate>();
        private bool _selfTest, _badTest, _missingRuntimeTest, _bootErrorTest, _changing, _loading, _preferredInvalid, _mapVisible;
        private bool _firstFrame, _active, _finished;
        private int _welcomeFrames;
        private bool _uiWarmed;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _accept, _welcome, _testDeadline, _nextMapProgress, _bootDeadline;
        private string _data = "", _cache = "", _documents = "";

        internal static void Begin(GameHost host)
        {
            if (Instance != null) return;
            var ui = new GameObject("First-run setup");
            ui.transform.SetParent(host.transform, false);
            ui.AddComponent<SetupFlow>().Initialize(host);
        }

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
            _seaStill = Resources.Load<Texture2D>("SetupSeaStill");
            // The still is drawn by IMGUI until the panel exists; an OnGUI left enabled afterwards runs every frame.
            if (_seaStill != null) gameObject.AddComponent<SeaStill>().Texture = _seaStill;
        }

        private void BuildPanel()
        {
            if (GetComponent<SeaStill>() is { } still) Destroy(still);
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = new Vector2Int(1280, 720);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            _settings.sortingOrder = 80;
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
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
            _map = new Label("Preparing the next area…") { pickingMode = PickingMode.Ignore };
            _map.AddToClassList("setup-map"); _root.Add(_map); Ui.Show(_map, false);
            _card = new VisualElement(); _card.AddToClassList("setup-frame"); _root.Add(_card);
            var brand = new Label("FFX Unity") { pickingMode = PickingMode.Ignore };
            brand.AddToClassList("setup-brand"); _card.Add(brand);
            _title = Label(_card, "setup-title");
            _copy = Label(_card, "setup-copy");
            _body = new ScrollView(ScrollViewMode.Vertical); _body.AddToClassList("setup-body"); _card.Add(_body);
            _status = Label(_card, "setup-status");
            _progress = new ProgressBar(); _card.Add(_progress);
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
                GUI.DrawTexture(new Rect(0, 0, UnityEngine.Screen.width, UnityEngine.Screen.height), Texture, ScaleMode.StretchToFill);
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

        private void DrawSea()
        {
            if (!_active || _sea == null || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            if (_seaTexture == null)
            {
                // Low-frequency scenery, full-resolution UI. Its aspect is independent of this texture.
                _seaTexture = new RenderTexture(640, 360, 0, RenderTextureFormat.ARGB32);
                _horizon.style.backgroundImage = Background.FromRenderTexture(_seaTexture);
            }
            _sea.SetFloat("_Aspect", UnityEngine.Screen.width / (float)Math.Max(1, UnityEngine.Screen.height));
            Graphics.Blit(null, _seaTexture, _sea);
        }

        private void Hide()
        {
            _active = false;
            Ui.Show(_horizon, false);
            Ui.Show(_card, false);
            _host.Capture(this, false);
        }

        private void Screen(string title, string copy, string status = "")
        {
            _title.text = title; _copy.text = copy; _status.text = status;
            _body.Clear(); _body.scrollOffset = Vector2.zero;
            Ui.Show(_progress, false);
        }

        private Button Button(string text, Action action, bool primary = false)
        {
            var button = new Button(action) { text = text, enableRichText = false };
            button.AddToClassList("setup-button");
            if (primary) button.AddToClassList("setup-primary");
            _body.Add(button);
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
                (_saved, _candidates) = result;
                Ui.Show(_card, true);
                _card.style.opacity = 0;
                _card.schedule.Execute(() => _card.style.opacity = 1).StartingIn(1);
                _candidate = _candidates.FirstOrDefault();
                _preferredInvalid = _candidate?.Missing != null;
                if (_candidate == null) { Picker("Steam did not report an installation of the game."); return; }
                if (_candidate.Missing is { } missing) { Picker($"{missing} is missing from the {_candidate.Source.ToLowerInvariant()} folder.", _candidate.Path); return; }
                bool returning = !_selfTest && _saved?.gameDirectory == _candidate.Path;
                if (returning) { Validate(_candidate.Path, true); return; }
                int copies = _candidates.Count(copy => copy.Missing == null);
                Screen("Game found.", copies == 1 ? (_candidate.Source == "Steam" ? "Found your copy in Steam." : "Found your copy of the game.")
                    : "Pick the copy you want to use.");
                Debug.Log("FFXU setup: found");
                foreach (var candidate in _candidates)
                {
                    if (candidate.Missing != null) continue;
                    var choice = Button("", () => Validate(candidate.Path), candidate == _candidate);
                    choice.AddToClassList("setup-candidate");
                    choice.tooltip = candidate.Path;
                    Label(choice, "setup-candidate-title", "FINAL FANTASY X/X-2 HD Remaster · " + candidate.Source);
                    var path = Label(choice, "setup-candidate-path", candidate.Path.Length <= 42 ? candidate.Path : candidate.Path.Substring(0, 9) + "…" + candidate.Path.Substring(candidate.Path.Length - 32));
                    choice.RegisterCallback<FocusInEvent>(_ => path.tooltip = candidate.Path);
                    if (copies == 1) Label(choice, "setup-candidate-action", "Continue");
                    if (candidate == _candidate) choice.schedule.Execute(choice.Focus);
                }
                Button("Choose another folder", () => Picker("Choose the folder that contains FFX.exe.", _candidate.Path));
                if (_selfTest) Validate(_candidate.Path);
            }
            catch (Exception e) { if (this != null) Failed(e.Message); }
        }

        private int _folderVersion;
        private async void Picker(string reason, string? path = null)
        {
            ++_folderVersion;
            _loading = false;
            Screen("Find your game.", "In Steam, open Properties → Installed Files → Browse. You can paste that folder below.", reason);
            Debug.Log("FFXU setup: picker " + reason);
            // Automated runs browse only their own data folder, never the machine owner's home.
            string home = SetupDiscovery.AutomatedRun(Environment.GetCommandLineArgs()) ? _data
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var entry = new TextField("Game folder") { value = path ?? home };
            entry.AddToClassList("setup-path"); _body.Add(entry);
            var use = Button("Use this folder", () => Validate(entry.value), true);
            use.SetEnabled(false);
            var up = Button("Parent folder", () => {
                try { entry.value = Directory.GetParent(Path.GetFullPath(entry.value))?.FullName ?? entry.value; }
                catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException) { }
            });
            if (SetupFolderDialog.Available) Button("Open system folder picker", async () => {
                try { if (await SetupFolderDialog.Pick() is { } selected && entry.panel != null) entry.value = selected; }
                catch (Exception) { if (entry.panel != null) _status.text = "The system picker was unavailable. Browse here or paste the folder."; }
            });
            if (home.Length != 0) Button("Home folder", () => entry.value = home);
            foreach (var candidate in _candidates)
                if (candidate.Missing == null && candidate.Path != entry.value)
                    Button($"Use {candidate.Source.ToLowerInvariant()} copy", () => Validate(candidate.Path));
            if (_changing && _host.Error.Length == 0) Button("Cancel", () => { _changing = false; Hide(); });
            var folders = new VisualElement(); _body.Add(folders);
            entry.RegisterValueChangedCallback(_ => ListFolders());
            entry.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Return && use.enabledSelf) Validate(entry.value); });
            ListFolders();
            if (_badTest || _missingRuntimeTest)
            {
                await Task.Yield();
                FinishTest((_missingRuntimeTest ? reason.Contains("msvcr110.dll") && reason.Contains("Verify integrity") : _preferredInvalid && reason.Contains("FFX")) && !use.enabledSelf && !_host.Started);
            }

            async void ListFolders()
            {
                int version = ++_folderVersion;
                string typed = entry.value;
                use.SetEnabled(false); folders.Clear();
                try
                {
                    var result = await Task.Run(() => {
                        string dir = Path.GetFullPath(typed.Trim());
                        var missing = SetupDiscovery.MissingFile(dir) ?? (File.Exists(Path.Combine(dir, "msvcr110.dll")) ? null : "msvcr110.dll");
                        var entries = Directory.Exists(dir)
                            ? Directory.EnumerateDirectories(dir).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).Take(400).ToArray()
                            : Array.Empty<string>();
                        var drives = DriveInfo.GetDrives().Select(d => d.Name).ToArray();
                        return (missing, entries, drives);
                    });
                    if (this == null || version != _folderVersion || entry.panel == null) return;
                    if (result.missing is { } missing) _status.text = reason + "\n" + missing + " is missing here.";
                    else _status.text = "This folder contains both required files.";
                    use.SetEnabled(result.missing == null);
                    up.SetEnabled(Directory.GetParent(Path.GetFullPath(typed.Trim())) != null);
                    foreach (var drive in result.drives)
                        Folder(drive, drive);
                    foreach (var folder in result.entries)
                        Folder(Path.GetFileName(folder), folder);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    if (this != null && version == _folderVersion && entry.panel != null) _status.text = reason + "\nThis folder cannot be opened.";
                }
            }
            void Folder(string label, string next)
            {
                var button = new Button(() => entry.value = next) { text = label, enableRichText = false };
                button.AddToClassList("setup-folder"); folders.Add(button);
            }
        }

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
                if (returning) { Launch(game, _saved!.language, false, null, check.cacheFormat); return; }
                string? saves = _changing ? null : await Task.Run(SetupSaves.Find);
                if (this != null) Options(game, saves, check);
            }
            catch (Exception e) { if (this != null) Failed("The game check could not finish. " + e.Message); }
        }

        private static string FirstError(FfxGame.SetupCheck check)
        {
            foreach (string message in new[] { check.archiveError, check.executableError, check.startupError, check.cacheError })
                if (!string.IsNullOrEmpty(message)) return message;
            return check.onDemand ? "" : $"Not enough space for the cache. FFX Unity needs 128 MiB; {check.availableBytes / 1048576:N0} MiB is free on {check.cacheVolume}.";
        }

        private void Options(string game, string? saves, FfxGame.SetupCheck check)
        {
            if (_changing)
            {
                Screen("Use this copy next time?", "Your current game keeps running. Restart FFX Unity to switch copies.");
                Button("Save folder choice", async () => {
                    try {
                        var previous = await Task.Run(() => SetupChoice.Load(_data));
                        await Task.Run(() => new SetupChoice { gameDirectory = game, language = previous?.language ?? "en", cacheFormat = check.cacheFormat }.Save(_data));
                        if (this == null) return;
                        Screen("Game folder saved.", "Takes effect the next time you start FFX Unity.");
                        Button("OK", () => { _changing = false; if (_host.Error.Length == 0 && _host.Started) Hide(); else Screen("Welcome back.", "Close and reopen FFX Unity to start with your new folder."); }, true).Focus();
                    }
                    catch (Exception e) { Failed(e.Message); }
                }, true);
                Button("Cancel", () => { _changing = false; Hide(); });
                return;
            }
            Screen("Make it yours.", "Choose your language and how you want to prepare the game.");
            int lang = Array.IndexOf(GameSettings.GameLanguages, GameSettings.Arg("language") ?? _saved?.language ?? "en");
            if (lang < 0) lang = 1;
            var language = new DropdownField("Game language", Languages.ToList(), lang); _body.Add(language);
            var everything = new Toggle("Import everything now") { tooltip = "On-demand import is used when this is off." };
            everything.SetEnabled(check.full); _body.Add(everything);
            Label(_body, "setup-detail", $"On demand: 128 MiB to start. Everything: up to 9.7 GiB, about 4½ minutes on the test machine. {check.availableBytes / 1073741824d:N1} GiB free.");
            Toggle? import = null;
            if (saves != null) { import = new Toggle("Copy my Steam saves"); _body.Add(import); }
            Button("Start game", Start, true).Focus();
            Button("Change folder", () => Picker("Choose a different copy of the game.", game));
            if (_selfTest) Start();
            void Start() => Launch(game, GameSettings.GameLanguages[language.index], everything.value, import?.value == true ? saves : null, check.cacheFormat);
        }

        private async void Launch(string game, string language, bool full, string? saves, int format)
        {
            if (_loading) return;
            _loading = true;
            _accept = Time.realtimeSinceStartupAsDouble;
            Screen("Preparing your game.", "The original game files stay where they are.", "Opening the classic library…");
            Debug.Log("FFXU setup: choices accepted; loading");
            try
            {
                await Task.Yield(); // Render the named step before work starts.
                Ui.BuildDeferred(language);
                var setupWork = new SetupWorkProgress();
                var load = Task.Run(() => {
                    var openError = FfxGame.OpenClassicForSetup(game, _cache);
                    if (openError.Length > 0) throw new IOException(openError);
                    if (full) FfxGame.ImportClassicForSetup(game, _cache, setupWork.Report);
                    var error = GameSettings.SetGameLanguage(_documents, language);
                    if (error != null) throw new IOException(error);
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
            Screen("Welcome back.", allowRetry ? error : "The game did not start. " + error + " Choose a folder and restart FFX Unity to try again.");
            Button("Choose game folder", () => {
                if (!allowRetry) _changing = true; // The pinned core installs process-global state once.
                Picker(allowRetry ? "Choose a Steam copy of the game." : "Choose a copy to use the next time FFX Unity starts.", _candidate?.Path);
            }, true);
            if (_changing && _host.Error.Length == 0) Button("Cancel", () => { _changing = false; Hide(); });
            Debug.Log("FFXU setup: returned to welcome: " + error);
            if (_bootErrorTest) FinishTest(!allowRetry && _body.Q<Button>() is { text: "Choose game folder" });
        }

        private void LateUpdate()
        {
            if (_finished) return;
            DrawSea();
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
                if (_seaStill != null) _horizon.style.backgroundImage = Background.FromTexture2D(_seaStill);
                Ui.Show(_card, false);
                Discover();
                Ui.BuildDeferred();
            }
            if (_active && _welcomeFrames >= 0 && ++_welcomeFrames > 1 && Time.realtimeSinceStartupAsDouble - _welcome >= 3)
            {
                Debug.Log($"FFXU setup: welcome {_welcomeFrames / (Time.realtimeSinceStartupAsDouble - _welcome):F1} fps");
                _welcomeFrames = -1;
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
            bool map = !_active && !_changing && _host.View.Current is { } snapshot && StateView3D.Instance is { } world
                && MapPrefetch.IsMapLevel(snapshot.World.Level) && world.MapLevel != snapshot.World.Level;
            if (_mapVisible != map) { _mapVisible = map; Ui.Show(_map, map); _nextMapProgress = 0; }
            if (map && Time.realtimeSinceStartupAsDouble >= _nextMapProgress)
            {
                _nextMapProgress = Time.realtimeSinceStartupAsDouble + 0.25;
                var (requested, finished, _) = FfxGame.ClassicProgress();
                _map.text = requested > finished ? $"Preparing the next area… {finished:N0}/{requested:N0} files" : "Preparing the next area…";
            }
        }

        private void FinishTest(bool pass)
        {
            if (_finished) return;
            _finished = true;
            Debug.Log("FFXU SELFTEST first-run " + (pass ? "PASS" : "FAIL"));
            Application.Quit(pass ? 0 : 1);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_host != null) _host.Capture(this, false);
            if (_sea != null) Destroy(_sea);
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
