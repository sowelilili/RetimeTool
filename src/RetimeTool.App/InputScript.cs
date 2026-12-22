using System.Globalization;
using System.Numerics;
using ImGuiNET;

namespace RetimeTool.App;

/// <summary>
/// Made-up mouse and keyboard input for headless runs (<c>--do</c>), one small step a frame, so that
/// the gestures of the real window can be tested without a hand on the mouse. Actions are separated
/// by semicolons: <c>key ctrl+Z</c>, <c>click 300 200</c>, <c>rightclick 300 200</c>,
/// <c>wheel 300 200 -1 shift</c>, <c>drag 300 200 400 200 shift</c>, <c>middledrag ...</c>,
/// <c>type some text</c>, <c>wait 20</c> (frames). Each begins when what the one before it set off
/// has come to its end, however long that takes: when the pictures it asked for are on the screen.
/// </summary>
public sealed class InputScript
{
    /// <summary>One frame's input each; null waits until the app has settled.</summary>
    private readonly Queue<Action<ImGuiIOPtr>?> _frames = new();

    private InputScript()
    {
    }

    public bool IsDone => _frames.Count == 0;

    /// <summary>Set once the files are open and the script may begin.</summary>
    public bool Started { get; set; }

    /// <summary>In the middle of an action, or just at its end.</summary>
    public bool IsActing { get; private set; }

    /// <summary>What the last action set off is over.</summary>
    public bool MayGoOn { get; set; }

    /// <exception cref="FormatException">When an action is not one of the above.</exception>
    public static InputScript Parse(string text)
    {
        var script = new InputScript();
        script._frames.Enqueue(null);
        foreach (string action in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] words = action.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            float Number(int index) => float.Parse(words[index], CultureInfo.InvariantCulture);
            string Modifiers(int index) => index < words.Length ? words[index] : string.Empty;
            try
            {
                switch (words[0])
                {
                    case "key": script.Key(words[1]); break;
                    case "click": script.Press(new Vector2(Number(1), Number(2)), 0, Modifiers(3)); break;
                    case "rightclick": script.Press(new Vector2(Number(1), Number(2)), 1, Modifiers(3)); break;
                    case "wheel": script.Wheel(new Vector2(Number(1), Number(2)), Number(3), Modifiers(4)); break;
                    case "drag": script.Drag(new Vector2(Number(1), Number(2)), new Vector2(Number(3), Number(4)), 0, Modifiers(5)); break;
                    case "middledrag": script.Drag(new Vector2(Number(1), Number(2)), new Vector2(Number(3), Number(4)), 2, Modifiers(5)); break;
                    case "type": script.Frame(io => io.AddInputCharactersUTF8(action[5..])); break;
                    case "wait": script.Wait((int)Number(1)); break;
                    default: throw new FormatException();
                }
            }
            catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException)
            {
                throw new FormatException($"--do does not know \"{action}\"", ex);
            }

            script._frames.Enqueue(null);
        }

        return script;
    }

    /// <summary>Feeds one frame's worth of input.</summary>
    public void Play(ImGuiIOPtr io)
    {
        IsActing = false;
        if (!Started || !_frames.TryPeek(out var frame) || (frame is null && !MayGoOn)) return;
        _frames.Dequeue();
        IsActing = frame is not null;
        frame?.Invoke(io);
    }

    private void Frame(Action<ImGuiIOPtr> input) => _frames.Enqueue(input);

    private void Wait(int frames)
    {
        for (int i = 0; i < frames; i++) Frame(_ => { });
    }

    private void Hold(string modifiers, bool down) => Frame(io =>
    {
        if (modifiers.Contains("ctrl")) io.AddKeyEvent(ImGuiKey.ModCtrl, down);
        if (modifiers.Contains("shift")) io.AddKeyEvent(ImGuiKey.ModShift, down);
    });

    private void Key(string chord)
    {
        int plus = chord.LastIndexOf('+');
        string name = chord[(plus + 1)..], modifiers = plus > 0 ? chord[..plus] : string.Empty;
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) name = "_" + name;
        if (name is "Left" or "Right" or "Up" or "Down") name += "Arrow";
        if (!Enum.TryParse(name, ignoreCase: true, out ImGuiKey key) || key == ImGuiKey.None) throw new FormatException();
        Hold(modifiers, true);
        Frame(io => io.AddKeyEvent(key, true));
        Frame(io => io.AddKeyEvent(key, false));
        Hold(modifiers, false);
    }

    private void Press(Vector2 at, int button, string modifiers) => Drag(at, at, button, modifiers);

    private void Wheel(Vector2 at, float turns, string modifiers)
    {
        Frame(io => io.AddMousePosEvent(at.X, at.Y));
        Hold(modifiers, true);
        Frame(io => io.AddMouseWheelEvent(0, turns));
        Hold(modifiers, false);
    }

    private void Drag(Vector2 from, Vector2 to, int button, string modifiers)
    {
        Frame(io => io.AddMousePosEvent(from.X, from.Y));
        Hold(modifiers, true);
        Wait(1);
        Frame(io => io.AddMouseButtonEvent(button, true));
        for (int i = 1; from != to && i <= 8; i++)
        {
            var at = Vector2.Lerp(from, to, i / 8f);
            Frame(io => io.AddMousePosEvent(at.X, at.Y));
        }

        Wait(1);
        Frame(io => io.AddMouseButtonEvent(button, false));
        Hold(modifiers, false);
    }
}
