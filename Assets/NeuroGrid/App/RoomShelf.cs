using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>How large the cards on the shelves are. Rooms with few files have large ones; Compact is what the user asked for.</summary>
  public enum CardSize { Large, Medium, Small, Compact }

  /// <summary>How one shelf is divided, in metres from its foot. Rows are counted from the top, and what is not needed below them is a plinth.</summary>
  public readonly struct RoomShelf {
    public const float Depth = 0.24f, Side = 0.03f, HeadHeight = 0.36f;
    /// <summary>Thickness of a board, and how far cards stand behind the front edge, where their names are.</summary>
    const float Board = 0.012f, Behind = 0.03f, Above = 0.026f;

    public readonly CardSize Size;
    public readonly int Columns, Rows;
    /// <summary>Of the whole shelf, and of the place for one card. Low is the board of the lowest row, High the upper end.</summary>
    public readonly float Width, Low, High, Wide, Tall;
    public readonly float CardWide, CardHigh, Letters, Strip;

    static (int Rows, float Wide, float Tall, float Letters) Of(CardSize size) => size switch {
      CardSize.Large => (2, 0.38f, 0.48f, 0.042f),
      CardSize.Medium => (3, 0.305f, 0.365f, 0.035f),
      CardSize.Small => (5, 0.266f, 0.264f, 0.029f),
      _ => (6, 0.2f, 0.218f, 0.022f),
    };

    public static int ColumnsFor(CardSize size, int files) => Mathf.Max(1, (files + Of(size).Rows - 1) / Of(size).Rows);

    /// <summary>`title`: the least width its head needs. Then its cards stand farther apart.</summary>
    public static float WidthFor(CardSize size, int columns, float title) => Mathf.Max(columns * Of(size).Wide + 2 * Side, Mathf.Max(0.43f, title));

    public RoomShelf(CardSize size, int files, int columns, float title, bool seated) {
      var (rows, _, tall, letters) = Of(size);
      (Size, Columns, Letters) = (size, columns, letters);
      Rows = Mathf.Clamp((files + columns - 1) / columns, 1, rows);
      High = seated ? 1.44f : 1.74f;
      Tall = seated && size >= CardSize.Small ? tall * 0.9f : tall;
      Low = High - Rows * Tall;
      Width = WidthFor(size, columns, title);
      Wide = (Width - 2 * Side) / columns;
      Strip = letters * 1.3f;
      CardHigh = Tall - Board - Strip - Above;
      CardWide = Mathf.Min(CardHigh * 0.82f, Mathf.Min(Wide, Of(size).Wide) * 0.82f);
      CardHigh = Mathf.Min(CardHigh, CardWide * 1.3f);
    }

    /// <summary>The board of a row.</summary>
    public float RowAt(int row) => High - (row + 1) * Tall;
    /// <summary>Middle of the underside of a card with this thickness. Its name stands below it on the edge of the board, so it covers nothing of the next row.</summary>
    public Vector3 Place(int slot, float thick) => new Vector3(ColumnAt(slot % Columns), RowAt(slot / Columns) + Board + Strip + 0.004f, -Depth / 2 + Behind + thick / 2);
    public Vector3 NameAt(int slot) => new Vector3(ColumnAt(slot % Columns), RowAt(slot / Columns) + Board + Strip * 0.52f, -Depth / 2 - 0.004f);
    float ColumnAt(int column) => (column - (Columns - 1) / 2f) * Wide;

    /// <summary>Which place a point on the front belongs to, or -1.</summary>
    public int SlotAt(float x, float y) {
      var (row, column) = (Mathf.FloorToInt((High - y) / Tall), Mathf.FloorToInt(x / Wide + Columns / 2f));
      return row < 0 || row >= Rows || column < 0 || column >= Columns ? -1 : row * Columns + column;
    }

    /// <summary>From here on the names can be read well.</summary>
    public float ReadableFrom => Letters / 0.0125f;
  }
}
