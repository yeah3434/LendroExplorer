using System.Windows.Input;
using LendroExplorer.Localization;

namespace LendroExplorer.ViewModels;

public static class GestureText
{
    public static string Format(string gesture)
    {
        if (string.IsNullOrEmpty(gesture))
        {
            return string.Empty;
        }

        return string.Join("+", gesture.Split('+').Select(FormatToken));
    }

    public static bool TryParse(string gesture, out Key key, out ModifierKeys modifiers)
    {
        key = Key.None;
        modifiers = ModifierKeys.None;
        if (string.IsNullOrEmpty(gesture))
        {
            return false;
        }

        foreach (var token in gesture.Split('+'))
        {
            switch (token)
            {
                case "Ctrl":
                    modifiers |= ModifierKeys.Control;
                    break;
                case "Shift":
                    modifiers |= ModifierKeys.Shift;
                    break;
                case "Alt":
                    modifiers |= ModifierKeys.Alt;
                    break;
                case "Wheel":
                    return false;
                default:
                    key = ParseKey(token);
                    break;
            }
        }

        return key != Key.None;
    }

    private static Key ParseKey(string token)
    {
        return token switch
        {
            "Left" => Key.Left,
            "Right" => Key.Right,
            "Up" => Key.Up,
            "Down" => Key.Down,
            "Enter" => Key.Enter,
            "Del" => Key.Delete,
            "Comma" => Key.OemComma,
            "Tab" => Key.Tab,
            "Esc" => Key.Escape,
            "Back" => Key.Back,
            { Length: 1 } when char.IsAsciiLetterUpper(token[0]) => Key.A + (token[0] - 'A'),
            { Length: 1 } when char.IsAsciiDigit(token[0]) => Key.D0 + (token[0] - '0'),
            _ when token.StartsWith('F') && int.TryParse(token.AsSpan(1), out var number) && number is >= 1 and <= 24 => Key.F1 + (number - 1),
            _ => Key.None
        };
    }

    private static string FormatToken(string token)
    {
        return token switch
        {
            "Shift" => Loc.Get("Key_Shift"),
            "Left" => "\u2190",
            "Right" => "\u2192",
            "Up" => "\u2191",
            "Down" => "\u2193",
            "Enter" => Loc.Get("Key_Enter"),
            "Del" => Loc.Get("Key_Delete"),
            "Back" => Loc.Get("Key_Backspace"),
            "Esc" => Loc.Get("Key_Escape"),
            "Wheel" => Loc.Get("Key_Wheel"),
            "Comma" => ",",
            _ => token
        };
    }
}
