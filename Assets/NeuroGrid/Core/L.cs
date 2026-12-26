namespace NeuroGrid.Core {
  /// <summary>Texts for people. Both languages stand next to each other where the text is needed.</summary>
  public static class L {
    public static bool English;
    public static string T(string german, string english) => English ? english : german;
  }
}
