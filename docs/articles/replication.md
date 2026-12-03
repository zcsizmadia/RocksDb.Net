# Replication

RocksDb has no replication. A database is one process's files on one machine, and keeping a second copy current is left to the application. What RocksDb does provide is the material to build it from: every write goes through the write-ahead log, each one is numbered, and the log can be read back from any number onwards.

This guide builds a primary and a replica from those parts. The replica follows the primary by replaying the primary's write batches in order, so it ends up with the same data, and the same sequence numbers. That second fact makes the design small: the replica needs no record of how far it has got, and the roles can be swapped by a planned switchover.

Everything below is compiled and run as part of this repository's test suite, so the snippets are known to work rather than merely to look right. [`Samples/ReplicationSample`](https://github.com/zcsizmadia/RocksDb.Net/tree/main/Samples/ReplicationSample) runs the whole sequence in one process.

## What you build, and what you do not get

The design here is asynchronous, primary-to-replica replication:

- **One primary takes writes.** Replicas serve reads, and must not be written to except by replication.
- **A replica pulls.** It asks the primary for everything after the last batch it has, and applies it. How the request and the bytes travel is up to you: HTTP, gRPC, a message queue or a file share all work, because a change is a sequence number and a byte array.
- **A replica lags.** A write is acknowledged on the primary before any replica has it. Reads from a replica can be stale, and a primary that is lost for good takes its unreplicated writes with it.

Automatic failover is out of scope. With two nodes, neither can tell a dead partner from a broken network, so one that promotes itself can leave you with two primaries. That takes a third vote, through a consensus protocol such as Raft, or an external lock. A planned switchover, where both nodes are up and agree, is covered at the end.

If you want replication without building it, [rocksdb-sharp](comparison.md) ships WAL replication, Raft clustering and a switchover prototype as part of its library.

## Keep the log for the replica

RocksDb deletes a write-ahead log as soon as a flush makes it obsolete, because recovery no longer needs it. A replica does, so the primary must keep its logs for a while:

```csharp
static DbOptions ReplicationOptions() => new()
{
    CreateIfMissing = true,

    // Keep obsolete logs for an hour, or up to 1 GB, for replicas to read.
    WalTtlSeconds = 3600,
    WalSizeLimitMb = 1024,
};

using RocksDb primary = RocksDb.Open(ReplicationOptions(), "primary");
```

A function rather than a variable, because `RocksDb.Open` takes ownership of the options it is given, and the replica needs its own; see [Ownership and lifetime](ownership.md).

Setting either option moves obsolete logs to an archive instead of deleting them, and the archive is trimmed by age and by size. Size the two for the longest a replica can be away, for a restart, an upgrade or a network outage, at your write rate. A replica that is away for longer has nothing left to catch up from and starts again from a checkpoint, which costs a full copy of the database.

Give replicas the same retention. After a switchover, a replica becomes the primary that others read from.

## Start the replica from a checkpoint

A checkpoint is a consistent copy of the database, made with hard links where the file system allows it. The replica is opened from that copy:

```csharp
using (Checkpoint checkpoint = Checkpoint.Create(primary))
{
    checkpoint.CreateCheckpoint("replica");
}

using RocksDb replica = RocksDb.Open(ReplicationOptions(), "replica");
```

The checkpoint holds every write up to some sequence number, and the replica opened from it reports that number as its `LatestSequenceNumber`. Everything after it is what the replica needs from the log.

On another machine, copy the checkpoint directory across, then open it there. Open it with the same comparator, merge operators and column families as the primary: a replayed batch names its column families by ID, and the IDs only match in a database that came from the primary's own files.

## Read the changes on the primary

`GetUpdatesSince` reads the log from a sequence number onwards, one write batch at a time, and `GetData` turns each batch into bytes to send:

```csharp
static List<(ulong Sequence, byte[] Data)> ReadChanges(RocksDb primary, ulong start, int maxBatches = 1000)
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
```

Each pair is a batch and the sequence number of its first write. A batch is the unit RocksDb wrote atomically, so it is also the unit to apply atomically: a replica never holds half of a `WriteBatch` or half of a transaction.

Do not count on `GetUpdatesSince` to fail when the log for the requested number has already been deleted. It can start instead at the oldest batch it still has, which begins after the one the replica asked for. That is the replica being too far behind for the retention above, and the gap check on the replica, below, is what catches it. The answer is a new checkpoint.

