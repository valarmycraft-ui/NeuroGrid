#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using NeuroGrid.FileSystem.Simulated;
using NUnit.Framework;

namespace NeuroGrid.Tests.EditMode
{
    public sealed class SimulatedFileSystemProviderTests
    {
        private static readonly HostId SystemHost = new HostId("simulated", "system");
        private static readonly HostId DataHost = new HostId("simulated", "data");
        private static readonly HostId NetworkHost = new HostId("simulated", "nas");
        private static readonly HostId OfflineHost = new HostId("simulated", "nas-offline");

        private readonly IFileSystemProvider provider = new SimulatedFileSystemProvider();

        [Test]
        public async Task ListsLocalAndNetworkHostsIncludingOfflineHost()
        {
            var hosts = ValueOf(await provider.GetHostsAsync(CancellationToken.None));
            Assert.That(hosts.Select(host => host.Id),
                Is.EqualTo(new[] { SystemHost, DataHost, NetworkHost, OfflineHost }));
            Assert.That(hosts.Select(host => host.IsAvailable),
                Is.EqualTo(new[] { true, true, true, false }));
        }

        [TestCase("system", @"C:\")]
        [TestCase("data", @"D:\")]
        [TestCase("nas", @"\\NAS\Freigabe\")]
        public async Task RootResolvesToTheRequestedHost(string hostId, string logicalPath)
        {
            var host = new HostId("simulated", hostId);
            var root = ValueOf(await provider.GetRootAsync(host, CancellationToken.None));
            var entry = ValueOf(await provider.GetEntryAsync(root, CancellationToken.None));
            Assert.That(root.Host, Is.EqualTo(host));
            Assert.That(entry.LogicalPath, Is.EqualTo(logicalPath));
            Assert.That(entry.Parent, Is.Null);
        }

        [Test]
        public async Task ReturnsOnlyDirectDirectoryContents()
        {
            var assets = await NavigateAsync(DataHost, "Projekte", "NeuroGrid", "Assets");
            var listing = ValueOf(await provider.GetDirectoryContentsAsync(assets, CancellationToken.None));
            Assert.That(listing.Directory.EntryId, Is.EqualTo(assets.EntryId));
            Assert.That(listing.Entries.Select(entry => entry.DisplayName),
                Is.EqualTo(new[] { "Portale", "Portal.png", "Warp.wav" }));
        }

        [Test]
        public async Task NavigatesThroughFourNestedDirectories()
        {
            var directory = await NavigateAsync(DataHost, "Projekte", "NeuroGrid", "Assets", "Portale");
            var entry = ValueOf(await provider.GetEntryAsync(directory, CancellationToken.None));
            Assert.That(entry.LogicalPath, Is.EqualTo(@"D:\Projekte\NeuroGrid\Assets\Portale"));
        }

        [Test]
        public async Task ResolvesParentsOfFilesAndDirectories()
        {
            var assets = await NavigateAsync(DataHost, "Projekte", "NeuroGrid", "Assets");
            var portal = await ChildAsync(assets, "Portal.png");
            var fileParent = ValueOf(await provider.GetParentAsync(portal.Reference, CancellationToken.None));
            var directoryParent = ValueOf(await provider.GetParentAsync(assets, CancellationToken.None));
            var project = ValueOf(await provider.GetEntryAsync(directoryParent, CancellationToken.None));
            Assert.That(fileParent.EntryId, Is.EqualTo(assets.EntryId));
            Assert.That(project.LogicalPath, Is.EqualTo(@"D:\Projekte\NeuroGrid"));
        }

        [Test]
        public async Task RootReturnsNoParent()
        {
            var root = await NavigateAsync(DataHost);
            AssertFailure(await provider.GetParentAsync(root, CancellationToken.None), ProviderStatus.NoParent);
        }

        [Test]
        public async Task EmptyDirectoryReturnsSuccessWithNoChildren()
        {
            var directory = await NavigateAsync(DataHost, "Leer");
            var listing = ValueOf(await provider.GetDirectoryContentsAsync(directory, CancellationToken.None));
            var entry = ValueOf(await provider.GetEntryAsync(directory, CancellationToken.None));
            Assert.That(listing.Entries, Is.Empty);
            Assert.That(entry.SizeBytes, Is.Null);
        }

        [Test]
        public async Task DistinguishesFileAndDirectoryReferences()
        {
            var assets = await NavigateAsync(DataHost, "Projekte", "NeuroGrid", "Assets");
            var directory = await ChildAsync(assets, "Portale");
            var file = await ChildAsync(assets, "Warp.wav");
            Assert.That(directory.Kind, Is.EqualTo(FileSystemEntryKind.Directory));
            Assert.That(directory.Reference, Is.TypeOf<DirectoryReference>());
            Assert.That(file.Kind, Is.EqualTo(FileSystemEntryKind.File));
            Assert.That(file.Reference, Is.TypeOf<FileReference>());
            Assert.That(file.SizeBytes, Is.EqualTo(1_048_576L));
            Assert.That(file.ModifiedAt, Is.Not.Null);
        }

        [Test]
        public async Task SameNameInDifferentDirectoriesResolvesToDistinctEntries()
        {
            var assets = await NavigateAsync(DataHost, "Projekte", "NeuroGrid", "Assets");
            var portals = (DirectoryReference)(await ChildAsync(assets, "Portale")).Reference;
            var original = await ChildAsync(assets, "Portal.png");
            var preview = await ChildAsync(portals, "Portal.png");

            var originalRef = new FileReference(DataHost, original.Reference.EntryId);
            var previewRef = new FileReference(DataHost, preview.Reference.EntryId);
            Assert.That(previewRef.EntryId, Is.Not.EqualTo(originalRef.EntryId));
            Assert.That(ValueOf(await provider.GetEntryAsync(originalRef, CancellationToken.None)).SizeBytes,
                Is.EqualTo(256_000L));
            Assert.That(ValueOf(await provider.GetEntryAsync(previewRef, CancellationToken.None)).SizeBytes,
                Is.EqualTo(24_000L));
        }

        [Test]
        public async Task ResolvesUnicodeNamesAndPreservesKnownZeroLength()
        {
            var portals = await NavigateAsync(DataHost, "Projekte", "NeuroGrid", "Assets", "Portale");
            var listed = await ChildAsync(portals, "Grüße_日本語.txt");
            var entry = ValueOf(await provider.GetEntryAsync(listed.Reference, CancellationToken.None));
            Assert.That(entry.LogicalPath, Is.EqualTo(@"D:\Projekte\NeuroGrid\Assets\Portale\Grüße_日本語.txt"));
            Assert.That(entry.SizeBytes, Is.EqualTo(0L));
        }

        [Test]
        public async Task UnavailableFileMetadataIsNull()
        {
            var archives = await NavigateAsync(NetworkHost, "Archiv");
            var entry = await ChildAsync(archives, "Übersicht.pdf");
            Assert.That(entry.SizeBytes, Is.Null);
            Assert.That(entry.ModifiedAt, Is.Null);
        }

        [Test]
        public async Task RejectsMissingEntriesAndWrongReferenceKinds()
        {
            var missing = new DirectoryReference(DataHost, "missing");
            var wrongKind = new FileReference(DataHost, "root");
            AssertFailure(await provider.GetEntryAsync(missing, CancellationToken.None), ProviderStatus.NotFound);
            AssertFailure(await provider.GetDirectoryContentsAsync(missing, CancellationToken.None),
                ProviderStatus.NotFound);
            AssertFailure(await provider.GetParentAsync(missing, CancellationToken.None), ProviderStatus.NotFound);
            AssertFailure(await provider.GetEntryAsync(wrongKind, CancellationToken.None), ProviderStatus.NotFound);
        }

        [Test]
        public async Task RejectsUnknownAndForeignHosts()
        {
            var unknown = new HostId("simulated", "unknown");
            var foreign = new HostId("other-provider", "data");
            AssertFailure(await provider.GetRootAsync(unknown, CancellationToken.None), ProviderStatus.NotFound);
            AssertFailure(await provider.GetRootAsync(foreign, CancellationToken.None), ProviderStatus.NotFound);
            AssertFailure(await provider.GetEntryAsync(new DirectoryReference(foreign, "root"), CancellationToken.None),
                ProviderStatus.NotFound);
        }

        [Test]
        public async Task RestrictedDirectoryIsListedButCannotBeResolvedOrOpened()
        {
            var root = await NavigateAsync(SystemHost);
            var entry = await ChildAsync(root, "Geschützt");
            var directory = (DirectoryReference)entry.Reference;
            AssertFailure(await provider.GetEntryAsync(directory, CancellationToken.None), ProviderStatus.AccessDenied);
            AssertFailure(await provider.GetDirectoryContentsAsync(directory, CancellationToken.None),
                ProviderStatus.AccessDenied);
            AssertFailure(await provider.GetParentAsync(directory, CancellationToken.None), ProviderStatus.AccessDenied);
        }

        [Test]
        public async Task OfflineHostReturnsUnavailableAcrossLookups()
        {
            var root = new DirectoryReference(OfflineHost, "root");
            AssertFailure(await provider.GetRootAsync(OfflineHost, CancellationToken.None), ProviderStatus.HostUnavailable);
            AssertFailure(await provider.GetEntryAsync(root, CancellationToken.None), ProviderStatus.HostUnavailable);
            AssertFailure(await provider.GetDirectoryContentsAsync(root, CancellationToken.None),
                ProviderStatus.HostUnavailable);
            AssertFailure(await provider.GetParentAsync(root, CancellationToken.None), ProviderStatus.HostUnavailable);
        }

        [Test]
        public async Task CancelledTokenTakesPrecedenceAcrossProviderMethods()
        {
            var cancelled = new CancellationToken(canceled: true);
            var directory = new DirectoryReference(OfflineHost, "missing");
            AssertFailure(await provider.GetHostsAsync(cancelled), ProviderStatus.Cancelled);
            AssertFailure(await provider.GetRootAsync(OfflineHost, cancelled), ProviderStatus.Cancelled);
            AssertFailure(await provider.GetEntryAsync(directory, cancelled), ProviderStatus.Cancelled);
            AssertFailure(await provider.GetDirectoryContentsAsync(directory, cancelled), ProviderStatus.Cancelled);
            AssertFailure(await provider.GetParentAsync(directory, cancelled), ProviderStatus.Cancelled);
        }

        private async Task<DirectoryReference> NavigateAsync(HostId host, params string[] names)
        {
            var directory = ValueOf(await provider.GetRootAsync(host, CancellationToken.None));
            foreach (var name in names)
                directory = (DirectoryReference)(await ChildAsync(directory, name)).Reference;

            return directory;
        }

        private async Task<FileSystemEntry> ChildAsync(DirectoryReference directory, string name)
        {
            var listing = ValueOf(await provider.GetDirectoryContentsAsync(directory, CancellationToken.None));
            return listing.Entries.Single(entry => entry.DisplayName == name);
        }

        private static T ValueOf<T>(ProviderResult<T> result) where T : class
        {
            Assert.That(result.Status, Is.EqualTo(ProviderStatus.Success));
            Assert.That(result.Value, Is.Not.Null);
            return result.Value!;
        }

        private static void AssertFailure<T>(ProviderResult<T> result, ProviderStatus status) where T : class
        {
            Assert.That(result.Status, Is.EqualTo(status));
            Assert.That(result.Value, Is.Null);
        }
    }
}
