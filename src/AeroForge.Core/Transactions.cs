using System.Text.Json.Serialization;

namespace AeroForge.Core;

public sealed class ValueState
{
    public bool Exists { get; set; }
    public string Kind { get; set; } = "";
    public byte[]? Bytes { get; set; }
    public string? Value { get; set; }
    public string Fingerprint => !Exists ? "absent" : Kind == "File"
        ? "file:" + Hashing.Bytes(Bytes ?? []) : "reg:" + Kind + ":" + Hashing.Text(Kind=="ClassicAppearance"?ClassicAppearance.StableValue(Value!):Value ?? "");
    public static ValueState Desired(Change change) => change.Kind == ChangeKind.File
        ? new() { Exists = change.Content != null, Kind = "File", Bytes = change.Content }
        : new() { Exists = change.Value != null, Kind = change.ValueKind, Value = change.Value };
}
public interface IChangeBackend
{
    void Validate(Change change);
    ValueState Read(Change change);
    void Write(Change change, ValueState state);
}
public sealed class JournalEntry
{
    public Change Change { get; set; } = new();
    public ValueState Before { get; set; } = new();
    public string ExpectedAfter { get; set; } = "";
    public string State { get; set; } = "Pending";
    public string? Error { get; set; }
}
public sealed class Receipt
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset Created { get; set; } = DateTimeOffset.UtcNow;
    public string ProfileId { get; set; } = "";
    public string ProfileName { get; set; } = "";
    public string Status { get; set; } = "Preparing";
    public string? Error { get; set; }
    public List<JournalEntry> Entries { get; set; } = [];
    [JsonIgnore] public string FilePath { get; set; } = "";
}
public sealed class ApplyException(string message, Receipt receipt, Exception inner) : Exception(message, inner)
{ public Receipt Receipt { get; } = receipt; }

// Listing status must not deserialize every historical DLL backup into memory.
internal sealed class ReceiptMetadata
{
    public int SchemaVersion { get; set; }=1;
    public string Id { get; set; }="";
    public DateTimeOffset Created { get; set; }
    public string ProfileId { get; set; }="";
    public string ProfileName { get; set; }="";
    public string Status { get; set; }="";
    public string? Error { get; set; }
    public Receipt Receipt()=>new(){SchemaVersion=SchemaVersion,Id=Id,Created=Created,ProfileId=ProfileId,ProfileName=ProfileName,Status=Status,Error=Error};
}
internal sealed class ReceiptErrorDetails
{
    public List<ReceiptEntryError> Entries { get; set; }=[];
}
internal sealed class ReceiptEntryError { public string? Error { get; set; } }

/// <summary>Write-ahead journal: snapshot is flushed before every mutation, including a failing operation.</summary>
public sealed class TransactionManager(IChangeBackend backend, string journalRoot)
{
    public string JournalRoot { get; } = Path.GetFullPath(journalRoot);
    internal enum TransactionLockState
    {
        Unlocked,
        Held,
        Unknown
    }

    internal TransactionLockState ProbeLockState()
    {
        var lockPath = SafePath.Under(JournalRoot, "transaction.lock");
        try
        {
            using var stream = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return TransactionLockState.Unlocked;
        }
        catch (FileNotFoundException)
        {
            return TransactionLockState.Unlocked;
        }
        catch (DirectoryNotFoundException)
        {
            return TransactionLockState.Unlocked;
        }
        catch (UnauthorizedAccessException ex)
        {
            WinMimLog.Warn("Transactions", $"Cannot probe transaction lock '{lockPath}' due to access permissions; failing closed (Unknown).", ex);
            return TransactionLockState.Unknown;
        }
        catch (IOException)
        {
            return TransactionLockState.Held;
        }
    }

    internal bool IsLockHeld() => ProbeLockState() != TransactionLockState.Unlocked;