## Apply them on the replica

`WriteBatch.FromData` turns the bytes back into a batch, and the replica writes it:

```csharp
static void Apply(RocksDb replica, ulong sequence, byte[] data)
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
```

Writing a batch gives its writes the next sequence numbers on the replica. The replica started at the primary's number, and applies the primary's batches in order with nothing in between, so after each batch the two numbers agree. That is what makes the replica's own `LatestSequenceNumber` its position in the primary's log:

- **There is no position to store.** The data and the position are the same write, so they cannot disagree after a crash. A replica that restarts asks for `LatestSequenceNumber + 1` and carries on.
- **Applying is idempotent.** A batch that arrives twice, after a retry, is recognised as applied and skipped.
- **A gap is caught.** A batch that does not start straight after the last one is refused rather than applied, whether the cause is a missing log on the primary or a primary write that never reached the log.

The loop that ties the two halves together is the replica's whole job:

```csharp
static int Sync(RocksDb from, RocksDb to)
{
    int count = 0;
    foreach ((ulong sequence, byte[] data) in ReadChanges(from, to.LatestSequenceNumber + 1))
    {
        Apply(to, sequence, data);
        count++;
    }

    return count;
}
```

In a deployment, `ReadChanges` runs on the primary behind an endpoint, `Apply` runs on the replica, and the replica calls the endpoint in a loop, waiting briefly when it comes back empty.

## What breaks the sequence

The design depends on every write the primary makes reaching the replica as a batch in the log, on each write using one sequence number, and on nothing else writing to the replica. A few things break that. Most show up as the gap check firing, or as a write the replica refuses; the last one does not:

- **Writes that skip the log.** A write with `WriteOptions.DisableWal` is not in the log, so no replica sees it. Ingesting SST files with `IngestExternalFile` also bypasses the log.
- **Creating or dropping a column family** on the primary is recorded in its manifest, not in the log. A later batch for a new family names an ID the replica does not have, and the replica's `Write` fails. Start the replica again from a checkpoint after changing column families.
- **Two-phase commit.** A `TransactionDb` that uses `Prepare` writes prepare and commit markers to the log as well as the data, and replaying those on a plain database is outside this design. Plain writes, `WriteBatch`, and transactions committed without `Prepare` replicate as described.
- **Writes to the replica are not caught.** A write there takes the sequence number the primary will give its own next write, so the replica believes it already has that write. It never asks for it, or skips it as already applied, and the primary's write is lost without an error. Sequence numbers alone cannot tell the two apart, so this one is the application's to prevent: nothing but replication may write to a replica. Keep the replica's handle away from the code that serves writes.

## Upgrading, and a planned switchover

Because the replica has the same sequence numbers as the primary, it has a usable log of its own, and the old primary can follow it. That allows a switchover without losing a write:

```csharp
// 1. Stop accepting writes on the primary, and let writes in flight finish.
// 2. Drain: the replica applies everything the primary has.
Sync(primary, replica);

// 3. The replica now matches the primary exactly, so it can take writes,
//    and the old primary follows it as a replica.
replica.Put("user:7", "Radia");
Sync(replica, primary);
```

Step 1 is yours to build. It is a gate in front of your write path: refuse or hold new writes, wait for the ones in progress, and only then drain. A write that reaches the old primary after the drain is a write to what is now a replica, and as above, nothing catches it: it is never replicated, and it hides the new primary's write with the same sequence number. The gate is what prevents it, so it has to hold until the old primary has stepped down.

A real switchover also has to survive one of the two nodes failing halfway through, without ever leaving two primaries. The usual tool is an epoch, a number that increases with every handoff and is stored durably on both sides, so that a node can refuse a promotion that arrives late. rocksdb-sharp's [switchover write-up](https://github.com/curiosity-ai/rocksdb-sharp/blob/main/csharp/src/Replication/Switchover/README.md) works through these cases in detail.

To upgrade RocksDb across the pair, upgrade the replica first, switch over, then upgrade the old primary. A newer RocksDb reads the files and logs of an older one, while the reverse is only guaranteed as long as the newer one has not started writing in a newer format. Leave `BlockBasedTableOptions.FormatVersion` unchanged until both nodes run the new version.
