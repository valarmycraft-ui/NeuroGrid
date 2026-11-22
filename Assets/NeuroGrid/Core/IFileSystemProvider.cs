#nullable enable
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NeuroGrid.Core
{
    /// <summary>
    /// Resolves opaque references within a provider. A pre-cancelled token takes precedence
    /// over lookup errors. Expected errors and observed cancellation return a status.
    /// </summary>
    public interface IFileSystemProvider
    {
        /// <summary>Lists known hosts, including unavailable hosts.</summary>
        Task<ProviderResult<IReadOnlyList<HostInfo>>> GetHostsAsync(CancellationToken cancellationToken);

        Task<ProviderResult<DirectoryReference>> GetRootAsync(HostId host, CancellationToken cancellationToken);

        /// <summary>Lists immediate children. An empty directory returns a successful empty list.</summary>
        Task<ProviderResult<DirectoryContents>> GetDirectoryContentsAsync(
            DirectoryReference directory, CancellationToken cancellationToken);

        Task<ProviderResult<FileSystemEntry>> GetEntryAsync(
            EntryReference entry, CancellationToken cancellationToken);

        /// <summary>Resolves the parent of a file or directory. A root returns NoParent.</summary>
        Task<ProviderResult<DirectoryReference>> GetParentAsync(
            EntryReference entry, CancellationToken cancellationToken);
    }
}