    private IDisposable Lock()
    {
        Directory.CreateDirectory(JournalRoot);
        var lockPath = SafePath.Under(JournalRoot, "transaction.lock");
        try { return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new InvalidOperationException(UiText.Get("Transactions.AnotherProcessIsMakingAChangeWait"), ex); }
    }
    public IReadOnlyList<Receipt> History(bool includeEntries=true)
    {
        if (!Directory.Exists(JournalRoot)) return [];
        List<Receipt> result = [];
        foreach (var file in Directory.EnumerateFiles(JournalRoot, "*.json"))
        {
            string safe=SafePath.Under(JournalRoot,Path.GetFileName(file));
            var r = includeEntries?JsonFile.Read<Receipt>(safe):JsonFile.Read<ReceiptMetadata>(safe).Receipt();
            if (r.SchemaVersion != 1) throw new InvalidDataException("Unsupported journal schema");
            r.FilePath = file; result.Add(r);
        }
        return result.OrderByDescending(r => r.Created).ThenByDescending(r => r.Id).ToArray();
    }
    public string[] ReadErrors(string receiptPath)
    {
        string safe=SafePath.Under(JournalRoot,Path.GetFileName(receiptPath));
        if(!Path.GetFullPath(receiptPath).Equals(safe,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Receipt is outside the journal directory");
        return JsonFile.Read<ReceiptErrorDetails>(safe).Entries.Where(e=>e.Error!=null).Select(e=>e.Error!).ToArray();
    }
    public Receipt Apply(Plan plan, IProgress<string>? progress = null, CancellationToken cancellationToken = default, bool allowProfileUpdate = false,
        Func<JournalEntry, ValueState, bool>? acceptCurrentState = null)
    {
        if (plan.Blockers.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, plan.Blockers));
        if (plan.Changes.Select(c => c.Identity).Distinct().Count() != plan.Changes.Count)
            throw new InvalidDataException("Duplicate plan targets");
        foreach (var c in plan.Changes) backend.Validate(c);
        using var transactionLock = Lock();
        var history = History(false);
        if (history.Any(r => r.Status is not ("Applied" or "RolledBack")))
            throw new InvalidOperationException(UiText.Get("Transactions.AnOperationIsIncompleteOpenRecoveryTo"));
        HashSet<string> skipPreserved = [];
        if (plan.Exclusive && history.FirstOrDefault(r => r.Status == "Applied") is { } active)
        {
            active=ReadReceipt(active.FilePath);
            bool same = active.ProfileId == plan.ProfileId && active.Entries.Count == plan.Changes.Count
                && active.Entries.Zip(plan.Changes).All(pair => pair.First.Change.Identity == pair.Second.Identity
                    && pair.First.ExpectedAfter == ValueState.Desired(pair.Second).Fingerprint
                    && backend.Read(pair.Second).Fingerprint == pair.First.ExpectedAfter);
            if (same) return active;
            // A small preferences layer does not relinquish ownership of settings
            // in older layers. Compare the latest expected value for every target.
            var owned=history.Where(r=>r.Status=="Applied").TakeWhile(r=>r.ProfileId==active.ProfileId)
                .SelectMany(r=>ReadReceipt(r.FilePath).Entries).GroupBy(entry=>entry.Change.Identity).Select(group=>group.First()).ToArray();
            if (!allowProfileUpdate || active.ProfileId != plan.ProfileId)
                throw new InvalidOperationException(UiText.Get("Transactions.TheAppearanceIsActiveOrHasChanged"));
            var planChangeIds = plan.Changes.Select(c => c.Identity).ToHashSet();
            foreach (var entry in owned)
            {
                bool adopted = plan.AdoptUserPreferences.Contains(entry.Change.Identity);
                bool checkPreserve = plan.PreserveUserPreferences.Contains(entry.Change.Identity)
                    && planChangeIds.Contains(entry.Change.Identity);
                if (adopted && !checkPreserve)
                    continue;
                var currentState = backend.Read(entry.Change);
                if (currentState.Fingerprint != entry.ExpectedAfter)
                {
                    if (!adopted)
                    {
                        if (acceptCurrentState?.Invoke(entry, currentState) == true)
                            continue;
                        WinMimLog.Warn("Transactions", $"Apply conflict on owned change '{entry.Change.Identity}' (expected={entry.ExpectedAfter}, actual={currentState.Fingerprint}).");
                        throw new InvalidOperationException(UiText.Get("Transactions.TheAppearanceIsActiveOrHasChanged"));
                    }
                    if (checkPreserve)
                        skipPreserved.Add(entry.Change.Identity);
                }
            }
            // Append an update layer; never replace the original undo snapshot.
        }
        var receipt = new Receipt { ProfileId = plan.ProfileId, ProfileName = plan.ProfileName, Status = "Applying" };
        receipt.FilePath = SafePath.Under(JournalRoot, receipt.Id + ".json");
        Save(receipt);
        try
        {
            foreach (var c in plan.Changes)
            {
                if (skipPreserved.Contains(c.Identity)) continue;
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(c.Description);
                var desired = ValueState.Desired(c);
                var before=backend.Read(c);
                if(!plan.Exclusive && before.Fingerprint==desired.Fingerprint)continue;
                var entry = new JournalEntry
                {
                    Change = new Change { Kind = c.Kind, Target = c.Target, ValueName = c.ValueName,
                        ValueKind = c.ValueKind, Description = c.Description },
                    Before = before, ExpectedAfter = desired.Fingerprint
                };
                receipt.Entries.Add(entry);
                Save(receipt); // The Pending entry is recoverable even if the process dies immediately after Write.
                if(entry.Before.Fingerprint!=desired.Fingerprint)backend.Write(c, desired);
                if (backend.Read(c).Fingerprint != desired.Fingerprint)
                    throw new IOException("Read-after-write verification failed: " + c.Target);
                entry.State = "Applied"; Save(receipt);
            }
            receipt.Status = "Applied"; Save(receipt);
            return receipt;
        }
        catch (Exception ex)
        {
            receipt.Error = ex.Message;
            RollbackInternal(receipt, progress, rollbackFailedPending: true);
            string detail = string.IsNullOrWhiteSpace(ex.Message) ? "" : Environment.NewLine + ex.Message;
            throw new ApplyException(UiText.Get("Transactions.ApplyWasInterruptedRollbackStatus") + receipt.Status + detail, receipt, ex);
        }
    }
    // Stop at another owner's latest layer. Older entries can depend on it.
    public void RollbackOwned(IProgress<string>? progress = null, Func<Receipt,bool>? owns = null,
        IReadOnlySet<string>? preserveUserChanges = null, Func<JournalEntry, ValueState, bool>? acceptCurrentState = null)
    {
        using var transactionLock = Lock();
        var active = History(false).Where(item => item.Status != "RolledBack").ToArray();
        if (owns is not null)
        {
            int lastOwned = Array.FindLastIndex(active, receipt => owns(receipt));
            if (lastOwned >= 0 && active.Take(lastOwned + 1).Any(receipt => !owns(receipt)))
                throw new IOException(UiText.Get("Transactions.AMoreRecentOperationBlocksRecoveryRestore"));
        }
        foreach (var receipt in active)
        {
            if (owns is not null && !owns(receipt)) return;
            var result = RestoreReceipt(ReadReceipt(receipt.FilePath), progress, preserveUserChanges, acceptCurrentState);
            if (result.Status != "RolledBack")
                throw new IOException(UiText.Get("Transactions.TheJournalNeedsAnotherRecoveryAttempt") + receipt.ProfileName + " (" + receipt.Id + "). "
                    + string.Join(" ", result.Entries.Where(entry => entry.Error is not null).Select(entry => entry.Error)));
        }
    }

    public Receipt Rollback(string receiptPath, IProgress<string>? progress = null, IReadOnlySet<string>? preserveUserChanges = null,
        Func<JournalEntry, ValueState, bool>? acceptCurrentState = null)
    {
        using var transactionLock = Lock();
        string safe = SafePath.Under(JournalRoot, Path.GetFileName(receiptPath));
        if (!Path.GetFullPath(receiptPath).Equals(safe, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Receipt is outside the journal directory");
        var history = History(false);
        var receipt = ReadReceipt(history.Single(r => r.FilePath.Equals(safe, StringComparison.OrdinalIgnoreCase)).FilePath);
        if (receipt.Status == "RolledBack") return receipt;
        var latest = history.FirstOrDefault(r => r.Status != "RolledBack");
        if (latest?.Id != receipt.Id) throw new InvalidOperationException(UiText.Get("Transactions.RollBackTheNewerOperationFirst"));
        return RestoreReceipt(receipt, progress, preserveUserChanges, acceptCurrentState);
    }

    private Receipt RestoreReceipt(Receipt receipt, IProgress<string>? progress, IReadOnlySet<string>? preserveUserChanges,
        Func<JournalEntry, ValueState, bool>? acceptCurrentState = null)
    {
        foreach (var entry in receipt.Entries) backend.Validate(entry.Change);
        return RollbackInternal(receipt, progress, preserveUserChanges, acceptCurrentState, rollbackFailedPending: receipt.Status == "Applying");
    }
    private Receipt RollbackInternal(Receipt receipt, IProgress<string>? progress, IReadOnlySet<string>? preserveUserChanges = null,
        Func<JournalEntry, ValueState, bool>? acceptCurrentState = null, bool rollbackFailedPending = false)
    {
        receipt.Status = "RollingBack"; Save(receipt);
        foreach (var entry in receipt.Entries.AsEnumerable().Reverse())
        {
            if (entry.State is "RolledBack" or "Preserved") continue;
            try
            {
                progress?.Report(UiText.Get("Transactions.Restoring") + entry.Change.Description);
                var currentState = backend.Read(entry.Change);
                string current = currentState.Fingerprint;
                if (current != entry.Before.Fingerprint)
                {
                    bool failedOwnPending = rollbackFailedPending && entry.State == "Pending";
                    if (!failedOwnPending && current != entry.ExpectedAfter && acceptCurrentState?.Invoke(entry, currentState) != true)
                    {
                        if(preserveUserChanges?.Contains(entry.Change.Identity)==true)
                        {entry.State="Preserved";entry.Error=null;Save(receipt);continue;}
                        throw new IOException(UiText.Get("Transactions.AnotherProgramChangedThisValueTheChange") + entry.Change.Target);
                    }
                    var targetBefore = backend is IRollbackFallbackBackend fallback
                        ? fallback.ResolveRollbackState(entry.Change, entry.Before)
                        : entry.Before;
                    backend.Write(entry.Change, targetBefore);
                    if (backend.Read(entry.Change).Fingerprint != targetBefore.Fingerprint)
                        throw new IOException(UiText.Get("Transactions.RecoveryVerificationFailed") + entry.Change.Target);
                }
                entry.State = "RolledBack"; entry.Error = null;
            }
            catch (Exception ex) { entry.State = "Conflict"; entry.Error = ex.Message; }
            Save(receipt);
        }
        receipt.Status = receipt.Entries.All(e => e.State is "RolledBack" or "Preserved") ? "RolledBack" : "RollbackIncomplete";
        Save(receipt); return receipt;
    }
    private static void Save(Receipt receipt) => JsonFile.Write(receipt.FilePath, receipt);
    private static Receipt ReadReceipt(string path)
    {var receipt=JsonFile.Read<Receipt>(path);receipt.FilePath=path;return receipt;}
}
