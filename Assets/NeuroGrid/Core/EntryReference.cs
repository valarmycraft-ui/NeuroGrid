#nullable enable
using System;

namespace NeuroGrid.Core
{
    public enum FileSystemEntryKind
    {
        Directory,
        File
    }

    public abstract class EntryReference
    {
        private protected EntryReference(HostId host, string entryId, FileSystemEntryKind kind)
        {
            Host = host;
            EntryId = entryId ?? throw new ArgumentNullException(nameof(entryId));
            Kind = kind;
        }

        public HostId Host { get; }
        public string EntryId { get; }
        public FileSystemEntryKind Kind { get; }
    }

    public sealed class DirectoryReference : EntryReference
    {
        public DirectoryReference(HostId host, string entryId)
            : base(host, entryId, FileSystemEntryKind.Directory)
        {
        }
    }

    public sealed class FileReference : EntryReference
    {
        public FileReference(HostId host, string entryId)
            : base(host, entryId, FileSystemEntryKind.File)
        {
        }
    }
}
