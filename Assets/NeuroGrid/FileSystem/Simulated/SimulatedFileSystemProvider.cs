#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;

namespace NeuroGrid.FileSystem.Simulated
{
    public sealed class SimulatedFileSystemProvider : IFileSystemProvider
    {
        private readonly IReadOnlyList<HostInfo> hosts;
        private readonly Dictionary<HostId, HostInfo> hostsById;
        private readonly Dictionary<HostId, DirectoryReference> roots;
        private readonly Dictionary<(HostId Host, string Id), FileSystemEntry> entries;
        private readonly Dictionary<(HostId Host, string Id), DirectoryContents> contents;
        private readonly DirectoryReference restrictedDirectory;

        public SimulatedFileSystemProvider()
        {
            var fixture = new SimulatedFileSystemFixture();
            hosts = fixture.Hosts.AsReadOnly();
            hostsById = hosts.ToDictionary(host => host.Id);
            roots = fixture.Roots;
            entries = fixture.Entries.ToDictionary(entry => Key(entry.Reference));
            restrictedDirectory = fixture.RestrictedDirectory;

            var childrenByParent = fixture.Entries
                .Where(entry => entry.Parent != null)
                .ToLookup(entry => Key(entry.Parent!));

            contents = fixture.Entries
                .Select(entry => entry.Reference)
                .OfType<DirectoryReference>()
                .ToDictionary(directory => Key(directory),
                    directory => new DirectoryContents(directory, childrenByParent[Key(directory)]));
        }

        public Task<ProviderResult<IReadOnlyList<HostInfo>>> GetHostsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(cancellationToken.IsCancellationRequested
                ? ProviderResult<IReadOnlyList<HostInfo>>.Failure(ProviderStatus.Cancelled)
                : ProviderResult<IReadOnlyList<HostInfo>>.Success(hosts));

        public Task<ProviderResult<DirectoryReference>> GetRootAsync(
            HostId host, CancellationToken cancellationToken)
        {
            var status = cancellationToken.IsCancellationRequested ? ProviderStatus.Cancelled : GetHostStatus(host);
            return Task.FromResult(status == ProviderStatus.Success
                ? ProviderResult<DirectoryReference>.Success(roots[host])
                : ProviderResult<DirectoryReference>.Failure(status));
        }

        public Task<ProviderResult<DirectoryContents>> GetDirectoryContentsAsync(
            DirectoryReference directory, CancellationToken cancellationToken) =>
            ReadEntryAsync(directory, cancellationToken,
                entry => ProviderResult<DirectoryContents>.Success(contents[Key(entry.Reference)]));

        public Task<ProviderResult<FileSystemEntry>> GetEntryAsync(
            EntryReference entry, CancellationToken cancellationToken) =>
            ReadEntryAsync(entry, cancellationToken, ProviderResult<FileSystemEntry>.Success);

        public Task<ProviderResult<DirectoryReference>> GetParentAsync(
            EntryReference entry, CancellationToken cancellationToken) =>
            ReadEntryAsync(entry, cancellationToken, resolved => resolved.Parent == null
                ? ProviderResult<DirectoryReference>.Failure(ProviderStatus.NoParent)
                : ProviderResult<DirectoryReference>.Success(resolved.Parent));

        private Task<ProviderResult<T>> ReadEntryAsync<T>(
            EntryReference reference, CancellationToken cancellationToken,
            Func<FileSystemEntry, ProviderResult<T>> read) where T : class
        {
            if (cancellationToken.IsCancellationRequested)
                return Task.FromResult(ProviderResult<T>.Failure(ProviderStatus.Cancelled));

            var hostStatus = GetHostStatus(reference.Host);
            if (hostStatus != ProviderStatus.Success)
                return Task.FromResult(ProviderResult<T>.Failure(hostStatus));

            var key = Key(reference);
            if (!entries.TryGetValue(key, out var entry) || reference.Kind != entry.Kind)
                return Task.FromResult(ProviderResult<T>.Failure(ProviderStatus.NotFound));

            if (key.Equals(Key(restrictedDirectory)))
                return Task.FromResult(ProviderResult<T>.Failure(ProviderStatus.AccessDenied));

            return Task.FromResult(read(entry));
        }

        private ProviderStatus GetHostStatus(HostId host)
        {
            if (!hostsById.TryGetValue(host, out var info))
                return ProviderStatus.NotFound;

            return info.IsAvailable ? ProviderStatus.Success : ProviderStatus.HostUnavailable;
        }

        private static (HostId Host, string Id) Key(EntryReference reference) =>
            (reference.Host, reference.EntryId);
    }
}
