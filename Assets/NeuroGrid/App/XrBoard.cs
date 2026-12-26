using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>
  /// Tells how the search for the headset goes, and that it is gone. Nothing else of the program has to be there for it. It asks for nothing,
  /// so it stays until the user closes it or a headset is found.
  /// </summary>
  static class XrBoard {
    static Board board;

    public static void Show(XrState state) {
      if (Main.Ending || Ng.Rig == null) return;
      if (state == XrState.Off || state == XrState.Running) {
        board?.Show(false);
        return;
      }
      board ??= Make();
      board.Tint = state == XrState.Starting ? Look.Cyan : Look.Orange;
      board.Reread();
      var alone = Ng.Hub == null;
      var searching = state == XrState.Starting;
      if (board.Shown && searching) return;
      board.Show(true);
      // Later on it must not stand before the gates, and the introduction is on the other side.
      Ui.Place(board, alone && searching ? Spot.Front : Ng.Settings.LeftHanded ? Spot.Right : Spot.Left);
      if (!searching) Ng.Sound?.Play(Cue.Error, board.At.position);
    }

    static Board Make() {
      var board = new Board(() => L.T("Brille", "Headset"), 0.56f) { Icon = Icon.Eye };
      var text = board.Body.Text(() => Xr.Reason, Ui.Size, Look.Of(Look.White, 0.92f));
      text.Lines = 6;
      var row = board.Body.Row();
      row.ShownIf = () => Xr.State != XrState.Starting;
      row.Button(Icon.Eye, () => L.T("Brille suchen", "Look for a headset"), () => Main.Run(Xr.Retry()));
      return board;
    }
  }
}
