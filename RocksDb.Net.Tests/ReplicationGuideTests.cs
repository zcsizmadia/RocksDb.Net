namespace RocksDbNet.Tests;

/// <summary>
/// The code from <c>docs/articles/replication.md</c>, compiled and run, and the
/// guide's claims about what breaks the sequence.
/// </summary>
/// <remarks>
/// As in <see cref="DocumentationGuideTests"/>, the code is kept identical to
/// what the guide shows: <see cref="ReplicationOptions"/>,
/// <see cref="ReadChanges"/>, <see cref="Apply"/> and <see cref="Sync"/> are
/// the guide's functions, and the tests add only paths and assertions. If you
/// change the guide, change these with it. The replication guide gets its own
/// file because it needs real directories: a checkpoint is a set of files.
/// </remarks>
public class ReplicationGuideTests
{
    [Fact]
    public void ReplicaFollowsThePrimary()
    {
        using var dir = new TempDir();
        using RocksDb primary = RocksDb.Open(ReplicationOptions(), dir.Sub("primary"));

        primary.Put("user:1", "Ada");
        primary.Put("user:2", "Grace");

        using (Checkpoint checkpoint = Checkpoint.Create(primary))
        {
            checkpoint.CreateCheckpoint(Path.Combine(dir.Path, "replica"));
        }

        using RocksDb replica = RocksDb.Open(ReplicationOptions(), Path.Combine(dir.Path, "replica"));

        // The guide's claim: the replica starts at the primary's number.
        Assert.Equal(primary.LatestSequenceNumber, replica.LatestSequenceNumber);

        primary.Put("user:3", "Barbara");
        primary.Delete("user:2");
        using (var batch = new WriteBatch())
        {
            batch.Put("user:4", "Margaret").Put("user:5", "Katherine").DeleteRange("user:0"u8, "user:1"u8);
            primary.Write(batch);
        }

        primary.Flush();
        primary.Put("user:6", "Hedy");

        Assert.Equal(4, Sync(primary, replica));

        Assert.Equal(primary.LatestSequenceNumber, replica.LatestSequenceNumber);
        AssertSameContents(primary, replica);
        Assert.Null(replica.GetString("user:2"));
        Assert.Equal("Katherine", replica.GetString("user:5"));
    }

    [Fact]
    public void CaughtUpReplica_GetsNothing()
    {
        using var dir = new TempDir();
        using RocksDb primary = RocksDb.Open(ReplicationOptions(), dir.Sub("primary"));
        using RocksDb replica = StartReplica(primary, dir);

        Assert.Empty(ReadChanges(primary, replica.LatestSequenceNumber + 1));
        Assert.Equal(0, Sync(primary, replica));
    }

    [Fact]
    public void RestartedReplica_ResumesFromItsOwnSequenceNumber()
    {
        using var dir = new TempDir();
        string replicaPath = Path.Combine(dir.Path, "replica");
        using RocksDb primary = RocksDb.Open(ReplicationOptions(), dir.Sub("primary"));

        primary.Put("a", "1");
        RocksDb replica = StartReplica(primary, dir);
        primary.Put("b", "2");
        Sync(primary, replica);
        replica.Dispose();

        // Several logs retire while the replica is away; retention keeps them.
        for (int i = 0; i < 3; i++)
        {
            primary.Put($"c{i}", "3");
            primary.Flush();
        }

        using RocksDb reopened = RocksDb.Open(ReplicationOptions(), replicaPath);
        Assert.Equal(3, Sync(primary, reopened));
        AssertSameContents(primary, reopened);
    }

    /// <summary>
    /// The guide says applying is idempotent: a batch that arrives twice is
    /// recognised and skipped.
    /// </summary>
    [Fact]
    public void BatchReceivedTwice_IsAppliedOnce()
    {
        using var dir = new TempDir();
        using RocksDb primary = RocksDb.Open(ReplicationOptions(), dir.Sub("primary"));
        using RocksDb replica = StartReplica(primary, dir);

        using (var batch = new WriteBatch())
        {
            primary.Write(batch.Put("a", "x").Put("b", "x"));
        }

        primary.Put("other", "y");
        List<(ulong Sequence, byte[] Data)> changes = ReadChanges(primary, replica.LatestSequenceNumber + 1);

        foreach ((ulong sequence, byte[] data) in changes)
        {
            Apply(replica, sequence, data);
        }

        ulong after = replica.LatestSequenceNumber;
        foreach ((ulong sequence, byte[] data) in changes)
        {
            Apply(replica, sequence, data);
        }

        Assert.Equal(after, replica.LatestSequenceNumber);
        Assert.Equal(primary.LatestSequenceNumber, replica.LatestSequenceNumber);
    }

