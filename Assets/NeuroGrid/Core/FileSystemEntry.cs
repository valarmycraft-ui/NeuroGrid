#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace NeuroGrid.Core
{
    public sealed class FileSystemEntry
    {
        public FileSystemEntry(
            EntryReference reference,
            string displayName,
            string logicalPath,
            DirectoryReference? parent = null,
            long? sizeBytes = null,
            DateTimeOffset? modifiedAt = null)
        {
            Reference = reference;
            DisplayName = displayName;
            LogicalPath = logicalPath;
            Parent = parent;
            SizeBytes = sizeBytes;
            ModifiedAt = modifiedAt;
        }

        public EntryReference Reference { get; }
        public FileSystemEntryKind Kind => Reference.Kind;
        public string DisplayName { get; }
        public string LogicalPath { get; }
        public DirectoryReference? Parent { get; }
        public long? SizeBytes { get; }
        public DateTimeOffset? ModifiedAt { get; }
    }

    public sealed class DirectoryContents
    {
        public DirectoryContents(DirectoryReference directory, IEnumerable<FileSystemEntry> entries)
        {
            Directory = directory;
            Entries = Array.AsReadOnly(entries.ToArray());
        }

        public DirectoryReference Directory { get; }
        public IReadOnlyList<FileSystemEntry> Entries { get; }
    }
}
