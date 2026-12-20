using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using System.Linq;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.HomeAssistant;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.Integrations.Voicemod;
using MasterHub.Core.Localization;
using MasterHub.Core.Models;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;

namespace MasterHub.Avalonia.ViewModels;

public partial class KeyItemViewModel
{

    /// <summary>A symbol and its name: <paramref name="Name"/> is a localization key (Glyph_…) or a text that is the same everywhere.</summary>
    public record IconPreset(string Glyph, string Name)
    {
        public string Label => GlyphText(Name);
    }

    public record IconCategory(string Name, System.Collections.Generic.IReadOnlyList<IconPreset> Icons)
    {
        public string CategoryName => GlyphText(Name);
    }

    private static string GlyphText(string name) => name.StartsWith("Glyph", System.StringComparison.Ordinal)
        ? MasterHub.Core.Localization.LocalizationService.Instance.GetString(name, name)
        : name;

    public static readonly System.Collections.Generic.IReadOnlyList<string> AvailableFontFamilies = GetAvailableFontFamilies();

    private static string[] GetAvailableFontFamilies()
    {
        var curated = new List<string>
        {
            "Segoe UI",
            "Arial",
            "Bahnschrift",
            "Calibri",
            "Cascadia Code",
            "Cascadia Mono",
            "Century Gothic",
            "Comic Sans MS",
            "Consolas",
            "Courier New",
            "Franklin Gothic Medium",
            "Georgia",
            "Impact",
            "Lucida Console",
            "Lucida Sans Unicode",
            "Segoe UI Black",
            "Segoe UI Semibold",
            "Segoe UI Variable Display",
            "Tahoma",
            "Times New Roman",
            "Trebuchet MS",
            "Verdana"
        };

        try
        {
            var systemFonts = SkiaSharp.SKFontManager.Default.GetFontFamilies();
            if (systemFonts != null)
            {
                foreach (var font in systemFonts)
                {
                    if (!string.IsNullOrWhiteSpace(font) && !font.StartsWith('@') && !curated.Contains(font, StringComparer.OrdinalIgnoreCase))
                    {
                        curated.Add(font);
                    }
                }
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        return curated.ToArray();
    }

    public static readonly System.Collections.Generic.IReadOnlyList<IconCategory> CategorizedIcons = new IconCategory[]
    {
        new("GlyphGroup_Symbols", new IconPreset[]
        {
            new("★", "Glyph_StarFull"), new("☆", "Glyph_StarEmpty"), new("✦", "Glyph_Sparkle1"), new("✧", "Glyph_Sparkle2"),
            new("◆", "Glyph_DiamondFull"), new("◇", "Glyph_DiamondEmpty"), new("▲", "Glyph_TriangleUp"), new("▼", "Glyph_TriangleDown"),
            new("◄", "Glyph_TriangleLeft"), new("►", "Glyph_TriangleRight"), new("■", "Glyph_Square"), new("□", "Glyph_SquareEmpty"),
            new("●", "Glyph_CircleFull"), new("○", "Glyph_CircleEmpty"), new("✓", "Glyph_Confirm"), new("✗", "Glyph_Error"),
            new("✕", "Glyph_Cancel"), new("✚", "Plus"), new("✱", "Glyph_Asterisk"), new("⚙", "Glyph_Gear"),
            new("⚡", "Glyph_Lightning"), new("♾", "Glyph_Infinity"), new("⚑", "Glyph_Flag"), new("⚓", "Glyph_Anchor"),
            new("⚔", "Glyph_Swords"), new("🛡", "Glyph_Shield"), new("⚜", "Glyph_Fleur"), new("⚠", "Glyph_Warning"), new("⛔", "Stop")
        }),
        new("GlyphGroup_Arrows", new IconPreset[]
        {
            new("↑", "Glyph_Up"), new("↓", "Glyph_Down"), new("←", "Glyph_Left"), new("→", "Glyph_Right"),
            new("↔", "Glyph_Horizontal"), new("↕", "Glyph_Vertical"), new("↖", "Glyph_UpLeft"), new("↗", "Glyph_UpRight"),
            new("↘", "Glyph_DownRight"), new("↙", "Glyph_DownLeft"), new("↺", "Glyph_Undo"), new("↻", "Glyph_Redo"),
            new("↶", "Glyph_TurnLeft"), new("↷", "Glyph_TurnRight"), new("⇒", "Glyph_DoubleRight"), new("⇐", "Glyph_DoubleLeft"),
            new("»", "Glyph_FastRight"), new("«", "Glyph_FastLeft")
        }),
        new("GlyphGroup_Keys", new IconPreset[]
        {
            new("ESC", "Escape"), new("TAB", "Tab"), new("CTRL", "Control"), new("ALT", "Alt"),
            new("SHIFT", "Shift"), new("ENTER", "Enter"), new("DEL", "Delete"), new("WIN", "Windows"),
            new("F1", "Glyph_KeyF1"), new("F2", "Glyph_KeyF2"), new("F3", "Glyph_KeyF3"), new("F4", "Glyph_KeyF4"),
            new("F5", "Glyph_RefreshF5"), new("F6", "Glyph_KeyF6"), new("F7", "Glyph_KeyF7"), new("F8", "Glyph_KeyF8"),
            new("F9", "Glyph_KeyF9"), new("F10", "Glyph_KeyF10"), new("F11", "Glyph_FullScreenF11"), new("F12", "DevTools F12")
        }),
        new("GlyphGroup_Digits", new IconPreset[]
        {
            new("①", "1"), new("②", "2"), new("③", "3"), new("④", "4"),
            new("⑤", "5"), new("⑥", "6"), new("⑦", "7"), new("⑧", "8"),
            new("⑨", "9"), new("⓪", "0"), new("❶", "Glyph_Dark1"), new("❷", "Glyph_Dark2"),
            new("❸", "Glyph_Dark3"), new("❹", "Glyph_Dark4"), new("❺", "Glyph_Dark5"), new("❻", "Glyph_Dark6")
        }),
        new("GlyphGroup_Media", new IconPreset[]
        {
            new("▶", "Glyph_Play"), new("⏸", "Glyph_Pause"), new("▶⏸", "Play/Pause"), new("■", "Stop"),
            new("⏮", "Glyph_Previous"), new("⏭", "Glyph_Next"), new("⏪", "Glyph_Rewind"), new("⏩", "Glyph_FastForward"),
            new("🔊", "Glyph_Louder"), new("🔉", "Glyph_Quieter"), new("🔈", "Glyph_Quiet"), new("🔇", "Glyph_Mute"),
            new("🎙️", "Glyph_Microphone"), new("🎧", "Glyph_Headphones"), new("🎵", "Glyph_Note"), new("🎶", "Glyph_Music"),
            new("📻", "Radio"), new("🔔", "Glyph_Bell"), new("🔕", "Glyph_NoSound")
        }),
        new("GlyphGroup_Hardware", new IconPreset[]
        {
            new("🎯", "Glyph_DpiTarget"), new("⚡", "Glyph_RateTurbo"), new("🐍", "Razer"),
            new("⌨️", "Glyph_Keyboard"), new("🖱️", "Glyph_Mouse"), new("🎮", "Glyph_PadGame"), new("🕹️", "Glyph_Joystick"),
            new("📊", "Glyph_Usage"), new("🧠", "Glyph_Ram"), new("🌡️", "Glyph_Temperature"), new("🚀", "Boost / Launch"),
            new("💻", "Laptop"), new("🖥️", "Glyph_Monitor"), new("💾", "Glyph_DiskSave"), new("🔋", "Glyph_Battery"),
            new("🔌", "Glyph_Power"), new("⚙️", "Glyph_Settings")
        }),
        new("GlyphGroup_System", new IconPreset[]
        {
            new("🔒", "Glyph_Lock"), new("🔓", "Glyph_Unlock"), new("💤", "Glyph_Sleep"), new("⏻", "Glyph_Power"),
            new("🔄", "Restart"), new("📸", "Screenshot"), new("🧮", "Glyph_Calculator"), new("🌐", "Internet / URL"),
            new("📁", "Folder"), new("📂", "Glyph_OpenFolder"), new("📝", "Glyph_Notepad"), new("📋", "Glyph_PasteText"),
            new("🗑️", "Glyph_Trash"), new("🔍", "Glyph_Search"), new("⏱️", "Glyph_Stopwatch"), new("⏰", "Glyph_Alarm"),
            new("📅", "Glyph_Calendar"), new("🛠️", "Glyph_Tools")
        }),
        new("GlyphGroup_Stream", new IconPreset[]
        {
            new("📡", "Live / Stream"), new("🔴", "Glyph_Recording"), new("📹", "Glyph_Camera"), new("🎬", "Glyph_ObsScene"),
            new("🎭", "Glyph_StudioMode"), new("💬", "Glyph_Chat"), new("🗨️", "Glyph_ChatBubble"), new("📞", "Glyph_Call"),
            new("✋", "Glyph_RaiseHand"), new("⭐", "Glyph_Asterisk"), new("🌟", "Glyph_Subscribe"), new("💥", "Glyph_Explosion"),
            new("💡", "Glyph_LightIdea"), new("🛡️", "Glyph_ModShield"), new("👑", "Glyph_Crown"), new("🏆", "Glyph_Trophy")
        })
    };

    public static readonly System.Collections.Generic.IReadOnlyList<IconPreset> PresetIcons = new IconPreset[]
    {
        new("▶⏸", "Play/Pause"), new("⏭", "Glyph_Next"), new("⏮", "Glyph_Previous"), new("■", "Stop"),
        new("🔊", "Glyph_Louder"), new("🔉", "Glyph_Quieter"), new("🔇", "Glyph_Mute"), new("🎙️", "Glyph_Microphone"),
        new("★", "Glyph_Asterisk"), new("✓", "Glyph_Confirm"), new("✕", "Glyph_Cancel"), new("⚡", "Glyph_Flash"),
        new("↑", "Glyph_Up"), new("↓", "Glyph_Down"), new("←", "Glyph_Left"), new("→", "Glyph_Right"),
        new("🎯", "DPI"), new("🐍", "Razer"), new("🎮", "Glyph_Game"), new("📊", "Glyph_Usage"),
        new("📸", "Glyph_Shot"), new("🌐", "Web"), new("📁", "Folder"), new("🔒", "Glyph_Locked"),
        new("💤", "Glyph_Sleep"), new("⏻", "Glyph_Power"), new("🔄", "Restart"), new("🔴", "REC")
    };

    [RelayCommand]
    public void SetPresetIcon(string glyph)
    {
        if (SelectedEditState == 1)
        {
            ActiveCustomTitle = glyph;
        }
        else
        {
            CustomTitle = glyph;
        }
        OnPropertyChanged(nameof(CurrentEditTitle));
        ActionChangedCallback?.Invoke(this);
    }

    [RelayCommand]
    public void ClearPresetIcon()
    {
        if (SelectedEditState == 1)
        {
            ActiveCustomTitle = "";
        }
        else
        {
            CustomTitle = "";
        }
        OnPropertyChanged(nameof(CurrentEditTitle));
        ActionChangedCallback?.Invoke(this);
    }

    public static System.Collections.Generic.IReadOnlyList<MasterHub.Core.Rendering.ColorStudioHelper.ColorItem> PresetColors =>
        MasterHub.Core.Rendering.ColorStudioHelper.CuratedPalette;

    public void SelectBackgroundColor(string hex)
    {
        if (SelectedEditState == 1)
        {
            ActiveBackgroundColorHex = hex;
        }
        else
        {
            BackgroundColorHex = hex;
        }
        OnPropertyChanged(nameof(CurrentEditBgColor));
    }

    public void SelectTextColor(string hex)
    {
        if (SelectedEditState == 1)
        {
            ActiveTextColorHex = hex;
        }
        else
        {
            TextColorHex = hex;
        }
        OnPropertyChanged(nameof(CurrentEditTitleColor));
    }

    public void SelectSubtitleColor(string hex)
    {
        if (SelectedEditState == 1)
        {
            ActiveSubtitleColorHex = hex;
        }
        else
        {
            SubtitleColorHex = hex;
        }
        OnPropertyChanged(nameof(CurrentEditSubtitleColor));
    }
}
