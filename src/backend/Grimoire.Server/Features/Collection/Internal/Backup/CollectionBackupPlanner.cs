using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Internal.Rules;
using static Grimoire.Server.Features.Collection.Internal.Backup.CollectionBackupFormat;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>
/// Plans a read document against the owner's copies (design, Decisions 5 to 9): the derived-chain
/// half of file-level check 9, then checks 10 to 12, then each row's action, restored copy id,
/// written values, and warnings; the totals; every issue with the first 1,000 listed and every
/// one counted; the change groups, the first 2,000 listed; and a complete replace's deletions.
/// Pure: the caller supplies the catalog's readiness and resolved prints, the owner's copies,
/// and the clock.
/// </summary>
internal static class CollectionBackupPlanner
{
    private static readonly string[] ChangeActions = [CollectionBackupTokens.Create, CollectionBackupTokens.Update, CollectionBackupTokens.Delete];

    public static CollectionBackupPlan Plan(
        CollectionBackupDocument document,
        CollectionBackupMode mode,
        bool catalogReady,
        IReadOnlyDictionary<Guid, CatalogPrintReference> prints,
        IReadOnlyList<CollectionBackupCopy> ownerCopies,
        Guid ownerId,
        DateTime now)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(prints);
        ArgumentNullException.ThrowIfNull(ownerCopies);
        if (now.Kind == DateTimeKind.Local)
        {
            throw new ArgumentException("The planner's clock is UTC, never local time.", nameof(now));
        }

        if (document.FileIssue is { } readIssue)
        {
            return Stopped(document, mode, readIssue);
        }

        var chains = document.Rows
            .Where(static row => row.CopyId is not null)
            .ToDictionary(static row => row.Index, row => CollectionBackupIds.DeriveChain(ownerId, row.CopyId!.Value));
        if (FirstIdInAnotherChain(document.Rows, chains) is { } shared)
        {
            return Stopped(document, mode, CollectionBackupIssue.FileError(
                Codes.DuplicateCopyId, CollectionBackupIssue.Detail(CollectionBackupTokens.CopyIdDetail, IdText(shared))));
        }

        if (!catalogReady)
        {
            return Stopped(document, mode, CollectionBackupIssue.FileError(Codes.CatalogNotSynced));
        }

        var stored = ownerCopies.ToDictionary(static copy => copy.Id);
        var rows = new List<CollectionBackupPlannedRow>(document.Rows.Count);
        var rowIssues = new List<CollectionBackupIssue>();
        foreach (var row in document.Rows)
        {
            rows.Add(PlanRow(row, mode, prints, stored, chains, now, rowIssues));
        }

        var skipped = rows.Count(static row => row.Action == CollectionBackupTokens.Skipped);
        var fileIssue = mode switch
        {
            CollectionBackupMode.Merge when skipped == rows.Count => CollectionBackupIssue.FileError(Codes.NoImportableCopies),
            CollectionBackupMode.Replace when skipped > 0 => CollectionBackupIssue.FileError(Codes.RowErrorsBlockReplace),
            _ => null
        };

        // Only a complete replace deletes: a skipped row must never turn into a deletion.
        IReadOnlyList<CollectionBackupCopy> deletions = [];
        if (mode == CollectionBackupMode.Replace && fileIssue is null)
        {
            var restored = rows.Select(static row => row.RestoredCopyId).OfType<Guid>().ToHashSet();
            deletions = [.. ownerCopies.Where(copy => !restored.Contains(copy.Id)).OrderBy(static copy => copy.Id, IdOrder)];
        }

