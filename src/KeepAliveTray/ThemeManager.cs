using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace KeepAliveTray
{
    public sealed class ThemePalette
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public bool IsDark { get; set; }
        public Dictionary<string, string> Brushes { get; set; }
        public Dictionary<string, string> Sem { get; set; }

        public ThemePalette(string id, string label, bool isDark)
        {
            Id = id;
            Label = label;
            IsDark = isDark;
            Brushes = new Dictionary<string, string>(StringComparer.Ordinal);
            Sem = new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    public sealed class ThemeManager
    {
        private readonly Dictionary<string, ThemePalette> _themes;
        private readonly Window _window;
        private readonly Dictionary<string, object> _ui;
        public ThemePalette Current { get; private set; }
        public string LastToastKind { get; private set; }

        public ThemeManager(Window window, Dictionary<string, object> ui)
        {
            _window = window;
            _ui = ui;
            _themes = BuildThemes();
            Current = _themes["light-sky"];
            LastToastKind = "info";
        }

        public static SolidColorBrush BrushFromHex(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public void SetDwmThemeMode(bool isDark)
        {
            try
            {
                var helper = new WindowInteropHelper(_window);
                if (helper.Handle != IntPtr.Zero)
                {
                    int val = isDark ? 1 : 0;
                    NativeMethods.DwmSetWindowAttribute(helper.Handle, 20, ref val, 4);
                }
            }
            catch { }
        }

        public void ApplyTheme(
            string themeId,
            AppConfig config,
            string settingsPath,
            string activeTab,
            string logFilter,
            bool persist,
            bool initial,
            Action onRefreshAfterChange)
        {
            if (string.IsNullOrEmpty(themeId) || !_themes.ContainsKey(themeId))
            {
                themeId = "light-sky";
            }
            ThemePalette theme = _themes[themeId];
            Current = theme;
            config.Theme = themeId;

            foreach (var kv in theme.Brushes)
            {
                _window.Resources[kv.Key] = BrushFromHex(kv.Value);
            }

            string ringColor = theme.IsDark ? "#F8FAFC" : "#0F172A";
            string idleRing = theme.Brushes["BorderStrongBrush"];
            var themeBtns = new[]
            {
                new KeyValuePair<string, string>("light-sky", "BtnThemeSky"),
                new KeyValuePair<string, string>("light-warm", "BtnThemeWarm"),
                new KeyValuePair<string, string>("light-mint", "BtnThemeMint"),
                new KeyValuePair<string, string>("light-lavender", "BtnThemeLavender"),
                new KeyValuePair<string, string>("dark-slate", "BtnThemeSlate"),
            };
            foreach (var pair in themeBtns)
            {
                Button btn = GetCtrl<Button>(pair.Value);
                if (btn == null) continue;
                if (pair.Key == themeId)
                {
                    btn.BorderBrush = BrushFromHex(ringColor);
                    btn.BorderThickness = new Thickness(2);
                }
                else
                {
                    btn.BorderBrush = BrushFromHex(idleRing);
                    btn.BorderThickness = new Thickness(1);
                }
            }

            TextBlock txtName = GetCtrl<TextBlock>("TxtThemeName");
            if (txtName != null) txtName.Text = theme.Label;
            SetDwmThemeMode(theme.IsDark);

            UpdateTabButtonsAppearance(activeTab);
            UpdateLogFilterAppearance(logFilter);

            TextBlock toast = GetCtrl<TextBlock>("HeroToast");
            if (toast != null && !string.IsNullOrEmpty(toast.Text))
            {
                ShowHeroToast(toast.Text, LastToastKind);
            }

            if (!initial && onRefreshAfterChange != null)
            {
                onRefreshAfterChange();
            }

            if (persist)
            {
                config.Save(settingsPath);
                ShowHeroToast("已切换配色主题：" + theme.Label, "ok");
            }
        }

        public void UpdateTabButtonsAppearance(string activeTab)
        {
            var b = Current.Brushes;
            var tabs = new[]
            {
                new KeyValuePair<string, string>("overview", "TabBtnOverview"),
                new KeyValuePair<string, string>("plugins", "TabBtnPlugins"),
                new KeyValuePair<string, string>("logs", "TabBtnLogs"),
            };
            foreach (var pair in tabs)
            {
                Button btn = GetCtrl<Button>(pair.Value);
                if (btn == null) continue;
                bool isActive = string.Equals(pair.Key, activeTab, StringComparison.Ordinal);
                if (isActive)
                {
                    btn.Background = BrushFromHex(b["TabActiveBgBrush"]);
                    btn.Foreground = BrushFromHex(b["TabActiveTextBrush"]);
                    btn.FontWeight = FontWeights.SemiBold;
                }
                else
                {
                    btn.Background = Brushes.Transparent;
                    btn.Foreground = BrushFromHex(b["TextSecondaryBrush"]);
                    btn.FontWeight = FontWeights.Normal;
                }
            }
        }

        public void UpdateLogFilterAppearance(string logFilter)
        {
            var b = Current.Brushes;
            var filters = new[]
            {
                new KeyValuePair<string, string>("all", "BtnLogFilterAll"),
                new KeyValuePair<string, string>("ping", "BtnLogFilterPing"),
                new KeyValuePair<string, string>("req", "BtnLogFilterReq"),
                new KeyValuePair<string, string>("err", "BtnLogFilterErr"),
            };
            foreach (var pair in filters)
            {
                Button btn = GetCtrl<Button>(pair.Value);
                if (btn == null) continue;
                if (string.Equals(pair.Key, logFilter, StringComparison.Ordinal))
                {
                    btn.Background = BrushFromHex(b["AccentBrush"]);
                    btn.Foreground = BrushFromHex(b["AccentTextBrush"]);
                }
                else
                {
                    btn.Background = BrushFromHex(b["ChipBgBrush"]);
                    btn.Foreground = BrushFromHex(b["TextSecondaryBrush"]);
                }
            }
        }

        public void ShowHeroToast(string message, string kind)
        {
            LastToastKind = string.IsNullOrEmpty(kind) ? "info" : kind;
            var sem = Current.Sem;
            string hex;
            switch (LastToastKind)
            {
                case "ok": hex = sem["okFg"]; break;
                case "warn": hex = sem["warnFg"]; break;
                case "err": hex = sem["errFg"]; break;
                default: hex = sem["infoFg"]; break;
            }
            TextBlock toast = GetCtrl<TextBlock>("HeroToast");
            if (toast != null)
            {
                toast.Text = message ?? string.Empty;
                toast.Foreground = BrushFromHex(hex);
            }
        }

        public void ShowPluginToast(string message, bool isError)
        {
            Border bd = GetCtrl<Border>("PluginToastBorder");
            TextBlock tb = GetCtrl<TextBlock>("PluginToastText");
            if (bd == null || tb == null) return;
            if (string.IsNullOrEmpty(message))
            {
                bd.Visibility = Visibility.Collapsed;
                return;
            }
            var sem = Current.Sem;
            if (isError)
            {
                bd.Background = BrushFromHex(sem["errBg"]);
                bd.BorderBrush = BrushFromHex(sem["errBd"]);
                tb.Foreground = BrushFromHex(sem["errFg"]);
            }
            else
            {
                bd.Background = BrushFromHex(sem["infoBg"]);
                bd.BorderBrush = BrushFromHex(sem["infoBd"]);
                tb.Foreground = BrushFromHex(sem["infoFg"]);
            }
            tb.Text = message;
            bd.Visibility = Visibility.Visible;
        }

        private T GetCtrl<T>(string name) where T : class
        {
            object obj;
            return _ui.TryGetValue(name, out obj) ? obj as T : null;
        }

        private static Dictionary<string, ThemePalette> BuildThemes()
        {
            var map = new Dictionary<string, ThemePalette>(StringComparer.Ordinal);

            var sky = new ThemePalette("light-sky", "晴空浅白", false);
            sky.Brushes["BgCanvasBrush"] = "#F3F6FB";
            sky.Brushes["BgHeaderBrush"] = "#FFFFFF";
            sky.Brushes["BgCardBrush"] = "#FFFFFF";
            sky.Brushes["BgCardAltBrush"] = "#EDF2F8";
            sky.Brushes["BgInputBrush"] = "#F8FAFC";
            sky.Brushes["BgLogBrush"] = "#F8FAFC";
            sky.Brushes["BorderSubtleBrush"] = "#E2E8F0";
            sky.Brushes["BorderStrongBrush"] = "#CBD5E1";
            sky.Brushes["TextPrimaryBrush"] = "#0F172A";
            sky.Brushes["TextSecondaryBrush"] = "#475569";
            sky.Brushes["TextMutedBrush"] = "#64748B";
            sky.Brushes["TextLogBrush"] = "#1E293B";
            sky.Brushes["BtnBgBrush"] = "#EEF2F7";
            sky.Brushes["BtnHoverBrush"] = "#E2E8F0";
            sky.Brushes["BtnPressedBrush"] = "#CBD5E1";
            sky.Brushes["BtnTextBrush"] = "#1E293B";
            sky.Brushes["ChipBgBrush"] = "#F1F5F9";
            sky.Brushes["AccentBrush"] = "#0284C7";
            sky.Brushes["AccentHoverBrush"] = "#0EA5E9";
            sky.Brushes["AccentPressedBrush"] = "#0369A1";
            sky.Brushes["AccentBorderBrush"] = "#0284C7";
            sky.Brushes["AccentTextBrush"] = "#FFFFFF";
            sky.Brushes["BadgeH2BgBrush"] = "#E0F2FE";
            sky.Brushes["BadgeH2TextBrush"] = "#0369A1";
            sky.Brushes["TabActiveBgBrush"] = "#FFFFFF";
            sky.Brushes["TabActiveTextBrush"] = "#0F172A";
            sky.Brushes["SparkStrokeBrush"] = "#0284C7";
            sky.Brushes["ScrollThumbBrush"] = "#CBD5E1";
            sky.Brushes["WinHoverBgBrush"] = "#F1F5F9";
            sky.Brushes["CheckboxBgBrush"] = "#FFFFFF";
            sky.Brushes["CheckboxBorderBrush"] = "#CBD5E1";
            sky.Sem["okDot"] = "#10B981"; sky.Sem["okBg"] = "#ECFDF5"; sky.Sem["okBd"] = "#A7F3D0"; sky.Sem["okFg"] = "#047857";
            sky.Sem["warnDot"] = "#F59E0B"; sky.Sem["warnBg"] = "#FFFBEB"; sky.Sem["warnBd"] = "#FDE68A"; sky.Sem["warnFg"] = "#B45309";
            sky.Sem["errDot"] = "#E11D48"; sky.Sem["errBg"] = "#FFF1F2"; sky.Sem["errBd"] = "#FECDD3"; sky.Sem["errFg"] = "#BE123C";
            sky.Sem["infoDot"] = "#0284C7"; sky.Sem["infoBg"] = "#E0F2FE"; sky.Sem["infoBd"] = "#BAE6FD"; sky.Sem["infoFg"] = "#0369A1";
            sky.Sem["mcpBg"] = "#EEF2FF"; sky.Sem["mcpBd"] = "#C7D2FE"; sky.Sem["mcpFg"] = "#4338CA";
            sky.Sem["mutedBg"] = "#F1F5F9"; sky.Sem["mutedBd"] = "#E2E8F0"; sky.Sem["mutedFg"] = "#475569";
            map[sky.Id] = sky;

            var warm = new ThemePalette("light-warm", "晨光暖杏", false);
            warm.Brushes["BgCanvasBrush"] = "#F9F6F2";
            warm.Brushes["BgHeaderBrush"] = "#FFFFFF";
            warm.Brushes["BgCardBrush"] = "#FFFFFF";
            warm.Brushes["BgCardAltBrush"] = "#F3EDE6";
            warm.Brushes["BgInputBrush"] = "#FCFBF9";
            warm.Brushes["BgLogBrush"] = "#FCFBF9";
            warm.Brushes["BorderSubtleBrush"] = "#E8DFD5";
            warm.Brushes["BorderStrongBrush"] = "#D6C9BB";
            warm.Brushes["TextPrimaryBrush"] = "#1C1917";
            warm.Brushes["TextSecondaryBrush"] = "#57534E";
            warm.Brushes["TextMutedBrush"] = "#78716C";
            warm.Brushes["TextLogBrush"] = "#292524";
            warm.Brushes["BtnBgBrush"] = "#F5EFE8";
            warm.Brushes["BtnHoverBrush"] = "#EAE0D5";
            warm.Brushes["BtnPressedBrush"] = "#DDD0C1";
            warm.Brushes["BtnTextBrush"] = "#292524";
            warm.Brushes["ChipBgBrush"] = "#F7F2EC";
            warm.Brushes["AccentBrush"] = "#C94A32";
            warm.Brushes["AccentHoverBrush"] = "#DF5B42";
            warm.Brushes["AccentPressedBrush"] = "#A83923";
            warm.Brushes["AccentBorderBrush"] = "#C94A32";
            warm.Brushes["AccentTextBrush"] = "#FFFFFF";
            warm.Brushes["BadgeH2BgBrush"] = "#FFEDD5";
            warm.Brushes["BadgeH2TextBrush"] = "#C2410C";
            warm.Brushes["TabActiveBgBrush"] = "#FFFFFF";
            warm.Brushes["TabActiveTextBrush"] = "#1C1917";
            warm.Brushes["SparkStrokeBrush"] = "#EA580C";
            warm.Brushes["ScrollThumbBrush"] = "#D6C9BB";
            warm.Brushes["WinHoverBgBrush"] = "#F5EFE8";
            warm.Brushes["CheckboxBgBrush"] = "#FFFFFF";
            warm.Brushes["CheckboxBorderBrush"] = "#D6C9BB";
            warm.Sem["okDot"] = "#16A34A"; warm.Sem["okBg"] = "#F0FDF4"; warm.Sem["okBd"] = "#BBF7D0"; warm.Sem["okFg"] = "#15803D";
            warm.Sem["warnDot"] = "#D97706"; warm.Sem["warnBg"] = "#FFFBEB"; warm.Sem["warnBd"] = "#FDE68A"; warm.Sem["warnFg"] = "#B45309";
            warm.Sem["errDot"] = "#DC2626"; warm.Sem["errBg"] = "#FEF2F2"; warm.Sem["errBd"] = "#FECACA"; warm.Sem["errFg"] = "#B91C1C";
            warm.Sem["infoDot"] = "#EA580C"; warm.Sem["infoBg"] = "#FFF7ED"; warm.Sem["infoBd"] = "#FED7AA"; warm.Sem["infoFg"] = "#C2410C";
            warm.Sem["mcpBg"] = "#FEF3C7"; warm.Sem["mcpBd"] = "#FDE68A"; warm.Sem["mcpFg"] = "#92400E";
            warm.Sem["mutedBg"] = "#F5F5F4"; warm.Sem["mutedBd"] = "#E7E5E4"; warm.Sem["mutedFg"] = "#57534E";
            map[warm.Id] = warm;

            var mint = new ThemePalette("light-mint", "浅雾青瓷", false);
            mint.Brushes["BgCanvasBrush"] = "#F1F7F5";
            mint.Brushes["BgHeaderBrush"] = "#FFFFFF";
            mint.Brushes["BgCardBrush"] = "#FFFFFF";
            mint.Brushes["BgCardAltBrush"] = "#E6F1EE";
            mint.Brushes["BgInputBrush"] = "#F7FBFA";
            mint.Brushes["BgLogBrush"] = "#F7FBFA";
            mint.Brushes["BorderSubtleBrush"] = "#D7E7E2";
            mint.Brushes["BorderStrongBrush"] = "#BDD5CE";
            mint.Brushes["TextPrimaryBrush"] = "#0F2420";
            mint.Brushes["TextSecondaryBrush"] = "#44635C";
            mint.Brushes["TextMutedBrush"] = "#64857D";
            mint.Brushes["TextLogBrush"] = "#16332D";
            mint.Brushes["BtnBgBrush"] = "#EAF3F0";
            mint.Brushes["BtnHoverBrush"] = "#DCEAE5";
            mint.Brushes["BtnPressedBrush"] = "#CBE0D9";
            mint.Brushes["BtnTextBrush"] = "#13302A";
            mint.Brushes["ChipBgBrush"] = "#EFF6F4";
            mint.Brushes["AccentBrush"] = "#0D9488";
            mint.Brushes["AccentHoverBrush"] = "#14B8A6";
            mint.Brushes["AccentPressedBrush"] = "#0F766E";
            mint.Brushes["AccentBorderBrush"] = "#0D9488";
            mint.Brushes["AccentTextBrush"] = "#FFFFFF";
            mint.Brushes["BadgeH2BgBrush"] = "#CCFBF1";
            mint.Brushes["BadgeH2TextBrush"] = "#0F766E";
            mint.Brushes["TabActiveBgBrush"] = "#FFFFFF";
            mint.Brushes["TabActiveTextBrush"] = "#0F2420";
            mint.Brushes["SparkStrokeBrush"] = "#0D9488";
            mint.Brushes["ScrollThumbBrush"] = "#BDD5CE";
            mint.Brushes["WinHoverBgBrush"] = "#EAF3F0";
            mint.Brushes["CheckboxBgBrush"] = "#FFFFFF";
            mint.Brushes["CheckboxBorderBrush"] = "#BDD5CE";
            mint.Sem["okDot"] = "#10B981"; mint.Sem["okBg"] = "#ECFDF5"; mint.Sem["okBd"] = "#A7F3D0"; mint.Sem["okFg"] = "#047857";
            mint.Sem["warnDot"] = "#F59E0B"; mint.Sem["warnBg"] = "#FFFBEB"; mint.Sem["warnBd"] = "#FDE68A"; mint.Sem["warnFg"] = "#B45309";
            mint.Sem["errDot"] = "#E11D48"; mint.Sem["errBg"] = "#FFF1F2"; mint.Sem["errBd"] = "#FECDD3"; mint.Sem["errFg"] = "#BE123C";
            mint.Sem["infoDot"] = "#0D9488"; mint.Sem["infoBg"] = "#CCFBF1"; mint.Sem["infoBd"] = "#99F6E4"; mint.Sem["infoFg"] = "#0F766E";
            mint.Sem["mcpBg"] = "#E0F2FE"; mint.Sem["mcpBd"] = "#BAE6FD"; mint.Sem["mcpFg"] = "#0369A1";
            mint.Sem["mutedBg"] = "#EFF6F4"; mint.Sem["mutedBd"] = "#D7E7E2"; mint.Sem["mutedFg"] = "#44635C";
            map[mint.Id] = mint;

            var lav = new ThemePalette("light-lavender", "丁香浅紫", false);
            lav.Brushes["BgCanvasBrush"] = "#F5F3FA";
            lav.Brushes["BgHeaderBrush"] = "#FFFFFF";
            lav.Brushes["BgCardBrush"] = "#FFFFFF";
            lav.Brushes["BgCardAltBrush"] = "#EDEAF6";
            lav.Brushes["BgInputBrush"] = "#FAF9FD";
            lav.Brushes["BgLogBrush"] = "#FAF9FD";
            lav.Brushes["BorderSubtleBrush"] = "#E2DDF0";
            lav.Brushes["BorderStrongBrush"] = "#CCC4E3";
            lav.Brushes["TextPrimaryBrush"] = "#1E1B2E";
            lav.Brushes["TextSecondaryBrush"] = "#524C6B";
            lav.Brushes["TextMutedBrush"] = "#756F91";
            lav.Brushes["TextLogBrush"] = "#2B2640";
            lav.Brushes["BtnBgBrush"] = "#EFEBF8";
            lav.Brushes["BtnHoverBrush"] = "#E3DCF3";
            lav.Brushes["BtnPressedBrush"] = "#D4C9EC";
            lav.Brushes["BtnTextBrush"] = "#27223B";
            lav.Brushes["ChipBgBrush"] = "#F4F1FA";
            lav.Brushes["AccentBrush"] = "#7C3AED";
            lav.Brushes["AccentHoverBrush"] = "#8B5CF6";
            lav.Brushes["AccentPressedBrush"] = "#6D28D9";
            lav.Brushes["AccentBorderBrush"] = "#7C3AED";
            lav.Brushes["AccentTextBrush"] = "#FFFFFF";
            lav.Brushes["BadgeH2BgBrush"] = "#EDE9FE";
            lav.Brushes["BadgeH2TextBrush"] = "#6D28D9";
            lav.Brushes["TabActiveBgBrush"] = "#FFFFFF";
            lav.Brushes["TabActiveTextBrush"] = "#1E1B2E";
            lav.Brushes["SparkStrokeBrush"] = "#7C3AED";
            lav.Brushes["ScrollThumbBrush"] = "#CCC4E3";
            lav.Brushes["WinHoverBgBrush"] = "#F1EEF9";
            lav.Brushes["CheckboxBgBrush"] = "#FFFFFF";
            lav.Brushes["CheckboxBorderBrush"] = "#CCC4E3";
            lav.Sem["okDot"] = "#10B981"; lav.Sem["okBg"] = "#ECFDF5"; lav.Sem["okBd"] = "#A7F3D0"; lav.Sem["okFg"] = "#047857";
            lav.Sem["warnDot"] = "#F59E0B"; lav.Sem["warnBg"] = "#FFFBEB"; lav.Sem["warnBd"] = "#FDE68A"; lav.Sem["warnFg"] = "#B45309";
            lav.Sem["errDot"] = "#E11D48"; lav.Sem["errBg"] = "#FFF1F2"; lav.Sem["errBd"] = "#FECDD3"; lav.Sem["errFg"] = "#BE123C";
            lav.Sem["infoDot"] = "#7C3AED"; lav.Sem["infoBg"] = "#EDE9FE"; lav.Sem["infoBd"] = "#DDD6FE"; lav.Sem["infoFg"] = "#6D28D9";
            lav.Sem["mcpBg"] = "#E0E7FF"; lav.Sem["mcpBd"] = "#C7D2FE"; lav.Sem["mcpFg"] = "#4338CA";
            lav.Sem["mutedBg"] = "#F4F1FA"; lav.Sem["mutedBd"] = "#E2DDF0"; lav.Sem["mutedFg"] = "#524C6B";
            map[lav.Id] = lav;

            var dark = new ThemePalette("dark-slate", "深夜石板", true);
            dark.Brushes["BgCanvasBrush"] = "#161B22";
            dark.Brushes["BgHeaderBrush"] = "#1B212A";
            dark.Brushes["BgCardBrush"] = "#1F2630";
            dark.Brushes["BgCardAltBrush"] = "#262F3B";
            dark.Brushes["BgInputBrush"] = "#131820";
            dark.Brushes["BgLogBrush"] = "#11161D";
            dark.Brushes["BorderSubtleBrush"] = "#303947";
            dark.Brushes["BorderStrongBrush"] = "#3E495B";
            dark.Brushes["TextPrimaryBrush"] = "#E6EDF3";
            dark.Brushes["TextSecondaryBrush"] = "#9AA6B8";
            dark.Brushes["TextMutedBrush"] = "#768396";
            dark.Brushes["TextLogBrush"] = "#D2DCE8";
            dark.Brushes["BtnBgBrush"] = "#28313E";
            dark.Brushes["BtnHoverBrush"] = "#323D4D";
            dark.Brushes["BtnPressedBrush"] = "#202732";
            dark.Brushes["BtnTextBrush"] = "#E6EDF3";
            dark.Brushes["ChipBgBrush"] = "#232B37";
            dark.Brushes["AccentBrush"] = "#3B82F6";
            dark.Brushes["AccentHoverBrush"] = "#60A5FA";
            dark.Brushes["AccentPressedBrush"] = "#2563EB";
            dark.Brushes["AccentBorderBrush"] = "#3B82F6";
            dark.Brushes["AccentTextBrush"] = "#FFFFFF";
            dark.Brushes["BadgeH2BgBrush"] = "#1E3A5F";
            dark.Brushes["BadgeH2TextBrush"] = "#93C5FD";
            dark.Brushes["TabActiveBgBrush"] = "#313B4A";
            dark.Brushes["TabActiveTextBrush"] = "#F0F6FC";
            dark.Brushes["SparkStrokeBrush"] = "#60A5FA";
            dark.Brushes["ScrollThumbBrush"] = "#445063";
            dark.Brushes["WinHoverBgBrush"] = "#2B3442";
            dark.Brushes["CheckboxBgBrush"] = "#131820";
            dark.Brushes["CheckboxBorderBrush"] = "#445063";
            dark.Sem["okDot"] = "#3FB950"; dark.Sem["okBg"] = "#142921"; dark.Sem["okBd"] = "#23533B"; dark.Sem["okFg"] = "#7EE787";
            dark.Sem["warnDot"] = "#D29922"; dark.Sem["warnBg"] = "#2B2214"; dark.Sem["warnBd"] = "#6E4C1B"; dark.Sem["warnFg"] = "#F2CC60";
            dark.Sem["errDot"] = "#F85149"; dark.Sem["errBg"] = "#2D1719"; dark.Sem["errBd"] = "#73262A"; dark.Sem["errFg"] = "#FFA198";
            dark.Sem["infoDot"] = "#58A6FF"; dark.Sem["infoBg"] = "#17283D"; dark.Sem["infoBd"] = "#264F78"; dark.Sem["infoFg"] = "#93C5FD";
            dark.Sem["mcpBg"] = "#1E2544"; dark.Sem["mcpBd"] = "#3B4882"; dark.Sem["mcpFg"] = "#B4C6FC";
            dark.Sem["mutedBg"] = "#242C38"; dark.Sem["mutedBd"] = "#353F4E"; dark.Sem["mutedFg"] = "#9AA6B8";
            map[dark.Id] = dark;

            return map;
        }
    }
}
