using System.Buffers;
using System.Data.Common;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>
/// The <c>grimoire-backup</c> export provider (design Decision 14): every copy of the owner,
/// every game included, in id order, written by <see cref="CollectionBackupExportWriter"/>,
/// flushed every 1,000 copies. It leaves nothing out, so its summary includes every copy.
/// </summary>
internal sealed class GrimoireBackupExportProvider : ICollectionExportProvider
{
    public const string Id = "grimoire-backup";

    public string FormatId => Id;

    public string DisplayName => "Grimoire backup";

    public string MediaType => CollectionBackupFormat.MediaType;

    public int ItemsPerFlush => 1_000;

    public string FileName(DateTime exportedAt) => CollectionBackupFormat.FileName(exportedAt);

    public async Task<CollectionExportSummary> SummarizeAsync(
        Guid ownerId,
        CollectionDbContext context,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var copies = await CollectionBackupStore.CountOwnerCopiesAsync(context, ownerId, cancellationToken);
        return new CollectionExportSummary(copies, copies, []);
    }

    public Task<ICollectionExportReader> OpenAsync(
        CollectionExportInput input,
        CollectionDbContext context,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        var copies = CollectionBackupStore.ReadOwnerCopiesAsync(context, input.OwnerId, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        return Task.FromResult<ICollectionExportReader>(new Reader(copies, input.ExportedAt, CollectionBackupAccount.Marker(input.OwnerId)));
    }

    /// <summary>The owner's copies through the backup writer, one copy per item, under the owner's account marker.</summary>
    private sealed class Reader(IAsyncEnumerator<CollectionBackupCopy> copies, DateTime exportedAt, Guid account) : ICollectionExportReader
    {
        private readonly CollectionBackupExportWriter _writer = new();

        public int CopiesWritten { get; private set; }

        public int CopiesLeftOut => 0;

        public void WriteHeader(IBufferWriter<byte> output) => _writer.WriteHeader(output, exportedAt, account);

        public async ValueTask<bool> WriteNextAsync(IBufferWriter<byte> output, CancellationToken cancellationToken)
        {
            if (!await copies.MoveNextAsync())
            {
                return false;
            }

            _writer.WriteCopy(output, copies.Current);
            CopiesWritten++;
            return true;
        }

        public void WriteTrailer(IBufferWriter<byte> output) => _writer.WriteTrailer(output);

        public ValueTask DisposeAsync() => copies.DisposeAsync();
    }
}
