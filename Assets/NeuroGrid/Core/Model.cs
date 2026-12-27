using System;
using System.Collections.Generic;

namespace NeuroGrid.Core {
  /// <summary>A file or folder as it was when it was read. Paths are absolute, without \\?\ and without a trailing backslash except for roots ("C:\", "\\server\share").</summary>
  public sealed class Entry {
    public string Path, Name;
    public bool IsFolder;
    /// <summary>Junction or symbolic link. Never followed unless the user enters it.</summary>
    public bool IsLink;
    /// <summary>Lies only in the cloud. Reading it would download it.</summary>
    public bool OnlineOnly;
    public bool Hidden;
    /// <summary>True on Linux when filename bytes are not valid UTF-8. Display is safe, but mutations are blocked.</summary>
    public bool Lossy;
    /// <summary>Bytes. -1 for folders and where it is unknown.</summary>
    public long Size = -1;
    /// <summary>UTC. Default if unknown.</summary>
    public DateTime Modified, Created;
  }

  public enum HostKind { Fixed, Removable, Network, Optical, Share }

  /// <summary>A drive or a network share: the hosts of the Matrix Hub.</summary>
  public sealed class Host {
    public string Path, Label;
    public HostKind Kind;
    /// <summary>False if it did not answer in time or has no medium.</summary>
    public bool Ready;
    /// <summary>Bytes, -1 if unknown.</summary>
    public long Total = -1, Free = -1;
  }

  public sealed class Listing {
    public string Path;
    public IReadOnlyList<Entry> Folders = Array.Empty<Entry>(), Files = Array.Empty<Entry>();
    /// <summary>The folder itself. Null for the root of a host.</summary>
    public Entry Self;
  }

  public enum Trouble { NotFound, Denied, Unreachable, Invalid, Conflict, Full, InUse, Cancelled, Other }

  /// <summary>Something that went wrong, with a message for people in the current language.</summary>
  public sealed class FileTrouble : Exception {
    public readonly Trouble Kind;
    public FileTrouble(Trouble kind, string message, Exception inner = null) : base(message, inner) => Kind = kind;
  }
}