    /// <summary>
    /// "Writes to the replica are not caught": the guide warns that a stray
    /// write hides the primary's write with the same sequence number, without
    /// an error. This pins that down, so the warning stays true.
    /// </summary>
    [Fact]
    public void WriteToTheReplica_IsNotCaught_AndHidesThePrimarysWrite()
    {
        using var dir = new TempDir();
        using RocksDb primary = RocksDb.Open(ReplicationOptions(), dir.Sub("primary"));
        using RocksDb replica = StartReplica(primary, dir);

        replica.Put("stray", "write");
        primary.Put("a", "1");

        // The stray write moved the replica to the primary's latest number, so
        // it asks for the one after, which the primary has not written: it
        // receives nothing, raises nothing, and the primary's write never lands.
        Assert.Equal(0, Sync(primary, replica));
        Assert.Null(replica.GetString("a"));
        Assert.Equal(primary.LatestSequenceNumber, replica.LatestSequenceNumber);
    }

    /// <summary>
    /// "Writes that skip the log": the write still takes a sequence number,
    /// which is what makes the next batch fail the gap check rather than the
    /// replica quietly missing it.
    /// </summary>
    [Fact]
    public void WriteWithoutTheLog_IsCaughtByTheGapCheck()
    {
        using var dir = new TempDir();
        using RocksDb primary = RocksDb.Open(ReplicationOptions(), dir.Sub("primary"));
        using RocksDb replica = StartReplica(primary, dir);

        using var noWal = new WriteOptions { DisableWal = true };
        primary.Put("unlogged", "1", noWal);
        primary.Put("logged", "2");

        Assert.Throws<InvalidOperationException>(() => Sync(primary, replica));
    }

    /// <summary>
    /// "Creating a column family": a batch for it names an ID the replica does
    /// not have, and the replica's write fails.
    /// </summary>
    [Fact]
    public void NewColumnFamilyOnThePrimary_FailsOnTheReplica()
    {
        using var dir = new TempDir();
        using RocksDb primary = RocksDb.Open(ReplicationOptions(), dir.Sub("primary"));
        using RocksDb replica = StartReplica(primary, dir);

        ColumnFamilyHandle orders = primary.CreateColumnFamily(new DbOptions(), "orders");
        primary.Put("order:1", "pending", orders);

        Assert.Throws<RocksDbException>(() => Sync(primary, replica));
    }

    /// <summary>
    /// The replica-too-far-behind case. The guide says <c>GetUpdatesSince</c>
    /// does not reliably fail when the log is gone, but starts at the oldest
    /// batch it still has, and that the gap check is what catches it.
    /// </summary>
    [Fact]
    public void ReplicaBehindTheRetainedLog_IsCaughtByTheGapCheck()
    {
        using var dir = new TempDir();

        // No retention, so each flush deletes the log it retires.
        using RocksDb primary = RocksDb.Open(new DbOptions { CreateIfMissing = true }, dir.Sub("primary"));
        using RocksDb replica = StartReplica(primary, dir);

        for (int i = 0; i < 3; i++)
        {
            primary.Put($"k{i}", "v");
            primary.Flush();
        }

        primary.Put("last", "v");

        Assert.Throws<InvalidOperationException>(() => Sync(primary, replica));
        Assert.Null(replica.GetString("k0"));
    }

    /// <summary>
    /// "Transactions committed without <c>Prepare</c> replicate as described."
    /// </summary>
    [Fact]
    public void TransactionCommittedWithoutPrepare_Replicates()
    {
        using var dir = new TempDir();
        string primaryPath = dir.Sub("primary");
        using var txnOptions = new TransactionDbOptions();
        using TransactionDb primary = TransactionDb.Open(ReplicationOptions(), txnOptions, primaryPath);

        using (Transaction txn = primary.BeginTransaction())
        {
            txn.Put("a", "1");
            txn.Put("b", "2");
            txn.Delete("a");
            txn.Commit();
        }

        // A TransactionDb has no GetUpdatesSince of its own, so read the
        // primary's files through a plain open once it is closed, after
        // starting the replica from the state before the transaction.
        primary.Dispose();

        using RocksDb reader = RocksDb.Open(ReplicationOptions(), primaryPath);
        using RocksDb replica = RocksDb.Open(ReplicationOptions(), dir.Sub("replica"));

        // An empty replica is at sequence 0: it applies the primary's log
        // from the start, the transaction included.
        Sync(reader, replica);

        Assert.Equal(reader.LatestSequenceNumber, replica.LatestSequenceNumber);
        Assert.Null(replica.GetString("a"));
        Assert.Equal("2", replica.GetString("b"));
    }

