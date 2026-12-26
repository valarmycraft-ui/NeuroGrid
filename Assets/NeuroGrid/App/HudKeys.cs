using System;
using System.IO;
using System.Threading.Tasks;
using NeuroGrid.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NeuroGrid.App {
  public enum HudKey { Wheel, Back, Menu, Bag }

  /// <summary>
  /// Which of the four face buttons does what. The user chooses the one for the action wheel, and what was there before takes its old place, so that
  /// nothing gets lost. Kept in a file of its own beside the settings.
  /// </summary>
  static class HudKeys {
    /// <summary>The places: primary and secondary button of the pointing hand, then those of the other one.</summary>
    public static int WheelAt { get; private set; }
    static string File => Path.Combine(Ng.Store.Folder, "buttons.json");
    static Task writing = Task.CompletedTask;

    /// <summary>Only one hand is there, and it points. A wheel on the other one comes to it, as it leads to everything else.</summary>
    public static bool Alone;
    static int At => Alone && WheelAt > 1 ? 0 : WheelAt;
    static int PlaceOf(HudKey key) => key == HudKey.Wheel ? At : (int)key == At ? 0 : (int)key;

    /// <summary>What is printed on a button, as on the controllers of Meta: A and B on the right one, X and Y on the left one.</summary>
    static string Letter(int place, bool left) => place % 2 == 0 ? place < 2 == left ? "X" : "A" : place < 2 == left ? "Y" : "B";
    public static string Letter(int place) => Letter(place, Ng.Settings.LeftHanded);
    public static string Letter(HudKey key) => Letter(PlaceOf(key), Hud.Pointing.Left);
    public static bool OnPointing(HudKey key) => PlaceOf(key) < 2;

    static (bool Pointing, HandButton Button) Of(HudKey key) => (OnPointing(key), PlaceOf(key) % 2 == 0 ? HandButton.Primary : HandButton.Secondary);
    public static bool Down(HudKey key, Hand hand, bool leads) => Of(key) is var (pointing, button) && pointing == leads && hand.Down(button);
    public static bool Held(HudKey key, Hand hand) => hand.Is(Of(key).Button);

    public static void Choose(int place) {
      if (place == WheelAt || place < 0 || place > 3) return;
      WheelAt = place;
      var (file, text) = (File, new JObject { ["wheel"] = place }.ToString());
      // One after the other, so that the last choice is the one that stays.
      writing = writing.ContinueWith(_ => {
        try {
          System.IO.File.WriteAllText(file, text);
        } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) {
          Main.Post(() => Ng.Dialogs?.Notice(L.T("Die Tastenbelegung lässt sich nicht speichern: ", "The buttons cannot be saved: ") + error.Message, NoticeKind.Bad));
        }
      }, TaskScheduler.Default);
    }

    public static async void Load() {
      var file = File;
      var place = await Task.Run(() => {
        try {
          return System.IO.File.Exists(file) && JObject.Parse(System.IO.File.ReadAllText(file))["wheel"] is { Type: JTokenType.Integer } number ? (int)number : 0;
        } catch (Exception error) {
          // A damaged file is as good as none.
          Debug.Log("Tasten: " + error.Message);
          return 0;
        }
      });
      if (place >= 0 && place <= 3) WheelAt = place;
    }
  }
}