        var totals = new CollectionBackupTotals(
            document.CopiesRead,
            Count(rows, CollectionBackupTokens.Create),
            Count(rows, CollectionBackupTokens.Update),
            Count(rows, CollectionBackupTokens.Unchanged),
            Count(rows, CollectionBackupTokens.KeptNewer),
            skipped,
            deletions.Count);
        IReadOnlyList<CollectionBackupIssue> issues = fileIssue is null ? rowIssues : [fileIssue, .. rowIssues];
        var changes = ChangeGroups(rows, deletions);
        return Assemble(mode, fileIssue is null, document.Header, totals, rows, issues, changes, deletions);
    }

    private static CollectionBackupPlannedRow PlanRow(
        CollectionBackupRow row,
        CollectionBackupMode mode,
        IReadOnlyDictionary<Guid, CatalogPrintReference> prints,
        Dictionary<Guid, CollectionBackupCopy> stored,
        Dictionary<int, IReadOnlyList<Guid>> chains,
        DateTime now,
        List<CollectionBackupIssue> issues)
    {
        if (row.Copy is not { } copy)
        {
            issues.Add(CollectionBackupIssue.RowError(row.Error!, row.Index, row.CopyId));
            return new CollectionBackupPlannedRow(row.Index, row.CopyId, CollectionBackupTokens.Skipped, null, null, null);
        }

        var warnings = new List<CollectionBackupIssue>();
        var written = copy with { CatalogPrintId = null };
        if (copy.CatalogPrintId is { } printId)
        {
            if (prints.TryGetValue(printId, out var print))
            {
                written = Canonical(copy, print, row.Index, warnings);
            }
            else
            {
                warnings.Add(CollectionBackupIssue.RowWarning(Codes.PrintNotInCatalog, row.Index, copy.Id));
            }
        }

        if (copy.UpdatedAt > now + FutureTimestampTolerance)
        {
            warnings.Add(CollectionBackupIssue.RowWarning(Codes.FutureTimestamp, row.Index, copy.Id));
        }

        var match = Find(stored, copy.Id, chains[row.Index]);
        string action;
        if (match is null)
        {
            action = CollectionBackupTokens.Create;
        }
        else
        {
            written = written with { Id = match.Id };
            action = mode == CollectionBackupMode.Merge
                ? MergeAction(match, written, row.Index, copy.Id, warnings)
                : written == match ? CollectionBackupTokens.Unchanged : CollectionBackupTokens.Update;
            if (action == CollectionBackupTokens.Update && written.CatalogPrintId is null && match.CatalogPrintId is { } storedPrint)
            {
                warnings.Add(CollectionBackupIssue.RowWarning(Codes.PrintLinkRemoved, row.Index, copy.Id,
                    CollectionBackupIssue.Detail(CollectionBackupTokens.StoredPrintIdDetail, IdText(storedPrint))));
            }
        }

        issues.AddRange(warnings);
        return new CollectionBackupPlannedRow(row.Index, copy.Id, action, written.Id, written, match);
    }

    /// <summary>
    /// The row with its resolved print's canonical identity, warning <c>identity_from_catalog</c>
    /// with the differing members and <c>finish_not_offered</c> for a concrete finish the print
    /// does not advertise when it advertises any.
    /// </summary>
    private static CollectionBackupCopy Canonical(CollectionBackupCopy copy, CatalogPrintReference print, int index, List<CollectionBackupIssue> warnings)
    {
        var differing = new List<string>(3);
        if (!string.Equals(copy.Name, print.Name, StringComparison.Ordinal))
        {
            differing.Add(Members.Name);
        }

        if (!string.Equals(copy.SetCode, print.SetCode, StringComparison.Ordinal))
        {
            differing.Add(Members.SetCode);
        }

        if (!string.Equals(copy.CollectorNumber, print.CollectorNumber, StringComparison.Ordinal))
        {
            differing.Add(Members.CollectorNumber);
        }

        if (differing.Count > 0)
        {
            warnings.Add(CollectionBackupIssue.RowWarning(Codes.IdentityFromCatalog, index, copy.Id,
                CollectionBackupIssue.Detail(FieldsDetail, string.Join(',', differing))));
        }

        if (!CollectionFinishProductRule.IsAvailable(copy.Finish, print.IsNonfoilAvailable, print.IsFoilAvailable, print.IsEtchedAvailable))
        {
            warnings.Add(CollectionBackupIssue.RowWarning(Codes.FinishNotOffered, index, copy.Id));
        }

        return copy with
        {
            Name = print.Name,
            SetCode = print.SetCode,
            CollectorNumber = print.CollectorNumber,
            CatalogPrintId = print.Id
        };
    }

    /// <summary>Last writer wins on <c>updated_at</c>; a tie keeps the stored copy, warning when another member differs.</summary>
    private static string MergeAction(
        CollectionBackupCopy stored,
        CollectionBackupCopy written,
        int index,
        Guid copyId,
        List<CollectionBackupIssue> warnings)
    {
        if (stored.UpdatedAt < written.UpdatedAt)
        {
            return CollectionBackupTokens.Update;
        }

        if (stored.UpdatedAt > written.UpdatedAt)
        {
            return CollectionBackupTokens.KeptNewer;
        }

        if (stored != written)
        {
            warnings.Add(CollectionBackupIssue.RowWarning(Codes.SameTimeDiffers, index, copyId));
        }

        return CollectionBackupTokens.Unchanged;
    }

    /// <summary>The owner's copy with the row's id, else with each id of its derived chain in order.</summary>
    private static CollectionBackupCopy? Find(Dictionary<Guid, CollectionBackupCopy> stored, Guid id, IReadOnlyList<Guid> chain)
    {
        if (stored.TryGetValue(id, out var copy))
        {
            return copy;
        }

        foreach (var derived in chain)
        {
            if (stored.TryGetValue(derived, out copy))
            {
                return copy;
            }
        }

        return null;
    }

    /// <summary>
    /// The id of the first row, in file order, whose id is in another row's derived chain for
    /// the owner, so both rows could resolve to one stored copy.
    /// </summary>
    private static Guid? FirstIdInAnotherChain(IReadOnlyList<CollectionBackupRow> rows, Dictionary<int, IReadOnlyList<Guid>> chains)
    {
        var chainRow = new Dictionary<Guid, int>(chains.Count * CollectionBackupIds.ChainLength);
        foreach (var (index, chain) in chains)
        {
            foreach (var id in chain)
            {
                chainRow.TryAdd(id, index);
            }
        }

        foreach (var row in rows)
        {
            if (row.CopyId is { } id && chainRow.TryGetValue(id, out var index) && index != row.Index)
            {
                return id;
            }
        }

        return null;
    }

    /// <summary>
    /// The change groups: created and updated copies by the values written, deleted copies by
    /// their stored values, grouped by action and the eight grouping fields, ordered by action
    /// (create, update, delete), then the collection's identity order key; groups equal under
    /// that key keep the order they first appear in (row order, then id order).
    /// </summary>
    private static List<CollectionBackupChangeGroup> ChangeGroups(
        IReadOnlyList<CollectionBackupPlannedRow> rows,
        IReadOnlyList<CollectionBackupCopy> deletions)
    {
        var groups = new Dictionary<CollectionBackupChangeGroup, int>();
        var order = new List<CollectionBackupChangeGroup>();
        foreach (var (action, copy) in rows
                     .Where(static row => row.Action is CollectionBackupTokens.Create or CollectionBackupTokens.Update)
                     .Select(static row => (row.Action, row.Written!))
                     .Concat(deletions.Select(static copy => (CollectionBackupTokens.Delete, copy))))
        {
            var key = new CollectionBackupChangeGroup(
                action, copy.Game, copy.Name, copy.SetCode, copy.CollectorNumber, copy.CatalogPrintId, copy.Finish, copy.Condition, copy.Notes, 0);
            if (groups.TryGetValue(key, out var count))
            {
                groups[key] = count + 1;
            }
            else
            {
                groups[key] = 1;
                order.Add(key);
            }
        }

        var identity = Comparer<CollectionOrderKey>.Create(CollectionOrderingProductRule.CompareIdentity);
        return
        [
            .. order
                .OrderBy(static group => Array.IndexOf(ChangeActions, group.Action))
                .ThenBy(static group => new CollectionOrderKey(null, group.Name, group.SetCode, group.CollectorNumber, group.Finish, group.Condition, group.Notes), identity)
                .Select(group => group with { Copies = groups[group] })
        ];
    }

    private static CollectionBackupPlan Stopped(CollectionBackupDocument document, CollectionBackupMode mode, CollectionBackupIssue issue) =>
        Assemble(mode, false, document.Header, new CollectionBackupTotals(document.CopiesRead, 0, 0, 0, 0, 0, 0), [], [issue], [], []);

    private static CollectionBackupPlan Assemble(
        CollectionBackupMode mode,
        bool complete,
        CollectionBackupHeader? header,
        CollectionBackupTotals totals,
        IReadOnlyList<CollectionBackupPlannedRow> rows,
        IReadOnlyList<CollectionBackupIssue> issues,
        List<CollectionBackupChangeGroup> changes,
        IReadOnlyList<CollectionBackupCopy> deletions)
    {
        IReadOnlyList<CollectionBackupIssueCount> counts =
        [
            .. issues
                .GroupBy(static issue => (issue.Severity, issue.Code))
                .Select(static group => new CollectionBackupIssueCount(group.Key.Severity, group.Key.Code, group.Count()))
                .OrderBy(static count => count.Severity == CollectionBackupTokens.Error ? 0 : 1)
                .ThenBy(static count => count.Code, StringComparer.Ordinal)
        ];
        return new CollectionBackupPlan(
            mode,
            complete,
            header,
            totals,
            rows,
            issues,
            counts,
            [.. issues.Take(MaxListedIssues)],
            issues.Count > MaxListedIssues,
            [.. changes.Take(MaxListedChanges)],
            changes.Count > MaxListedChanges,
            deletions);
    }

    private static int Count(List<CollectionBackupPlannedRow> rows, string action) => rows.Count(row => row.Action == action);
}
