namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Collections.Frozen;
    using System.Collections.Generic;
    using System.Text;

    /// <summary>
    /// Maps macOS Carbon virtual key codes and modifier flags (as stored by Magnet)
    /// to Logi Actions SDK <see cref="VirtualKeyCode"/> and <see cref="ModifierKey"/> values.
    /// </summary>
    internal static class CarbonKeyMap
    {
        // Carbon modifier masks from <Carbon/HIToolbox/Events.h>.
        public const Int32 CarbonCmdKey = 1 << 8;      // 256
        public const Int32 CarbonShiftKey = 1 << 9;    // 512
        public const Int32 CarbonAlphaLock = 1 << 10;  // 1024
        public const Int32 CarbonOptionKey = 1 << 11;  // 2048
        public const Int32 CarbonControlKey = 1 << 12; // 4096

        private const Char ControlGlyph = '⌃';
        private const Char OptionGlyph = '⌥';
        private const Char ShiftGlyph = '⇧';
        private const Char CommandGlyph = '⌘';
        private const Char CapsLockGlyph = '⇪';

        private static readonly FrozenDictionary<Int32, (VirtualKeyCode KeyCode, String Label)> KeyTable =
            new Dictionary<Int32, (VirtualKeyCode, String)>
            {
                // ANSI letters
                [0] = (VirtualKeyCode.KeyA, "A"),
                [1] = (VirtualKeyCode.KeyS, "S"),
                [2] = (VirtualKeyCode.KeyD, "D"),
                [3] = (VirtualKeyCode.KeyF, "F"),
                [4] = (VirtualKeyCode.KeyH, "H"),
                [5] = (VirtualKeyCode.KeyG, "G"),
                [6] = (VirtualKeyCode.KeyZ, "Z"),
                [7] = (VirtualKeyCode.KeyX, "X"),
                [8] = (VirtualKeyCode.KeyC, "C"),
                [9] = (VirtualKeyCode.KeyV, "V"),
                [10] = (VirtualKeyCode.Oem102, "§"),
                [11] = (VirtualKeyCode.KeyB, "B"),
                [12] = (VirtualKeyCode.KeyQ, "Q"),
                [13] = (VirtualKeyCode.KeyW, "W"),
                [14] = (VirtualKeyCode.KeyE, "E"),
                [15] = (VirtualKeyCode.KeyR, "R"),
                [16] = (VirtualKeyCode.KeyY, "Y"),
                [17] = (VirtualKeyCode.KeyT, "T"),
                [31] = (VirtualKeyCode.KeyO, "O"),
                [32] = (VirtualKeyCode.KeyU, "U"),
                [34] = (VirtualKeyCode.KeyI, "I"),
                [35] = (VirtualKeyCode.KeyP, "P"),
                [37] = (VirtualKeyCode.KeyL, "L"),
                [38] = (VirtualKeyCode.KeyJ, "J"),
                [40] = (VirtualKeyCode.KeyK, "K"),
                [45] = (VirtualKeyCode.KeyN, "N"),
                [46] = (VirtualKeyCode.KeyM, "M"),

                // Top-row digits and punctuation
                [18] = (VirtualKeyCode.Key1, "1"),
                [19] = (VirtualKeyCode.Key2, "2"),
                [20] = (VirtualKeyCode.Key3, "3"),
                [21] = (VirtualKeyCode.Key4, "4"),
                [22] = (VirtualKeyCode.Key6, "6"),
                [23] = (VirtualKeyCode.Key5, "5"),
                [24] = (VirtualKeyCode.Equals, "="),
                [25] = (VirtualKeyCode.Key9, "9"),
                [26] = (VirtualKeyCode.Key7, "7"),
                [27] = (VirtualKeyCode.Minus, "-"),
                [28] = (VirtualKeyCode.Key8, "8"),
                [29] = (VirtualKeyCode.Key0, "0"),
                [30] = (VirtualKeyCode.Oem6, "]"),
                [33] = (VirtualKeyCode.Oem4, "["),
                [39] = (VirtualKeyCode.Oem7, "'"),
                [41] = (VirtualKeyCode.Oem1, ";"),
                [42] = (VirtualKeyCode.Oem5, "\\"),
                [43] = (VirtualKeyCode.Comma, ","),
                [44] = (VirtualKeyCode.Oem2, "/"),
                [47] = (VirtualKeyCode.Period, "."),
                [50] = (VirtualKeyCode.Oem3, "`"),

                // Control & navigation keys
                [36] = (VirtualKeyCode.Return, "↩"),
                [48] = (VirtualKeyCode.Tab, "⇥"),
                [49] = (VirtualKeyCode.Space, "Space"),
                [51] = (VirtualKeyCode.Back, "⌫"),
                [53] = (VirtualKeyCode.Escape, "⎋"),
                [114] = (VirtualKeyCode.Help, "Help"),
                [115] = (VirtualKeyCode.Home, "↖"),
                [116] = (VirtualKeyCode.PageUp, "⇞"),
                [117] = (VirtualKeyCode.Delete, "⌦"),
                [119] = (VirtualKeyCode.End, "↘"),
                [121] = (VirtualKeyCode.PageDown, "⇟"),
                [123] = (VirtualKeyCode.ArrowLeft, "←"),
                [124] = (VirtualKeyCode.ArrowRight, "→"),
                [125] = (VirtualKeyCode.ArrowDown, "↓"),
                [126] = (VirtualKeyCode.ArrowUp, "↑"),

                // Keypad
                [65] = (VirtualKeyCode.Decimal, "Num."),
                [67] = (VirtualKeyCode.Multiply, "Num*"),
                [69] = (VirtualKeyCode.Add, "Num+"),
                [71] = (VirtualKeyCode.Clear, "Clear"),
                [75] = (VirtualKeyCode.Divide, "Num/"),
                [76] = (VirtualKeyCode.Return, "⌤"),
                [78] = (VirtualKeyCode.Subtract, "Num-"),
                [81] = (VirtualKeyCode.Equals, "Num="),
                [82] = (VirtualKeyCode.NumPad0, "Num0"),
                [83] = (VirtualKeyCode.NumPad1, "Num1"),
                [84] = (VirtualKeyCode.NumPad2, "Num2"),
                [85] = (VirtualKeyCode.NumPad3, "Num3"),
                [86] = (VirtualKeyCode.NumPad4, "Num4"),
                [87] = (VirtualKeyCode.NumPad5, "Num5"),
                [88] = (VirtualKeyCode.NumPad6, "Num6"),
                [89] = (VirtualKeyCode.NumPad7, "Num7"),
                [91] = (VirtualKeyCode.NumPad8, "Num8"),
                [92] = (VirtualKeyCode.NumPad9, "Num9"),

                // Function keys
                [122] = (VirtualKeyCode.F1, "F1"),
                [120] = (VirtualKeyCode.F2, "F2"),
                [99] = (VirtualKeyCode.F3, "F3"),
                [118] = (VirtualKeyCode.F4, "F4"),
                [96] = (VirtualKeyCode.F5, "F5"),
                [97] = (VirtualKeyCode.F6, "F6"),
                [98] = (VirtualKeyCode.F7, "F7"),
                [100] = (VirtualKeyCode.F8, "F8"),
                [101] = (VirtualKeyCode.F9, "F9"),
                [109] = (VirtualKeyCode.F10, "F10"),
                [103] = (VirtualKeyCode.F11, "F11"),
                [111] = (VirtualKeyCode.F12, "F12"),
                [105] = (VirtualKeyCode.F13, "F13"),
                [107] = (VirtualKeyCode.F14, "F14"),
                [113] = (VirtualKeyCode.F15, "F15"),
                [106] = (VirtualKeyCode.F16, "F16"),
                [64] = (VirtualKeyCode.F17, "F17"),
                [79] = (VirtualKeyCode.F18, "F18"),
                [80] = (VirtualKeyCode.F19, "F19"),
                [90] = (VirtualKeyCode.F20, "F20"),
            }.ToFrozenDictionary();

        public static Boolean TryMap(
            Int32 carbonKeyCode,
            Int32 carbonModifiers,
            out VirtualKeyCode virtualKeyCode,
            out ModifierKey modifierKey,
            out String displayShortcut)
        {
            if (carbonModifiers < 0 || !KeyTable.TryGetValue(carbonKeyCode, out var mapped))
            {
                virtualKeyCode = VirtualKeyCode.None;
                modifierKey = ModifierKey.None;
                displayShortcut = String.Empty;
                return false;
            }

            virtualKeyCode = mapped.KeyCode;
            modifierKey = MapModifiers(carbonModifiers);
            displayShortcut = FormatShortcut(carbonModifiers, mapped.Label);
            return true;
        }

        public static ModifierKey MapModifiers(Int32 carbonModifiers)
        {
            var result = ModifierKey.None;
            if ((carbonModifiers & CarbonControlKey) != 0)
            {
                result |= ModifierKey.Control;
            }

            if ((carbonModifiers & CarbonOptionKey) != 0)
            {
                result |= ModifierKey.Option;
            }

            if ((carbonModifiers & CarbonShiftKey) != 0)
            {
                result |= ModifierKey.Shift;
            }

            if ((carbonModifiers & CarbonCmdKey) != 0)
            {
                result |= ModifierKey.Command;
            }

            if ((carbonModifiers & CarbonAlphaLock) != 0)
            {
                result |= ModifierKey.CapsLock;
            }

            return result;
        }

        private static String FormatShortcut(Int32 carbonModifiers, String keyLabel)
        {
            var sb = new StringBuilder(8);
            if ((carbonModifiers & CarbonControlKey) != 0)
            {
                sb.Append(ControlGlyph);
            }

            if ((carbonModifiers & CarbonOptionKey) != 0)
            {
                sb.Append(OptionGlyph);
            }

            if ((carbonModifiers & CarbonShiftKey) != 0)
            {
                sb.Append(ShiftGlyph);
            }

            if ((carbonModifiers & CarbonCmdKey) != 0)
            {
                sb.Append(CommandGlyph);
            }

            if ((carbonModifiers & CarbonAlphaLock) != 0)
            {
                sb.Append(CapsLockGlyph);
            }

            sb.Append(keyLabel);
            return sb.ToString();
        }
    }
}
