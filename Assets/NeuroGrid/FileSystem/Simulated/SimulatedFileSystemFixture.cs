#nullable enable
using System;
using System.Collections.Generic;
using NeuroGrid.Core;

namespace NeuroGrid.FileSystem.Simulated
{
    internal sealed class SimulatedFileSystemFixture
    {
        private const string ProviderId = "simulated";
        private static readonly DateTimeOffset SampleModifiedAt =
            new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

        internal SimulatedFileSystemFixture()
        {
            var system = AddHost("system", "C: – System", @"C:\");
            var users = AddDirectory(system, "users", "Benutzer");
            AddDirectory(users, "public", "Öffentlich");
            RestrictedDirectory = (DirectoryReference)AddDirectory(system, "restricted", "Geschützt").Reference;

            var data = AddHost("data", "D: – Daten", @"D:\");
            var projects = AddDirectory(data, "projects", "Projekte");
            var project = AddDirectory(projects, "neurogrid", "NeuroGrid");
            var assets = AddDirectory(project, "assets", "Assets");
            var portals = AddDirectory(assets, "portals", "Portale");
            AddFile(assets, "portal-image", "Portal.png", 256_000, SampleModifiedAt);
            AddFile(assets, "warp-audio", "Warp.wav", 1_048_576, SampleModifiedAt);
            AddFile(portals, "portal-preview", "Portal.png", 24_000, SampleModifiedAt);
            AddFile(portals, "unicode-notes", "Grüße_日本語.txt", 0, SampleModifiedAt);
            AddDirectory(data, "empty", "Leer");

            var network = AddHost("nas", "NAS – Netzwerk", @"\\NAS\Freigabe\");
            var archives = AddDirectory(network, "archive", "Archiv");
            AddDirectory(archives, "year-2026", "2026");
            AddFile(archives, "archive-pdf", "Übersicht.pdf");

            var offline = AddHost("nas-offline", "NAS-Offline – Netzwerk", @"\\NAS-Offline\Freigabe\", false);
            AddDirectory(offline, "backup", "Sicherung");
            AddDirectory(offline, "exports", "Exporte");
        }

        internal List<HostInfo> Hosts { get; } = new List<HostInfo>();
        internal Dictionary<HostId, DirectoryReference> Roots { get; } = new Dictionary<HostId, DirectoryReference>();
        internal List<FileSystemEntry> Entries { get; } = new List<FileSystemEntry>();
        internal DirectoryReference RestrictedDirectory { get; }

        private FileSystemEntry AddHost(string id, string name, string logicalPath, bool isAvailable = true)
        {
            var host = new HostId(ProviderId, id);
            var root = new DirectoryReference(host, "root");
            var entry = new FileSystemEntry(root, name, logicalPath);
            Hosts.Add(new HostInfo(host, name, isAvailable));
            Roots.Add(host, root);
            Entries.Add(entry);
            return entry;
        }

        private FileSystemEntry AddDirectory(FileSystemEntry parent, string id, string name)
        {
            var directory = new DirectoryReference(parent.Reference.Host, id);
            var entry = new FileSystemEntry(directory, name, ChildPath(parent, name),
                (DirectoryReference)parent.Reference);
            Entries.Add(entry);
            return entry;
        }

        private void AddFile(FileSystemEntry parent, string id, string name,
            long? sizeBytes = null, DateTimeOffset? modifiedAt = null)
        {
            var file = new FileReference(parent.Reference.Host, id);
            Entries.Add(new FileSystemEntry(file, name, ChildPath(parent, name),
                (DirectoryReference)parent.Reference, sizeBytes, modifiedAt));
        }

        // These paths are display data. Lookups use host and entry IDs.
        private static string ChildPath(FileSystemEntry parent, string name) =>
            parent.LogicalPath.TrimEnd('\\') + "\\" + name;
    }
}
