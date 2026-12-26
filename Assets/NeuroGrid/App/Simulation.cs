using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>
  /// Something in the world that the simulation can find by its texts. A Pointable can implement this and name everything it stands for.
  /// Boards do not need it, their buttons are found anyway.
  /// </summary>
  public interface INamed {
    /// <summary>Calls `tell` with a text and where to point at it, for everything that can be seen right now.</summary>
    void Names(Action<string, Vector3> tell);
  }

  /// <summary>
  /// Plays a user without a headset, for tests: reads the file in the environment variable NEUROGRID_SCRIPT, one JSON object per line, also
  /// those that are added while it runs. One line per frame, in order. Never turns OpenXR on. With --desktop it moves a mouse and a keyboard
  /// of its own instead of head and hands, and leaves the real ones alone.
  ///
  /// {"head":[x,y,z,yaw,pitch],"left":{"at":[x,y,z,yaw,pitch],"trigger":1,"grip":1,"stick":[x,y],"primary":true,"secondary":true,"menu":true,"click":true},"right":null}
  ///   relative to the rig; what is left out stays, null takes a hand away, and hands without "at" go along with the head
  /// {"look":[yaw,pitch]}  {"walk":[x,z,yaw]}  {"wait":seconds}  {"settings":{"LeftHanded":true}}
  /// {"point":"text","hand":"left"}  {"click":"text"}  {"grab":"text"}  {"release":true} lets go of everything
  /// {"key":"ctrl+c"}  {"type":"text"}  {"mouse":[x,y],"left":true,"right":true,"middle":true,"wheel":1} from the upper left corner, up to 1
  /// {"shot":"file.png","size":[w,h],"from":[x,y,z,yaw,pitch]}  {"state":"file.json"}  {"do":"name", ...}  {"quit":true}
  /// </summary>
  public static class Simulation {
    const float ClickSeconds = 0.2f;

    static readonly string script = Environment.GetEnvironmentVariable("NEUROGRID_SCRIPT");
    public static bool Active => !string.IsNullOrEmpty(script);

    static readonly Dictionary<string, Action<JObject>> hooks = new Dictionary<string, Action<JObject>>();
    static readonly Dictionary<string, Func<JToken>> reports = new Dictionary<string, Func<JToken>>();
    static readonly ConcurrentQueue<JObject> lines = new ConcurrentQueue<JObject>();
    static readonly Vector3 Resting = new Vector3(0.2f, -0.32f, 0.32f);

    static Rig rig;
    static Camera_ camera;
    static IEnumerator steps;
    static float wait;
    static readonly HandInput[] inputs = { new HandInput { Present = true }, new HandInput { Present = true } };
    /// <summary>Hands that were put somewhere stay there, the others go along with the head.</summary>
    static readonly bool[] placed = new bool[2];
    static Mouse mouse;
    static Keyboard keyboard;
    static MouseState mouseState;
    static int problems;
    static string lastProblem;
    static float slowest;
    static int frames;
    static double since;

    /// <summary>Adds a command of a part: {"do":"name", ...} calls it with the whole line. Does nothing without a script.</summary>
    public static void On(string name, Action<JObject> action) => hooks[name] = action;
    /// <summary>Adds something to what {"state":...} writes.</summary>
    public static void Report(string name, Func<JToken> what) => reports[name] = what;

    internal static void Begin(Rig of) {
      rig = of;
      if (!Active) return;
      camera = new GameObject("Simulation").AddComponent<Camera_>();
      Application.logMessageReceived += Heard;
      InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
      // Whoever works at the computer meanwhile does not take part.
      foreach (var device in InputSystem.devices.ToArray()) if (device is Mouse || device is Keyboard || device is Pen || device is Touchscreen) InputSystem.DisableDevice(device);
      mouse = InputSystem.AddDevice<Mouse>("Maus der Simulation");
      keyboard = InputSystem.AddDevice<Keyboard>("Tastatur der Simulation");
      mouse.MakeCurrent();
      keyboard.MakeCurrent();
      if (rig.Mode == RigMode.Simulated) {
        rig.Head.localPosition = new Vector3(0, 1.62f, 0);
        Rest();
      }
      new Thread(Read) { IsBackground = true, Name = "Simulation" }.Start();
    }

    internal static void End() {
      Application.logMessageReceived -= Heard;
      if (camera) Object.Destroy(camera.gameObject);
      rig = null;
    }

    static void Heard(string text, string trace, LogType type) {
      if (type == LogType.Log || type == LogType.Warning) return;
      problems++;
      lastProblem = text;
    }

    static void Read() {
      long read = 0;
      var rest = new List<byte>();
      while (rig != null && !Main.Ending) {
        try {
          using var file = new FileStream(script, FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
          if (file.Length > read) {
            file.Position = read;
            var some = new byte[file.Length - read];
            var got = file.Read(some, 0, some.Length);
            read += got;
            for (var i = 0; i < got; i++) {
              if (some[i] != '\n') {
                rest.Add(some[i]);
                continue;
              }
              var line = Encoding.UTF8.GetString(rest.ToArray()).Trim('\r', ' ', '\uFEFF');
              rest.Clear();
              if (line != "") Take(line);
            }
          }
        } catch (IOException) {
          // Someone is writing to it right now.
        }
        Thread.Sleep(20);
      }
    }

    static void Take(string line) {
      try {
        lines.Enqueue(JObject.Parse(line));
      } catch (JsonException error) {
        Main.Post(() => Debug.LogError("Simulation: " + line + ": " + error.Message));
      }
    }

    // --- One frame ---

    internal static void Update(float dt) {
      if (!Active) return;
      if (since == 0) since = Time.realtimeSinceStartupAsDouble;
      frames++;
      slowest = Mathf.Max(slowest, Time.unscaledDeltaTime);
      wait -= dt;
      if (wait <= 0) Step();
      if (rig == null || rig.Mode != RigMode.Simulated) return;
      rig.Left.Take(inputs[0]);
      rig.Right.Take(inputs[1]);
    }

    static void Step() {
      wait = 0;
      try {
        if (steps == null) {
          if (!lines.TryDequeue(out var line)) return;
          steps = Do(line);
        }
        if (steps.MoveNext()) wait = steps.Current is float seconds ? seconds : 0;
        else steps = null;
      } catch (Exception error) {
        steps = null;
        Debug.LogException(error);
      }
    }

    static Hand HandOf(JObject line) => (string)line["hand"] switch { "left" => rig.Left, "right" => rig.Right, _ => rig.Main };
    static ref HandInput Input(Hand hand) => ref inputs[hand.Left ? 0 : 1];

    static IEnumerator Do(JObject line) {
      if (line["wait"] is { } seconds) yield return (float)seconds;
      if (line["settings"] is JObject settings) Set(settings);
      if (line["head"] is { } head) {
        rig.Head.SetLocalPositionAndRotation(At(head), Turned(head));
        Rest();
      }
      if (line["look"] is { } look) {
        rig.Head.localRotation = Quaternion.Euler((float)look[1], (float)look[0], 0);
        Rest();
      }
      if (line["walk"] is { } walk) {
        rig.PlaceUser(new Vector3((float)walk[0], rig.Room.position.y, (float)walk[1]), (float)walk[2]);
        Rest();
      }
      if (line["mouse"] is { } to) {
        MoveMouse(new Vector2((float)to[0], 1 - (float)to[1]));
        Press(line);
      } else if (rig.Desktop && (line["left"] ?? line["right"] ?? line["middle"] ?? line["wheel"]) != null) Press(line);
      else {
        if (line.ContainsKey("left")) Use(rig.Left, line["left"]);
        if (line.ContainsKey("right")) Use(rig.Right, line["right"]);
      }
      if (line["point"] is { } aim) Point(HandOf(line), (string)aim);
      if (line["click"] is { Type: JTokenType.String } wanted) {
        for (var each = Click(HandOf(line), (string)wanted); each.MoveNext();) yield return each.Current;
      }
      if (line["grab"] is { } thing) {
        Point(HandOf(line), (string)thing);
        yield return ClickSeconds;
        Input(HandOf(line)).Grip = 1;
        Button(MouseButton.Middle, true);
      }
      if (line["release"] is { }) {
        for (var i = 0; i < 2; i++) (inputs[i].Trigger, inputs[i].Grip, inputs[i].Stick) = (0, 0, default);
        Button(MouseButton.Left, false);
        Button(MouseButton.Middle, false);
      }
      if (line["key"] is { } key) {
        var pressed = Keys((string)key);
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(pressed));
        yield return null;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        yield return null;
      }
      if (line["hold"] is { } held) InputSystem.QueueStateEvent(keyboard, new KeyboardState((string)held == "" ? new Key[0] : Keys((string)held)));
      if (line["type"] is { } text) {
        foreach (var letter in (string)text) InputSystem.QueueTextEvent(keyboard, letter);
        yield return null;
      }
      if (line["do"] is { } name) {
        if (hooks.TryGetValue((string)name, out var action)) action(line);
        else Debug.LogError("Simulation: keinen Befehl " + name);
      }
      if (line["shot"] is { } file) {
        camera.Shoot(line);
        // Drawn at the end of this frame.
        yield return null;
      }
      if (line["state"] is { } target) Save((string)target, Encoding.UTF8.GetBytes(State().ToString()));
      if (line["quit"] is { }) Main.Quit();
    }

    static Vector3 At(JToken at) => new Vector3((float)at[0], (float)at[1], (float)at[2]);
    static Quaternion Turned(JToken at) => Quaternion.Euler(((JArray)at).Count > 4 ? (float)at[4] : 0, ((JArray)at).Count > 3 ? (float)at[3] : 0, 0);

    static void Use(Hand hand, JToken state) {
      ref var input = ref Input(hand);
      input.Present = state.Type == JTokenType.Object;
      if (!input.Present) {
        input = default;
        return;
      }
      if (state["at"] is { } at) {
        placed[hand.Left ? 0 : 1] = true;
        hand.Place(At(at), Turned(at));
      }
      static void Read<T>(JToken from, ref T to) {
        if (from != null) to = from.Type == JTokenType.Boolean && typeof(T) == typeof(float) ? (T)(object)((bool)from ? 1f : 0f) : from.ToObject<T>();
      }
      Read(state["trigger"], ref input.Trigger);
      Read(state["grip"], ref input.Grip);
      Read(state["primary"], ref input.Primary);
      Read(state["secondary"], ref input.Secondary);
      Read(state["menu"], ref input.Menu);
      Read(state["click"], ref input.StickClick);
      if (state["stick"] is { } stick) input.Stick = new Vector2((float)stick[0], (float)stick[1]);
    }

    /// <summary>Lets the hands hang before the body, wherever the head went.</summary>
    static void Rest() {
      var level = Quaternion.Euler(0, rig.Yaw - rig.Room.eulerAngles.y, 0);
      foreach (var hand in new[] { rig.Left, rig.Right }) {
        if (placed[hand.Left ? 0 : 1] || rig.Mode != RigMode.Simulated) continue;
        hand.Place(rig.Head.localPosition + level * new Vector3(hand.Left ? -Resting.x : Resting.x, Resting.y, Resting.z), level);
      }
    }

    // --- Pointing at a text ---

    static IEnumerator Click(Hand hand, string text) {
      Point(hand, text);
      // The ray of the other hand has to be seen first, and a real finger is not faster either.
      Input(hand).Trigger = 0.2f;
      yield return ClickSeconds;
      // It may have moved with the hand that holds it.
      Point(hand, text);
      yield return null;
      Input(hand).Trigger = 1;
      Button(MouseButton.Left, true);
      yield return 0.05f;
      Input(hand).Trigger = 0;
      Button(MouseButton.Left, false);
      yield return 0.05f;
    }

    static void Point(Hand hand, string text) {
      if (!(Find(text) is { } at)) {
        Debug.LogError("Simulation: nicht zu sehen: " + text);
        return;
      }
      if (rig.Desktop) {
        var on = rig.Camera.WorldToViewportPoint(at);
        if (on.z < 0 || on.x < 0 || on.x > 1 || on.y < 0 || on.y > 1) Debug.LogError("Simulation: nicht im Bild: " + text);
        MoveMouse(on);
        return;
      }
      Input(hand).Present = true;
      var space = rig.Head.parent;
      hand.Place(hand.Aim.localPosition, Quaternion.LookRotation(space.InverseTransformPoint(at) - hand.Aim.localPosition));
    }

    /// <summary>The whole text counts more than its beginning, and that more than a part of it. The highest layer first.</summary>
    static Vector3? Find(string text) {
      Vector3? found = null;
      var best = 0;
      foreach (var (name, at, layer) in Texts()) {
        var rank = string.Equals(name, text, StringComparison.OrdinalIgnoreCase) ? 3 : name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 2 : name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0;
        if (rank == 0 || rank * 100 + layer <= best) continue;
        best = rank * 100 + layer;
        found = at;
      }
      return found;
    }

    static List<(string Text, Vector3 At, int Layer)> Texts() {
      var texts = new List<(string, Vector3, int)>();
      foreach (var button in Ui.Buttons) texts.Add((button.Text ?? "", button.At, button.Board.Layer));
      // By their title boards can be grabbed. Buttons with the same words come first.
      foreach (var board in Ui.Boards) if (board.Shown) texts.Add((board.Title?.Invoke() ?? "", board.At.position, 0));
      foreach (var thing in rig.Pointing.All) if (thing.Enabled && thing is INamed named) named.Names((text, at) => texts.Add((text ?? "", at, thing.Layer)));
      return texts;
    }

    // --- Mouse and keyboard ---

    static void MoveMouse(Vector2 to) {
      var size = rig.Camera.pixelRect.size;
      var at = Vector2.Scale(to, size);
      mouseState.delta = at - mouseState.position;
      mouseState.position = at;
      Send();
    }

    static void Press(JObject line) {
      if (line["left"] is { } left) Button(MouseButton.Left, (bool)left);
      if (line["right"] is { } right) Button(MouseButton.Right, (bool)right);
      if (line["middle"] is { } middle) Button(MouseButton.Middle, (bool)middle);
      if (!(line["wheel"] is { } wheel)) return;
      mouseState.scroll = new Vector2(0, (float)wheel);
      Send();
    }

    static void Button(MouseButton button, bool down) {
      if (!rig.Desktop) return;
      mouseState = mouseState.WithButton(button, down);
      Send();
    }

    static void Send() {
      InputSystem.QueueStateEvent(mouse, mouseState);
      mouseState.delta = mouseState.scroll = default;
    }

    static Key[] Keys(string names) => names.Split('+').Select(name => name.ToLowerInvariant() switch {
      "ctrl" => Key.LeftCtrl, "shift" => Key.LeftShift, "alt" => Key.LeftAlt, "esc" => Key.Escape, "del" => Key.Delete,
      "left" => Key.LeftArrow, "right" => Key.RightArrow, "up" => Key.UpArrow, "down" => Key.DownArrow, "plus" => Key.NumpadPlus,
      var other => Enum.TryParse<Key>(other.Length == 1 && char.IsDigit(other[0]) ? "Digit" + other : other, true, out var key) ? key : throw new ArgumentException("Simulation: keine Taste " + name),
    }).ToArray();

    static void Set(JObject settings) {
      if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NEUROGRID_DATA"))) throw new InvalidOperationException("Simulation: ohne NEUROGRID_DATA wären das die Einstellungen des Nutzers");
      foreach (var each in settings) {
        var field = typeof(Settings).GetField(each.Key) ?? throw new ArgumentException("Simulation: keine Einstellung " + each.Key);
        field.SetValue(Ng.Settings, each.Value.ToObject(field.FieldType));
      }
      Ng.Store.Save();
    }

    // --- What comes out ---

    static JArray Of(Vector3 at) => new JArray(Round(at.x), Round(at.y), Round(at.z));
    static double Round(float value) => Math.Round(value, 3);

    static JObject State() {
      var now = Time.realtimeSinceStartupAsDouble;
      var rooms = Ng.Rooms;
      var state = new JObject {
        ["mode"] = rig.Mode.ToString(), ["vr"] = Xr.State.ToString(),
        ["path"] = rooms?.Path, ["busy"] = rooms?.Busy ?? false, ["fading"] = rig.Fading,
        ["user"] = new JObject { ["at"] = Of(rig.Feet), ["yaw"] = Round(rig.Yaw), ["eyes"] = Round(rig.EyeHeight) },
        ["meant"] = new JArray((rooms?.Meant ?? Array.Empty<Entry>()).Take(50).Select(entry => entry.Path)),
        ["selected"] = Ng.Selection?.Count ?? 0, ["selection"] = new JArray((Ng.Selection?.Items ?? Array.Empty<Entry>()).Take(50).Select(entry => entry.Path)),
        ["bag"] = new JArray((Ng.Bag?.Items ?? Array.Empty<BagItem>()).Take(50).Select(item => new JObject { ["path"] = item.Entry.Path, ["intent"] = item.Intent.ToString() })),
        ["job"] = JobOf(Ng.Jobs?.Current ?? Ng.Jobs?.Recent.LastOrDefault()),
        ["dialog"] = Ng.Dialogs?.Open ?? false, ["warping"] = Ng.Hub?.Warping ?? false,
        ["boards"] = new JArray(Ui.Boards.Where(board => board.Shown).Select(board => new JObject { ["title"] = board.Title?.Invoke(), ["at"] = Of(board.At.position), ["layer"] = board.Layer })),
        ["hands"] = new JObject { ["left"] = HandState(rig.Left), ["right"] = HandState(rig.Right) },
        ["buttons"] = new JArray(Texts().Select(text => new JObject { ["text"] = text.Text, ["at"] = Of(text.At), ["layer"] = text.Layer })),
        ["fps"] = Math.Round(frames / Math.Max(0.001, now - since)), ["slowestMs"] = Math.Round(slowest * 1000),
        ["problems"] = problems, ["lastProblem"] = lastProblem,
      };
      foreach (var report in reports) state[report.Key] = report.Value() ?? JValue.CreateNull();
      (frames, slowest, since) = (0, 0, now);
      return state;
    }

    static JToken JobOf(Job job) => job == null ? JValue.CreateNull() : new JObject {
      ["kind"] = job.Kind.ToString(), ["state"] = job.State.ToString(), ["label"] = job.Label, ["target"] = job.Target, ["done"] = job.DoneBytes, ["total"] = job.TotalBytes, ["message"] = job.Message,
    };

    static JObject HandState(Hand hand) => new JObject {
      ["present"] = hand.Present, ["points"] = hand.Points, ["at"] = Of(hand.Aim.position), ["touching"] = What(hand.Touching), ["point"] = hand.Touching == null ? null : Of(hand.TouchPoint),
      ["held"] = What(hand.Held), ["near"] = What(hand.Near), ["teleporting"] = hand.Teleporting,
    };

    static string What(Pointable thing) => thing is Board board ? "Tafel: " + board.Title?.Invoke() : thing?.ToString();

    /// <summary>Whoever waits for the file only ever sees it complete.</summary>
    static void Save(string file, byte[] content) => Task.Run(() => {
      try {
        File.WriteAllBytes(file + ".neu", content);
        if (File.Exists(file)) File.Delete(file);
        File.Move(file + ".neu", file);
      } catch (Exception error) {
        Main.Post(() => Debug.LogException(error));
      }
    });

    /// <summary>Takes pictures after everybody has moved. Needs no window, so nobody at the computer is disturbed.</summary>
    [DefaultExecutionOrder(30000)]
    sealed class Camera_ : MonoBehaviour {
      JObject wanted;

      public void Shoot(JObject line) => wanted = line;

      void LateUpdate() {
        if (wanted == null) return;
        var (line, eye, head) = (wanted, rig.Camera, rig.Head);
        wanted = null;
        var size = line["size"]?.ToObject<int[]>() ?? new[] { 1600, 900 };
        var (at, turned) = (head.position, head.rotation);
        if (line["from"] is { } from) head.SetPositionAndRotation(At(from), Turned(from));
        var target = RenderTexture.GetTemporary(size[0], size[1], 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
        eye.targetTexture = target;
        eye.Render();
        eye.targetTexture = null;
        head.SetPositionAndRotation(at, turned);
        var before = RenderTexture.active;
        RenderTexture.active = target;
        var picture = new Texture2D(size[0], size[1], TextureFormat.RGB24, false);
        picture.ReadPixels(new Rect(0, 0, size[0], size[1]), 0, 0);
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(target);
        Save((string)line["shot"], picture.EncodeToPNG());
        Destroy(picture);
      }
    }
  }
}