    /// <summary>The guide's planned switchover, then the roles kept swapped.</summary>
    [Fact]
    public void Switchover_OldPrimaryFollowsTheNewOne()
    {
        using var dir = new TempDir();
        using RocksDb primary = RocksDb.Open(ReplicationOptions(), dir.Sub("primary"));
        primary.Put("user:1", "Ada");
        using RocksDb replica = StartReplica(primary, dir);
        primary.Put("user:2", "Grace");

        // 1. Stop accepting writes on the primary, and let writes in flight finish.
        // 2. Drain: the replica applies everything the primary has.
        Sync(primary, replica);

        // 3. The replica now matches the primary exactly, so it can take writes,
        //    and the old primary follows it as a replica.
        replica.Put("user:7", "Radia");
        Sync(replica, primary);

        Assert.Equal("Radia", primary.GetString("user:7"));
        Assert.Equal(replica.LatestSequenceNumber, primary.LatestSequenceNumber);

        // And it keeps following, across a flush on the new primary.
        replica.Flush();
        replica.Put("user:8", "Hedy");
        Sync(replica, primary);
        AssertSameContents(replica, primary);
    }

    // ── The guide's code ─────────────────────────────────────────────────────

    private static DbOptions ReplicationOptions() => new()
    {
        CreateIfMissing = true,

        // Keep obsolete logs for an hour, or up to 1 GB, for replicas to read.
        WalTtlSeconds = 3600,
        WalSizeLimitMb = 1024,
    };

    private static List<(ulong Sequence, byte[] Data)> ReadChanges(RocksDb primary, ulong start, int maxBatches = 1000)
    {
        var changes = new List<(ulong, byte[])>();

        // Asking for a sequence number the primary has not written yet is an
        // error rather than an empty result, so a caught-up replica stops here.
        if (start > primary.LatestSequenceNumber)
        {
            return changes;
        }

        using WalIterator wal = primary.GetUpdatesSince(start);
        foreach ((WriteBatch batch, ulong sequence) in wal.AsEnumerable())
        {
            changes.Add((sequence, batch.GetData()));
            if (changes.Count == maxBatches)
            {
                break;
            }
        }

        return changes;
    }

    private static void Apply(RocksDb replica, ulong sequence, byte[] data)
    {
        using WriteBatch batch = WriteBatch.FromData(data);

        // Each write in a batch uses one sequence number, so applying the batch
        // moves the replica from `applied` to `last`.
        ulong applied = replica.LatestSequenceNumber;
        ulong last = sequence + (ulong)batch.Count - 1;

        if (last <= applied)
        {
            return; // already applied; a batch can be read twice after a retry
        }

        if (sequence != applied + 1)
        {
            // Either the primary no longer has the log the replica needs, or it
            // made a write that never reached the log. Both mean the replica can
            // no longer be trusted to match, so start it again from a checkpoint.
            throw new InvalidOperationException(
                $"The replica is at sequence {applied}, and the next batch starts at {sequence}.");
        }

        replica.Write(batch);
    }

    private static int Sync(RocksDb from, RocksDb to)
    {
        int count = 0;
        foreach ((ulong sequence, byte[] data) in ReadChanges(from, to.LatestSequenceNumber + 1))
        {
            Apply(to, sequence, data);
            count++;
        }

        return count;
    }

    // ── Test plumbing ────────────────────────────────────────────────────────

    private static RocksDb StartReplica(RocksDb primary, TempDir dir)
    {
        string path = Path.Combine(dir.Path, "replica");
        using (Checkpoint checkpoint = Checkpoint.Create(primary))
        {
            checkpoint.CreateCheckpoint(path);
        }

        return RocksDb.Open(ReplicationOptions(), path);
    }

    private static void AssertSameContents(RocksDb expected, RocksDb actual)
    {
        Assert.Equal(ReadAll(expected), ReadAll(actual));
    }

    private static List<(string, string)> ReadAll(RocksDb db)
    {
        var all = new List<(string, string)>();
        using Iterator it = db.NewIterator();
        for (it.SeekToFirst(); it.IsValid(); it.Next())
        {
            all.Add((it.KeyAsString(), it.ValueAsString()));
        }

        return all;
    }
}
