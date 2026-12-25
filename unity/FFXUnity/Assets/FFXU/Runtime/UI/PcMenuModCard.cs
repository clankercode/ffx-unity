// FFXU (lane B357, mods-ui): one mod card on Settings › Mods — checkbox, name/version/description, error line,
// disclosure arrow, animated collapsible settings drawer, and animated off-mod warning.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One card on Settings › Mods representing a single <see cref="ModsPage.ModCard"/>.
    /// All state transitions (checkbox tick, panel expand/collapse, off-mod warning, error line, card appear/disappear,
    /// and setting rows appearing/leaving) animate on unscaled real time (<see cref="Tick"/>) so animations stay smooth
    /// while the game is paused under the Esc menu and allocate zero bytes per frame once settled.
    /// </summary>
    internal sealed class PcMenuModCard
    {
        internal const string DisabledWarningText = "This mod is off; these settings apply when it is on.";
        internal const double DrawerDuration = 0.18;
        internal const double CardDuration = 0.18;
        internal const double TickDuration = 0.15;
        internal const double BannerDuration = 0.16;
        internal const double SettingDuration = 0.16;

        internal struct Anim
        {
            internal float Value, Start, Target;
            internal double StartTime, Duration;
            internal bool Active;

            internal bool AnimateTo(float target, double now, double duration)
            {
                if (!Active && Math.Abs(Value - target) < 0.001f)
                {
                    Value = Target = target;
                    return false;
                }
                if (Active && Math.Abs(Target - target) < 0.001f) return false;
                Start = Value;
                Target = target;
                StartTime = now;
                Duration = duration > 0.001 ? duration : 0.001;
                Active = true;
                return true;
            }

            internal void Snap(float value)
            {
                Value = Start = Target = value;
                Active = false;
            }

            internal bool Step(double now)
            {
                if (!Active) return false;
                double elapsed = now - StartTime;
                if (elapsed <= 0) return true;
                float u = (float)(elapsed / Duration);
                if (u >= 1f)
                {
                    Value = Target;
                    Active = false;
                    return true;
                }
                // Cubic ease-out: crisp start, smooth settle.
                float inv = 1f - u;
                float eased = 1f - inv * inv * inv;
                Value = Start + (Target - Start) * eased;
                return true;
            }
        }

        internal sealed class SettingEntry
        {
            internal string Key = "";
            internal ModsPage.ModSetting Model = null!;
            internal VisualElement Clip = null!;
            internal VisualElement Inner = null!;
            internal Button? Button;
            internal PcMenuChoiceRow? Choice;
            internal string? LastValue;
            internal string? LastText;
            internal Anim Appear;
            internal float LastHeight;
            internal bool Leaving;
            internal VisualElement? List; // a List row's lines (null for the other kinds; lane B485)
            internal Label? ListSummary;
            internal readonly List<VisualElement> ListBoxes = new List<VisualElement>();
            internal readonly List<Label> ListTexts = new List<Label>();
            // Review B485: the list the lines last showed. A read that gives the same lines again
            // (ModsPage.ModSettingList.SameLinesAs) changes nothing, so a sync at rest builds nothing.
            internal bool ListShownOnce;
            internal ModsPage.ModSettingList ListShown;

            internal VisualElement FocusElement => Choice?.Root ?? (VisualElement?)Button ?? Inner;
        }

        private static readonly string[] DefaultBoolLabels = { "Off", "On" };

        private static readonly string[] CountLabels = new string[33];
        private static string SettingsCountLabel(int n)
        {
            if (n <= 0) return "";
            if (n < CountLabels.Length)
                return CountLabels[n] ??= n == 1 ? "1 setting" : n + " settings";
            return n + " settings";
        }

        internal string Id { get; }
        internal ModsPage.ModCard Model { get; private set; }
        internal readonly VisualElement Root;
        internal readonly VisualElement CardBox;
        internal readonly VisualElement Header;
        internal readonly Button Checkbox;
        internal readonly VisualElement TickMark;
        internal readonly VisualElement Arrow;
        internal readonly VisualElement DrawerClip;
        internal readonly VisualElement WarnClip;
        internal readonly Label WarningLabel;
        internal readonly VisualElement ErrorClip;
        internal readonly Label ErrorLabel;

        private readonly VisualElement _checkboxErr;
        private readonly VisualElement _headerMain;
        private readonly Label _nameLabel;
        private readonly Label _versionLabel, _byLabel;
        private readonly Label _badgeLabel;
        private readonly Label _descLabel;
        private readonly VisualElement _disclosureGroup;
        private readonly Label _settingsCountLabel;
        private readonly VisualElement _drawerInner;
        private readonly VisualElement _settingsHost;
        private int _relayout; // frames left to measure the card again after a list row changed its lines

        private readonly Action<PcMenuModCard> _onToggle;
        private readonly Action<PcMenuModCard> _onExpandToggle;
        private readonly Action<PcMenuModCard, SettingEntry, int> _onStepSetting;
        private readonly Action<PcMenuModCard, SettingEntry, int> _onPickSetting;
        private readonly List<SettingEntry> _settings = new List<SettingEntry>();
        private readonly List<SettingEntry> _activeSettings = new List<SettingEntry>();

        private Anim _cardAnim;
        private Anim _drawerAnim;
        private Anim _tickAnim;
        private Anim _warnAnim;
        private Anim _errAnim;
        private Anim _arrowAnim;

        private float _cardHeight, _drawerHeight, _warnHeight, _errHeight;
        private bool _expanded;
        private bool _enabled;
        private bool _hasError;
        private bool _hasSettings;
        private string? _lastBadge;
        private string? _lastError;
        private int _lastSettingsRevision = int.MinValue;
        private bool _leaving;

        internal bool Expanded => _expanded;
        internal bool IsEnabled => _enabled;
        internal bool HasError => _hasError;
        internal bool HasSettings => _hasSettings;
        internal bool Leaving => _leaving;
        internal bool DrawerAnimatingOpen => _drawerAnim.Active && _drawerAnim.Target > 0.5f;
        internal IReadOnlyList<SettingEntry> ActiveSettings => _activeSettings;

        internal float DrawerProgressForTest => _drawerAnim.Value;
        internal float TickProgressForTest => _tickAnim.Value;
        internal float WarnProgressForTest => _warnAnim.Value;
        internal float CardAppearProgressForTest => _cardAnim.Value;

        internal bool IsAnimating
        {
            get
            {
                if (_cardAnim.Active || _drawerAnim.Active || _tickAnim.Active
                    || _warnAnim.Active || _errAnim.Active || _arrowAnim.Active)
                    return true;
                for (int i = 0; i < _settings.Count; i++)
                    if (_settings[i].Appear.Active || (_settings[i].Choice != null && _settings[i].Choice!.IsAnimating)) return true;
                return false;
            }
        }

        internal PcMenuModCard(
            ModsPage.ModCard model,
            Action<PcMenuModCard> onToggle,
            Action<PcMenuModCard> onExpandToggle,
            Action<PcMenuModCard, SettingEntry, int> onStepSetting,
            Action<PcMenuModCard, SettingEntry, int> onPickSetting,
            bool startExpanded,
            bool animateAppear,
            double now)
        {
            Id = model.Id ?? "";
            Model = model;
            _onToggle = onToggle;
            _onExpandToggle = onExpandToggle;
            _onStepSetting = onStepSetting;
            _onPickSetting = onPickSetting;
            _expanded = startExpanded && (model.Settings?.Count ?? 0) > 0;

            Root = new VisualElement { name = "mod-card-" + Id, usageHints = UsageHints.DynamicTransform };
            Root.AddToClassList("pc-mod-card-clip");

            CardBox = new VisualElement { usageHints = UsageHints.DynamicColor };
            CardBox.AddToClassList("pc-mod-card");
            Root.Add(CardBox);

            Header = new VisualElement { name = "mod-header-" + Id, usageHints = UsageHints.DynamicColor };
            Header.AddToClassList("pc-mod-card-header");
            CardBox.Add(Header);

            Checkbox = new Button { name = "mod-checkbox-" + Id, text = "", enableRichText = false, focusable = false, usageHints = UsageHints.DynamicColor };
            Checkbox.AddToClassList("pc-mod-checkbox");
            TickMark = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
            TickMark.AddToClassList("pc-mod-checkbox-tick");
            Checkbox.Add(TickMark);
            _checkboxErr = new VisualElement { pickingMode = PickingMode.Ignore };
            _checkboxErr.AddToClassList("pc-mod-checkbox-err");
            var errBar = new VisualElement { pickingMode = PickingMode.Ignore };
            errBar.AddToClassList("pc-mod-checkbox-err-bar");
            var errDot = new VisualElement { pickingMode = PickingMode.Ignore };
            errDot.AddToClassList("pc-mod-checkbox-err-dot");
            _checkboxErr.Add(errBar);
            _checkboxErr.Add(errDot);
            Checkbox.Add(_checkboxErr);
            Checkbox.RegisterCallback<ClickEvent>(e =>
            {
                if (_leaving) return;
                _onToggle(this);
                e.StopPropagation();
            });
            Header.Add(Checkbox);

            _headerMain = new VisualElement { name = "mod-header-main-" + Id };
            _headerMain.AddToClassList("pc-mod-header-main");
            _headerMain.RegisterCallback<ClickEvent>(e =>
            {
                if (_leaving) return;
                if (_hasSettings) _onExpandToggle(this);
                e.StopPropagation();
            });
            Header.Add(_headerMain);

            var titleRow = new VisualElement { pickingMode = PickingMode.Ignore };
            titleRow.AddToClassList("pc-mod-title-row");
            _headerMain.Add(titleRow);

            var titleLeft = new VisualElement { pickingMode = PickingMode.Ignore };
            titleLeft.AddToClassList("pc-mod-title-left");
            titleRow.Add(titleLeft);

            _nameLabel = new Label(model.Name ?? "") { enableRichText = false, pickingMode = PickingMode.Ignore };
            _nameLabel.AddToClassList("pc-mod-name");
            titleLeft.Add(_nameLabel);

            _versionLabel = new Label(model.Version ?? "") { enableRichText = false, pickingMode = PickingMode.Ignore };
            _versionLabel.AddToClassList("pc-mod-version");
            titleLeft.Add(_versionLabel);

            _byLabel = new Label(model.By ?? "") { enableRichText = false, pickingMode = PickingMode.Ignore };
            _byLabel.AddToClassList("pc-mod-by");
            titleLeft.Add(_byLabel);

            _badgeLabel = new Label("") { enableRichText = false, pickingMode = PickingMode.Ignore };
            _badgeLabel.AddToClassList("pc-mod-badge");
            titleLeft.Add(_badgeLabel);

            _disclosureGroup = new VisualElement { pickingMode = PickingMode.Ignore };
            _disclosureGroup.AddToClassList("pc-mod-disclosure");
            titleRow.Add(_disclosureGroup);

            _settingsCountLabel = new Label("") { enableRichText = false, pickingMode = PickingMode.Ignore };
            _settingsCountLabel.AddToClassList("pc-mod-settings-count");
            _disclosureGroup.Add(_settingsCountLabel);

            Arrow = new VisualElement { name = "mod-arrow-" + Id, pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
            Arrow.AddToClassList("pc-mod-arrow");
            var chevron = new VisualElement { pickingMode = PickingMode.Ignore };
            chevron.AddToClassList("pc-mod-arrow-glyph");
            Arrow.Add(chevron);
            _disclosureGroup.Add(Arrow);

            _descLabel = new Label(model.Description ?? "") { enableRichText = false, pickingMode = PickingMode.Ignore };
            _descLabel.AddToClassList("pc-mod-desc");
            _headerMain.Add(_descLabel);

            ErrorClip = new VisualElement { pickingMode = PickingMode.Ignore };
            ErrorClip.AddToClassList("pc-mod-banner-clip");
            ErrorLabel = new Label("") { enableRichText = false, pickingMode = PickingMode.Ignore };
            ErrorLabel.AddToClassList("pc-mod-error");
            ErrorClip.Add(ErrorLabel);
            CardBox.Add(ErrorClip);

            DrawerClip = new VisualElement { name = "mod-drawer-" + Id };
            DrawerClip.AddToClassList("pc-mod-drawer-clip");
            CardBox.Add(DrawerClip);

            _drawerInner = new VisualElement();
            _drawerInner.AddToClassList("pc-mod-drawer-inner");
            DrawerClip.Add(_drawerInner);

            WarnClip = new VisualElement { name = "mod-warn-" + Id, pickingMode = PickingMode.Ignore };
            WarnClip.AddToClassList("pc-mod-banner-clip");
            WarningLabel = new Label(DisabledWarningText) { enableRichText = false, pickingMode = PickingMode.Ignore };
            WarningLabel.AddToClassList("pc-mod-warn");
            WarnClip.Add(WarningLabel);
            _drawerInner.Add(WarnClip);

            _settingsHost = new VisualElement();
            _settingsHost.AddToClassList("pc-mod-settings-list");
            _drawerInner.Add(_settingsHost);

            FfxuKeys.DisableFocusRecursive(Root);

            SyncFromModel(model, now, animate: false);
            if (animateAppear)
            {
                _cardAnim.Snap(0f);
                _cardAnim.AnimateTo(1f, now, CardDuration);
                ApplyCardClip();
            }
            else
            {
                _cardAnim.Snap(1f);
                ApplyCardClip();
            }
        }

        internal void SelectHeader(bool selected)
        {
            Header.EnableInClassList("ui-row-selected", selected);
            CardBox.EnableInClassList("pc-mod-card-focused", selected);
        }

        internal void SetExpanded(bool expanded, double now, bool animate = true)
        {
            if (!_hasSettings) expanded = false;
            if (_expanded == expanded) return;
            _expanded = expanded;
            CardBox.EnableInClassList("pc-mod-card-open", _expanded);
            if (!expanded) CaptureHeight(_drawerInner, ref _drawerHeight);
            if (animate) _drawerAnim.AnimateTo(expanded ? 1f : 0f, now, DrawerDuration);
            else _drawerAnim.Snap(expanded ? 1f : 0f);
            ApplyDrawerClip();
            SyncWarning(now, animate);
        }

        internal void StartDisappear(double now)
        {
            if (_leaving) return;
            _leaving = true;
            SelectHeader(false);
            CaptureHeight(CardBox, ref _cardHeight);
            _cardAnim.AnimateTo(0f, now, CardDuration);
            ApplyCardClip();
        }

        internal bool ReadyToDetach => _leaving && !_cardAnim.Active && _cardAnim.Value <= 0.001f;

        /// <summary>Updates card metadata, enabled/error/badge state, and settings list in place. Returns true when
        /// the set of active navigable setting rows changed.</summary>
        internal bool SyncFromModel(ModsPage.ModCard model, double now, bool animate)
        {
            Model = model;
            bool rowsChanged = false;

            if (_lastSettingsRevision != model.SettingsRevision)
            {
                _lastSettingsRevision = model.SettingsRevision;
                Ui.Text(_nameLabel, model.Name ?? "");
                string ver = model.Version ?? "";
                Ui.Text(_versionLabel, ver);
                Ui.Show(_versionLabel, ver.Length > 0);
                string by = model.By ?? "";
                Ui.Text(_byLabel, by);
                Ui.Show(_byLabel, by.Length > 0);
                string desc = model.Description ?? "";
                Ui.Text(_descLabel, desc);
                Ui.Show(_descLabel, desc.Length > 0);
                rowsChanged = ReconcileSettings(model.Settings, now, animate);
            }

            bool hasSettings = _activeSettings.Count > 0;
            if (!hasSettings && _expanded)
            {
                _expanded = false;
                CardBox.EnableInClassList("pc-mod-card-open", false);
                if (animate) _drawerAnim.AnimateTo(0f, now, DrawerDuration);
                else _drawerAnim.Snap(0f);
                ApplyDrawerClip();
            }
            if (hasSettings != _hasSettings)
            {
                _hasSettings = hasSettings;
                Header.EnableInClassList("pc-mod-has-settings", hasSettings);
                if (animate) _arrowAnim.AnimateTo(hasSettings ? 1f : 0f, now, TickDuration);
                else _arrowAnim.Snap(hasSettings ? 1f : 0f);
                ApplyArrowAppear();
            }
            else if (!animate)
            {
                _arrowAnim.Snap(hasSettings ? 1f : 0f);
                ApplyArrowAppear();
                Header.EnableInClassList("pc-mod-has-settings", hasSettings);
            }

            if (hasSettings) Ui.Text(_settingsCountLabel, SettingsCountLabel(_activeSettings.Count));

            RefreshLiveState(now, animate);
            return rowsChanged;
        }

        /// <summary>Refreshes checkbox, error line, status badge, warning banner, and setting labels in place without allocating.</summary>
        internal void RefreshLiveState(double now, bool animate)
        {
            bool enabled = Model.IsEnabled != null && Model.IsEnabled();
            string? error = Model.Error?.Invoke();
            bool hasError = !string.IsNullOrEmpty(error);
            string badge = Model.StatusBadge?.Invoke() ?? "";

            bool enabledChanged = enabled != _enabled;
            bool errorChanged = hasError != _hasError;
            _enabled = enabled;
            _hasError = hasError;

            Checkbox.EnableInClassList("pc-mod-checkbox-on", enabled && !hasError);
            Checkbox.EnableInClassList("pc-mod-checkbox-error", hasError);
            CardBox.EnableInClassList("pc-mod-card-off", !enabled && !hasError);
            CardBox.EnableInClassList("pc-mod-card-error", hasError);
            CardBox.EnableInClassList("pc-mod-card-open", _expanded);
            Ui.Show(_checkboxErr, hasError);

            float tickTarget = enabled && !hasError ? 1f : 0f;
            if (animate && (enabledChanged || errorChanged)) _tickAnim.AnimateTo(tickTarget, now, TickDuration);
            else if (!animate) _tickAnim.Snap(tickTarget);
            ApplyTick();

            if (!string.Equals(badge, _lastBadge, StringComparison.Ordinal))
            {
                _lastBadge = badge;
                Ui.Text(_badgeLabel, badge);
                Ui.Show(_badgeLabel, badge.Length > 0);
                _badgeLabel.EnableInClassList("pc-mod-badge-error", hasError);
            }
            else if (errorChanged)
            {
                _badgeLabel.EnableInClassList("pc-mod-badge-error", hasError);
            }

            if (!string.Equals(error, _lastError, StringComparison.Ordinal))
            {
                _lastError = error;
                if (hasError) Ui.Text(ErrorLabel, error!);
            }

            float errTarget = hasError ? 1f : 0f;
            if (!hasError && _errAnim.Value > 0.001f) CaptureHeight(ErrorLabel, ref _errHeight);
            if (animate && errorChanged) _errAnim.AnimateTo(errTarget, now, BannerDuration);
            else if (!animate) _errAnim.Snap(errTarget);
            ApplyErrorClip();

            SyncWarning(now, animate);
            if (!animate)
            {
                _drawerAnim.Snap(_expanded && _hasSettings ? 1f : 0f);
                ApplyDrawerClip();
            }

            RefreshSettingValues(false, now);
            if (_relayout > 0)
            {
                _relayout--;
                ApplyCardClip();
            }
        }

        private const int RelayoutFrames = 3; // the frame the lines take, and one either side

        internal void RefreshSettingValues(bool force, double now = 0d)
        {
            for (int i = 0; i < _activeSettings.Count; i++)
            {
                var entry = _activeSettings[i];
                if (entry.List != null)
                {
                    RefreshList(entry);
                    continue;
                }
                if (entry.Choice != null)
                {
                    entry.Choice.Refresh();
                    continue;
                }
                if (entry.Button == null) continue;
                string value = entry.Model.ReadText != null ? entry.Model.ReadText() : "";
                if (!force && entry.LastText != null && value == entry.LastValue) continue;
                entry.LastValue = value;
                entry.LastText = $"{entry.Model.Label}    ‹  {value}  ›";
                if (!ReferenceEquals(entry.Button.text, entry.LastText))
                    entry.Button.text = entry.LastText;
            }
        }

        internal bool Tick(double now)
        {
            bool changed = false;
            if (_cardAnim.Step(now)) { ApplyCardClip(); changed = true; }
            if (_drawerAnim.Step(now)) { ApplyDrawerClip(); changed = true; }
            if (_tickAnim.Step(now)) { ApplyTick(); changed = true; }
            if (_warnAnim.Step(now)) { ApplyWarnClip(); changed = true; }
            if (_errAnim.Step(now)) { ApplyErrorClip(); changed = true; }
            if (_arrowAnim.Step(now)) { ApplyArrowAppear(); changed = true; }

            for (int i = _settings.Count - 1; i >= 0; i--)
            {
                var s = _settings[i];
                if (s.Appear.Step(now))
                {
                    ApplySettingClip(s);
                    changed = true;
                }
                if (s.Choice != null && s.Choice.Tick(now))
                    changed = true;
                if (s.Leaving && !s.Appear.Active && s.Appear.Value <= 0.001f)
                {
                    s.Clip.RemoveFromHierarchy();
                    _settings.RemoveAt(i);
                }
            }
            return changed;
        }

        private void SyncWarning(double now, bool animate)
        {
            bool want = _expanded && !_enabled;
            float target = want ? 1f : 0f;
            if (!want && _warnAnim.Value > 0.001f) CaptureHeight(WarningLabel, ref _warnHeight);
            if (animate) _warnAnim.AnimateTo(target, now, BannerDuration);
            else _warnAnim.Snap(target);
            ApplyWarnClip();
        }

        private bool ReconcileSettings(IReadOnlyList<ModsPage.ModSetting>? incoming, double now, bool animate)
        {
            int count = incoming?.Count ?? 0;
            bool changed = false;

            // Mark entries not present in incoming as leaving.
            for (int i = 0; i < _settings.Count; i++)
            {
                var existing = _settings[i];
                if (existing.Leaving) continue;
                bool keep = false;
                for (int j = 0; j < count; j++)
                {
                    if (SameSettingShape(incoming![j], existing)) { keep = true; break; }
                }
                if (!keep)
                {
                    existing.Leaving = true;
                    changed = true;
                    if (animate && _expanded)
                    {
                        CaptureHeight(existing.Inner, ref existing.LastHeight);
                        existing.Appear.AnimateTo(0f, now, SettingDuration);
                        ApplySettingClip(existing);
                    }
                    else
                    {
                        existing.Appear.Snap(0f);
                        existing.Clip.RemoveFromHierarchy();
                    }
                }
            }
            // Drop immediately detached entries.
            for (int i = _settings.Count - 1; i >= 0; i--)
                if (_settings[i].Leaving && !_settings[i].Appear.Active) _settings.RemoveAt(i);

            _activeSettings.Clear();
            int insertPos = 0;
            for (int j = 0; j < count; j++)
            {
                var def = incoming![j];
                SettingEntry? found = null;
                for (int i = 0; i < _settings.Count; i++)
                {
                    if (!_settings[i].Leaving && SameSettingShape(def, _settings[i])) { found = _settings[i]; break; }
                }
                if (found != null)
                {
                    found.Model = def;
                    found.LastText = null;
                    _activeSettings.Add(found);
                    insertPos = Math.Max(insertPos, _settingsHost.IndexOf(found.Clip) + 1);
                }
                else
                {
                    var created = CreateSettingEntry(def, now, animate && _expanded);
                    _settings.Add(created);
                    _activeSettings.Add(created);
                    int idx = Math.Min(insertPos, _settingsHost.childCount);
                    _settingsHost.Insert(idx, created.Clip);
                    insertPos = idx + 1;
                    changed = true;
                }
            }

            RefreshSettingValues(true, now);
            return changed;
        }

        private static bool SameSettingShape(ModsPage.ModSetting def, SettingEntry entry)
        {
            if (def.Key != entry.Key || def.Kind != entry.Model.Kind) return false;
            var a = def.Labels;
            var b = entry.Model.Labels;
            int al = a?.Length ?? 0, bl = b?.Length ?? 0;
            if (al != bl) return false;
            for (int i = 0; i < al; i++)
                if (a![i] != b![i]) return false;
            return true;
        }

        private SettingEntry CreateSettingEntry(ModsPage.ModSetting def, double now, bool animate)
        {
            var clip = new VisualElement { name = "mod-setting-clip-" + def.Key };
            clip.AddToClassList("pc-mod-setting-clip");

            var entry = new SettingEntry
            {
                Key = def.Key,
                Model = def,
                Clip = clip,
            };

            bool useChoiceRow = def.Kind == ModsPage.SettingKind.Bool
                || (def.Kind == ModsPage.SettingKind.Choice && def.Labels != null && def.Labels.Length > 0);
            if (useChoiceRow)
            {
                string[] labels = def.Kind == ModsPage.SettingKind.Bool
                    ? (def.Labels != null && def.Labels.Length >= 2 ? def.Labels : DefaultBoolLabels)
                    : def.Labels!;
                var choice = new PcMenuChoiceRow(
                    clip,
                    def.Label ?? def.Key,
                    labels,
                    () => entry.Model.ReadIndex != null ? entry.Model.ReadIndex() : 0,
                    idx => entry.Model.WriteIndex?.Invoke(idx),
                    split: -1,
                    suffix: null,
                    onPick: idx =>
                    {
                        if (_leaving || entry.Leaving) return;
                        _onPickSetting(this, entry, idx);
                    },
                    wrap: true,
                    wheelSteps: false);
                choice.Root.AddToClassList("pc-mod-setting-choice");
                entry.Choice = choice;
                entry.Inner = choice.Root;
            }
            else if (def.Kind == ModsPage.SettingKind.List)
            {
                clip.Add(BuildList(entry, def));
            }
            else
            {
                var button = new Button { name = "mod-setting-" + def.Key, enableRichText = false, focusable = false, usageHints = UsageHints.DynamicColor };
                button.AddToClassList("pc-setting");
                button.AddToClassList("pc-mod-setting-row");
                clip.Add(button);
                entry.Inner = button;
                entry.Button = button;
                button.RegisterCallback<ClickEvent>(e =>
                {
                    if (_leaving || entry.Leaving) return;
                    int dir = e.localPosition.x < button.layout.width / 3f ? -1 : 1;
                    _onStepSetting(this, entry, dir);
                    e.StopPropagation();
                });
            }
            FfxuKeys.DisableFocusRecursive(clip);

            if (animate)
            {
                entry.Appear.Snap(0f);
                entry.Appear.AnimateTo(1f, now, SettingDuration);
            }
            else
            {
                entry.Appear.Snap(1f);
            }
            ApplySettingClip(entry);
            return entry;
        }

        /// <summary>
        /// Lane B485 (mod API 42): a list row's lines. Its label with the summary at its right, then one line a row: a small
        /// box, filled when found, and the row's text, dimmed when not. Nothing here takes the focus.
        /// </summary>
        private static VisualElement BuildList(SettingEntry entry, ModsPage.ModSetting def)
        {
            var box = new VisualElement { name = "mod-setting-list-" + def.Key, focusable = false, usageHints = UsageHints.DynamicColor };
            box.AddToClassList("pc-mod-list");
            box.style.paddingLeft = 12f;
            box.style.paddingRight = 12f;
            box.style.paddingTop = 6f;
            box.style.paddingBottom = 8f;
            var head = new VisualElement { focusable = false, usageHints = UsageHints.DynamicColor };
            head.AddToClassList("pc-mod-list-head");
            head.style.flexDirection = FlexDirection.Row;
            head.style.marginBottom = 4f;
            var label = new Label { focusable = false, enableRichText = false, text = def.Label ?? def.Key };
            label.AddToClassList("pc-mod-list-label");
            label.style.flexGrow = 1f;
            label.style.flexShrink = 1f;
            label.style.unityTextAlign = TextAnchor.UpperLeft;
            var summary = new Label { focusable = false, enableRichText = false };
            summary.name = "mod-list-summary";
            summary.AddToClassList("pc-mod-list-summary");
            summary.style.marginLeft = 12f;
            summary.style.flexShrink = 0f;
            summary.style.unityTextAlign = TextAnchor.UpperRight;
            head.Add(label);
            head.Add(summary);
            var lines = new VisualElement { focusable = false, usageHints = UsageHints.DynamicColor };
            lines.AddToClassList("pc-mod-list-rows");
            box.Add(head);
            box.Add(lines);
            entry.Inner = box;
            entry.List = lines;
            entry.ListSummary = summary;
            return box;
        }

        private static void AddListLine(SettingEntry e)
        {
            var line = new VisualElement { focusable = false, usageHints = UsageHints.DynamicColor };
            line.AddToClassList("pc-mod-list-line");
            line.style.flexDirection = FlexDirection.Row;
            line.style.marginBottom = 2f;
            var mark = new VisualElement { name = "mod-list-mark", usageHints = UsageHints.DynamicColor };
            mark.AddToClassList("pc-mod-list-box");
            mark.style.width = 12f;
            mark.style.height = 12f;
            mark.style.marginTop = 4f;
            mark.style.marginRight = 10f;
            mark.style.marginLeft = 2f;
            mark.style.flexShrink = 0f;
            line.Add(mark);
            var ink = new UnityEngine.Color(1f, 1f, 1f, 0.8f);
            mark.style.borderTopWidth = 1f;
            mark.style.borderBottomWidth = 1f;
            mark.style.borderLeftWidth = 1f;
            mark.style.borderRightWidth = 1f;
            mark.style.borderTopLeftRadius = 2f;
            mark.style.borderTopRightRadius = 2f;
            mark.style.borderBottomLeftRadius = 2f;
            mark.style.borderBottomRightRadius = 2f;
            mark.style.borderTopColor = ink;
            mark.style.borderBottomColor = ink;
            mark.style.borderLeftColor = ink;
            mark.style.borderRightColor = ink;
            var text = Ui.Label(line, "ui-copy", "");
            text.name = "mod-list-text";
            text.style.flexGrow = 1f;
            text.style.flexShrink = 1f;
            e.List!.Add(line);
            e.ListBoxes.Add(mark);
            e.ListTexts.Add(text);
        }

        /// <summary>
        /// Lane B485: a list row shows what its <see cref="ModsPage.ModSetting.ReadList"/> gives, each time the card is
        /// synced (the page opens, a mod's state changes on it). Review B485: a read that shows the same lines as the
        /// ones shown (<see cref="ModsPage.ModSettingList.SameLinesAs"/>) leaves them as they are, so a card at rest
        /// builds nothing. There is no throttle: a sync a moment after a read is shown too.
        /// </summary>
        private void RefreshList(SettingEntry e)
        {
            var list = e.Model.ReadList != null ? e.Model.ReadList() : default;
            if (e.ListShownOnce && e.ListShown.SameLinesAs(list)) return;
            e.ListShownOnce = true;
            e.ListShown = list;
            var rows = list.Rows;
            int n = rows?.Length ?? 0;
            string note = list.Note ?? ""; // alone where there are no rows; under them, what the cap left out (lane B610)
            string summary = list.Summary ?? "";
            Ui.Text(e.ListSummary!, summary);
            int lines = n + (note.Length > 0 ? 1 : 0);
            while (e.ListBoxes.Count < lines) AddListLine(e);
            for (int i = 0; i < e.ListBoxes.Count; i++)
            {
                bool on = i < lines;
                Ui.Show(e.ListBoxes[i].parent!, on);
                if (!on) continue;
                bool found = i < n && rows![i].Found;
                e.ListBoxes[i].style.visibility = i < n ? Visibility.Visible : Visibility.Hidden; // the note is no entry (lane B610)
                e.ListBoxes[i].EnableInClassList("pc-mod-list-box-on", found);
                e.ListBoxes[i].style.backgroundColor = found ? new UnityEngine.Color(1f, 1f, 1f, 0.85f) : UnityEngine.Color.clear;
                e.ListTexts[i].EnableInClassList("pc-mod-list-missing", !found);
                e.ListTexts[i].style.opacity = found ? 1f : 0.55f;
                Ui.Text(e.ListTexts[i], i < n ? rows![i].Text : note);
            }
            _relayout = RelayoutFrames; // the card is as tall as its lines
        }

        private static void CaptureHeight(VisualElement inner, ref float cached)
        {
            float h = inner.layout.height;
            if (!float.IsNaN(h) && h > 1f) cached = h;
        }

        private static float NaturalHeight(VisualElement inner, ref float cached, float fallback)
        {
            float h = inner.layout.height;
            if (!float.IsNaN(h) && h > 1f) { cached = h; return h; }
            return cached > 1f ? cached : fallback;
        }

        private void ApplyCardClip()
        {
            float v = _cardAnim.Value;
            if (!_cardAnim.Active && v >= 0.999f)
            {
                Root.style.display = DisplayStyle.Flex;
                Root.style.height = StyleKeyword.Auto;
                Root.style.opacity = 1f;
                Root.style.overflow = Overflow.Visible;
                return;
            }
            if (!_cardAnim.Active && v <= 0.001f)
            {
                Root.style.display = DisplayStyle.None;
                Root.style.height = 0f;
                Root.style.opacity = 0f;
                Root.style.overflow = Overflow.Hidden;
                return;
            }
            float fallback = 62f + (_expanded ? _activeSettings.Count * 46f : 0f);
            float h = NaturalHeight(CardBox, ref _cardHeight, fallback);
            Root.style.display = DisplayStyle.Flex;
            Root.style.overflow = Overflow.Hidden;
            Root.style.height = h * v;
            Root.style.opacity = v;
        }

        private void ApplyDrawerClip()
        {
            float v = _drawerAnim.Value;
            Arrow.style.rotate = new Rotate(Angle.Degrees(v * 90f));
            if (!_drawerAnim.Active && v >= 0.999f)
            {
                DrawerClip.style.display = DisplayStyle.Flex;
                DrawerClip.style.height = StyleKeyword.Auto;
                DrawerClip.style.opacity = 1f;
                DrawerClip.style.overflow = Overflow.Visible;
                return;
            }
            if (!_drawerAnim.Active && v <= 0.001f)
            {
                DrawerClip.style.display = DisplayStyle.None;
                DrawerClip.style.height = 0f;
                DrawerClip.style.opacity = 0f;
                DrawerClip.style.overflow = Overflow.Hidden;
                return;
            }
            float fallback = Math.Max(44f, _activeSettings.Count * 46f + (!_enabled ? 40f : 0f));
            float h = NaturalHeight(_drawerInner, ref _drawerHeight, fallback);
            DrawerClip.style.display = DisplayStyle.Flex;
            DrawerClip.style.overflow = Overflow.Hidden;
            DrawerClip.style.height = h * v;
            DrawerClip.style.opacity = v;
        }

        private void ApplyTick()
        {
            float v = _tickAnim.Value;
            if (!_tickAnim.Active && v <= 0.001f)
            {
                TickMark.style.display = DisplayStyle.None;
                TickMark.style.opacity = 0f;
                return;
            }
            TickMark.style.display = DisplayStyle.Flex;
            TickMark.style.opacity = v;
            float s = 0.25f + 0.75f * v;
            TickMark.style.scale = new Scale(new Vector2(s, s));
        }

        private void ApplyWarnClip()
        {
            float v = _warnAnim.Value;
            if (!_warnAnim.Active && v >= 0.999f)
            {
                WarnClip.style.display = DisplayStyle.Flex;
                WarnClip.style.height = StyleKeyword.Auto;
                WarnClip.style.marginBottom = 6f;
                WarnClip.style.opacity = 1f;
                WarnClip.style.overflow = Overflow.Visible;
                return;
            }
            if (!_warnAnim.Active && v <= 0.001f)
            {
                WarnClip.style.display = DisplayStyle.None;
                WarnClip.style.height = 0f;
                WarnClip.style.marginBottom = 0f;
                WarnClip.style.opacity = 0f;
                WarnClip.style.overflow = Overflow.Hidden;
                return;
            }
            float h = NaturalHeight(WarningLabel, ref _warnHeight, 34f);
            WarnClip.style.display = DisplayStyle.Flex;
            WarnClip.style.overflow = Overflow.Hidden;
            WarnClip.style.height = h * v;
            WarnClip.style.marginBottom = 6f * v;
            WarnClip.style.opacity = v;
        }

        private void ApplyErrorClip()
        {
            float v = _errAnim.Value;
            if (!_errAnim.Active && v >= 0.999f)
            {
                ErrorClip.style.display = DisplayStyle.Flex;
                ErrorClip.style.height = StyleKeyword.Auto;
                ErrorClip.style.opacity = 1f;
                ErrorClip.style.overflow = Overflow.Visible;
                return;
            }
            if (!_errAnim.Active && v <= 0.001f)
            {
                ErrorClip.style.display = DisplayStyle.None;
                ErrorClip.style.height = 0f;
                ErrorClip.style.opacity = 0f;
                ErrorClip.style.overflow = Overflow.Hidden;
                return;
            }
            float h = NaturalHeight(ErrorLabel, ref _errHeight, 26f);
            ErrorClip.style.display = DisplayStyle.Flex;
            ErrorClip.style.overflow = Overflow.Hidden;
            ErrorClip.style.height = h * v;
            ErrorClip.style.opacity = v;
        }

        private void ApplyArrowAppear()
        {
            float v = _arrowAnim.Value;
            if (!_arrowAnim.Active && v <= 0.001f)
            {
                _disclosureGroup.style.display = DisplayStyle.None;
                _disclosureGroup.style.opacity = 0f;
                return;
            }
            _disclosureGroup.style.display = DisplayStyle.Flex;
            _disclosureGroup.style.opacity = v;
        }

        private static void ApplySettingClip(SettingEntry s)
        {
            float v = s.Appear.Value;
            if (!s.Appear.Active && v >= 0.999f)
            {
                s.Clip.style.display = DisplayStyle.Flex;
                s.Clip.style.height = StyleKeyword.Auto;
                s.Clip.style.opacity = 1f;
                s.Clip.style.overflow = Overflow.Visible;
                return;
            }
            if (!s.Appear.Active && v <= 0.001f)
            {
                s.Clip.style.display = DisplayStyle.None;
                s.Clip.style.height = 0f;
                s.Clip.style.opacity = 0f;
                s.Clip.style.overflow = Overflow.Hidden;
                return;
            }
            float h = NaturalHeight(s.Inner, ref s.LastHeight, 44f);
            s.Clip.style.display = DisplayStyle.Flex;
            s.Clip.style.overflow = Overflow.Hidden;
            s.Clip.style.height = h * v;
            s.Clip.style.opacity = v;
        }
    }
}
