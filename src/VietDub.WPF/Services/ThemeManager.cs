using System;
using System.Windows;
using System.Windows.Media;

namespace VietDub.WPF.Services
{
    public enum AppTheme
    {
        Dark,
        Light
    }

    public static class ThemeManager
    {
        public static AppTheme CurrentTheme { get; private set; } = AppTheme.Dark;

        public static event Action<AppTheme>? ThemeChanged;

        public static void ApplyTheme(string? themeName)
        {
            if (string.Equals(themeName, "Light", StringComparison.OrdinalIgnoreCase))
            {
                ApplyTheme(AppTheme.Light);
            }
            else
            {
                ApplyTheme(AppTheme.Dark);
            }
        }

        public static void ApplyTheme(AppTheme theme)
        {
            CurrentTheme = theme;
            var resources = Application.Current.Resources;

            if (theme == AppTheme.Light)
            {
                // Backgrounds
                SetBrush(resources, "BgMain", Color.FromRgb(248, 250, 252));       // #F8FAFC
                SetBrush(resources, "BgCard", Color.FromRgb(255, 255, 255));       // #FFFFFF
                SetBrush(resources, "BgSurface", Color.FromRgb(241, 245, 249));    // #F1F5F9
                SetBrush(resources, "BgPanel", Color.FromRgb(226, 232, 240));      // #E2E8F0
                SetBrush(resources, "BgInput", Color.FromRgb(255, 255, 255));      // #FFFFFF
                SetBrush(resources, "BgPopup", Color.FromRgb(255, 255, 255));      // #FFFFFF
                SetBrush(resources, "BgHover", Color.FromRgb(226, 232, 240));      // #E2E8F0
                SetBrush(resources, "BgDisabled", Color.FromRgb(226, 232, 240));   // #E2E8F0
                SetBrush(resources, "BgStatusBar", Color.FromRgb(226, 232, 240));  // #E2E8F0
                SetBrush(resources, "BgRowAlt", Color.FromRgb(248, 250, 252));     // #F8FAFC
                SetBrush(resources, "BgDark", Color.FromRgb(248, 250, 252));       // Backward compatibility

                // Semantic Banners
                SetBrush(resources, "BgSuccessBanner", Color.FromRgb(236, 253, 245));     // #ECFDF5
                SetBrush(resources, "BorderSuccessBanner", Color.FromRgb(16, 185, 129));  // #10B981
                SetBrush(resources, "TextSuccessTitle", Color.FromRgb(4, 120, 87));       // #047857
                SetBrush(resources, "TextSuccessBanner", Color.FromRgb(6, 95, 70));       // #065F46
                SetBrush(resources, "BgScrollThumb", Color.FromRgb(148, 163, 184));       // #94A3B8
                SetBrush(resources, "BgScrollThumbHover", Color.FromRgb(100, 116, 139));  // #64748B

                // Text
                SetBrush(resources, "TextPrimary", Color.FromRgb(15, 23, 42));     // #0F172A
                SetBrush(resources, "TextSecondary", Color.FromRgb(71, 85, 105));  // #475569
                SetBrush(resources, "TextMuted", Color.FromRgb(100, 116, 139));    // #64748B
                SetBrush(resources, "TextDisabled", Color.FromRgb(148, 163, 184)); // #94A3B8

                // Borders
                SetBrush(resources, "BorderColor", Color.FromRgb(203, 213, 225));  // #CBD5E1
                SetBrush(resources, "BorderLight", Color.FromRgb(226, 232, 240));  // #E2E8F0
                SetBrush(resources, "BorderHover", Color.FromRgb(37, 99, 235));    // #2563EB
                SetBrush(resources, "BorderBrush", Color.FromRgb(203, 213, 225));  // Backward compatibility

                // Accents
                SetBrush(resources, "AccentPrimary", Color.FromRgb(37, 99, 235));      // #2563EB
                SetBrush(resources, "AccentPrimaryHover", Color.FromRgb(29, 78, 216)); // #1D4ED8
                SetBrush(resources, "AccentSuccess", Color.FromRgb(5, 150, 105));      // #059669
                SetBrush(resources, "AccentWarning", Color.FromRgb(217, 119, 6));      // #D97706
                SetBrush(resources, "AccentDanger", Color.FromRgb(220, 38, 38));       // #DC2626
                SetBrush(resources, "AccentInfo", Color.FromRgb(2, 132, 199));         // #0284C7

                // Items Hover/Selection
                SetBrush(resources, "ItemHoverBrush", Color.FromRgb(37, 99, 235));
                SetBrush(resources, "ItemSelectedBrush", Color.FromRgb(29, 78, 216));
                SetBrush(resources, "ItemHoverTextBrush", Color.FromRgb(255, 255, 255));
                SetBrush(resources, "ItemSelectedTextBrush", Color.FromRgb(255, 255, 255));
            }
            else
            {
                // Dark Theme (Mặc định chuẩn hiện đại)
                // Backgrounds
                SetBrush(resources, "BgMain", Color.FromRgb(11, 15, 25));          // #0B0F19
                SetBrush(resources, "BgCard", Color.FromRgb(21, 29, 44));          // #151D2C
                SetBrush(resources, "BgSurface", Color.FromRgb(30, 41, 59));       // #1E293B
                SetBrush(resources, "BgPanel", Color.FromRgb(42, 54, 75));         // #2A364B
                SetBrush(resources, "BgInput", Color.FromRgb(15, 23, 42));         // #0F172A
                SetBrush(resources, "BgPopup", Color.FromRgb(30, 41, 59));         // #1E293B
                SetBrush(resources, "BgHover", Color.FromRgb(51, 65, 85));         // #334155
                SetBrush(resources, "BgDisabled", Color.FromRgb(30, 41, 59));      // #1E293B
                SetBrush(resources, "BgStatusBar", Color.FromRgb(9, 13, 22));      // #090D16
                SetBrush(resources, "BgRowAlt", Color.FromRgb(18, 25, 39));        // #121927
                SetBrush(resources, "BgDark", Color.FromRgb(11, 15, 25));          // Backward compatibility

                // Semantic Banners
                SetBrush(resources, "BgSuccessBanner", Color.FromRgb(6, 78, 59));         // #064E3B
                SetBrush(resources, "BorderSuccessBanner", Color.FromRgb(16, 185, 129));  // #10B981
                SetBrush(resources, "TextSuccessTitle", Color.FromRgb(167, 243, 208));    // #A7F3D0
                SetBrush(resources, "TextSuccessBanner", Color.FromRgb(209, 250, 229));   // #D1FAE5
                SetBrush(resources, "BgScrollThumb", Color.FromRgb(71, 85, 105));         // #475569
                SetBrush(resources, "BgScrollThumbHover", Color.FromRgb(100, 116, 139));  // #64748B

                // Text
                SetBrush(resources, "TextPrimary", Color.FromRgb(248, 250, 252));   // #F8FAFC
                SetBrush(resources, "TextSecondary", Color.FromRgb(148, 163, 184)); // #94A3B8
                SetBrush(resources, "TextMuted", Color.FromRgb(100, 116, 139));     // #64748B
                SetBrush(resources, "TextDisabled", Color.FromRgb(100, 116, 139));  // #64748B

                // Borders
                SetBrush(resources, "BorderColor", Color.FromRgb(51, 65, 85));     // #334155
                SetBrush(resources, "BorderLight", Color.FromRgb(71, 85, 105));    // #475569
                SetBrush(resources, "BorderHover", Color.FromRgb(56, 189, 248));   // #38BDF8
                SetBrush(resources, "BorderBrush", Color.FromRgb(71, 85, 105));    // Backward compatibility

                // Accents
                SetBrush(resources, "AccentPrimary", Color.FromRgb(59, 130, 246));      // #3B82F6
                SetBrush(resources, "AccentPrimaryHover", Color.FromRgb(37, 99, 235)); // #2563EB
                SetBrush(resources, "AccentSuccess", Color.FromRgb(16, 185, 129));     // #10B981
                SetBrush(resources, "AccentWarning", Color.FromRgb(245, 158, 11));     // #F59E0B
                SetBrush(resources, "AccentDanger", Color.FromRgb(239, 68, 68));       // #EF4444
                SetBrush(resources, "AccentInfo", Color.FromRgb(56, 189, 248));        // #38BDF8

                // Items Hover/Selection
                SetBrush(resources, "ItemHoverBrush", Color.FromRgb(37, 99, 235));
                SetBrush(resources, "ItemSelectedBrush", Color.FromRgb(29, 78, 216));
                SetBrush(resources, "ItemHoverTextBrush", Color.FromRgb(255, 255, 255));
                SetBrush(resources, "ItemSelectedTextBrush", Color.FromRgb(255, 255, 255));
            }

            ThemeChanged?.Invoke(CurrentTheme);
        }

        private static void SetBrush(ResourceDictionary resources, string key, Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            resources[key] = brush;
        }
    }
}
